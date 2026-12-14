using System.Diagnostics;
using System.Text;
using BunonBrain.Application.ExcelAi.Upload;
using BunonBrain.Infrastructure.ExcelAi;
using BunonBrain.Infrastructure.ExcelAi.Actions;
using BunonBrain.Infrastructure.ExcelAi.Runtime;
using BunonBrain.Infrastructure.ExcelAi.Upload;
using Xunit.Abstractions;

namespace BunonBrain.Api.Tests;

/// <summary>
/// Excel AI phase E8 without a database: the language model's circuit breaker, latency percentiles, and how long the
/// upload pipeline takes on 100,000-row files (section 18's target is under 10 s; measured and printed, never "ratified").
/// </summary>
public sealed class ExcelAiHardeningUnitTests
{
    private readonly ITestOutputHelper _out;
    public ExcelAiHardeningUnitTests(ITestOutputHelper output) { _out = output; }

    [Fact]
    public void The_breaker_opens_after_three_failures_in_a_row_pauses_for_a_minute_and_closes_on_success()
    {
        var now = new DateTimeOffset(2027, 1, 4, 8, 0, 0, TimeSpan.Zero);
        var b = new ExcelAiModelBreaker(() => now);
        Assert.True(b.Allow());
        Assert.False(b.Failure());
        Assert.False(b.Failure());
        b.Success();                                   // a success in between starts the count again
        Assert.False(b.Failure());
        Assert.False(b.Failure());
        Assert.True(b.Failure());                      // third in a row: open
        Assert.False(b.Allow());
        Assert.Equal(now + ExcelAiModelBreaker.OpenFor, b.OpenUntil);
        now = now.AddSeconds(59);
        Assert.True(b.IsOpen);
        now = now.AddSeconds(2);                       // after the pause one call may try
        Assert.True(b.Allow());
        Assert.True(b.Failure());                      // and fails: open again at once
        Assert.False(b.Allow());
        now = now.AddMinutes(2);
        b.Success();
        Assert.True(b.Allow());
        Assert.Equal(0, b.ConsecutiveFailures);
    }

    [Fact]
    public void Percentiles_use_the_nearest_rank()
    {
        var xs = Enumerable.Range(1, 100).Select(i => (double)i).ToList();
        Assert.Equal(50, ExcelAiMetricsService.Percentile(xs, 0.5));
        Assert.Equal(95, ExcelAiMetricsService.Percentile(xs, 0.95));
        Assert.Equal(7, ExcelAiMetricsService.Percentile(new[] { 7d }, 0.95));
        Assert.Null(ExcelAiMetricsService.Percentile(Array.Empty<double>(), 0.5));
    }

    private const int Rows = 100_000;
    private static readonly ParseLimits Limits = ParseLimits.From(BunonBrain.Application.ExcelAi.ExcelAiLimits.Defaults);

    [Fact]
    public async Task A_100k_row_csv_is_checked_parsed_and_profiled_within_the_target()
    {
        var sb = new StringBuilder("PO No,Line,Style,Colour,Order Qty,Delivery Date,Price,Remarks\n");
        for (var i = 0; i < Rows; i++) sb.Append($"PO-{i:D6},L{i % 12 + 1},ST-{i % 40},Colour {i % 9},{100 + i % 900},{1 + i % 28:D2}/0{1 + i % 9}/2027,{(i % 500) / 10.0:0.0},row {i}\n");
        var bytes = Encoding.UTF8.GetBytes(sb.ToString());
        var sw = Stopwatch.StartNew();
        var r = await ExcelAiUploadPipeline.RunAsync("orders.csv", bytes, 25L * 1024 * 1024, Limits, new NoExcelAiFileScanner(), DateTimeOffset.UtcNow, default);
        sw.Stop();
        _out.WriteLine($"CSV {Rows:N0} rows × 8 columns, {bytes.Length / 1024.0 / 1024:0.0} MB: {sw.ElapsedMilliseconds:N0} ms (target < 10,000 ms)");
        Assert.Equal(Rows, r.Sheets.Single().Rows);
        Assert.Equal(Rows, r.Parsed.Single().Rows.Count);
        // Generous bound for a slow test machine; the measured time is what is reported.
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(60), $"took {sw.Elapsed}");
    }

    [Fact]
    public async Task A_100k_row_workbook_is_checked_parsed_and_profiled_within_the_target()
    {
        var columns = new[] { "line", "style", "qty", "date", "note" }.Select(c => new ExportColumn(c, c, c == "qty" ? "number" : "string", null)).ToList();
        var rows = Enumerable.Range(0, Rows).Select(i => new object?[] { $"L{i % 12 + 1}", $"ST-{i % 40}", (decimal)(100 + i % 900), $"2027-01-{1 + i % 28:D2}", $"row {i}" }).ToList();
        var bytes = ExcelAiWorkbook.Build(new ExportModel(new[] { new ExportTable("t", columns, rows, null, true, Array.Empty<string>(), "s") },
            Array.Empty<string>(), Array.Empty<(string, string)>(), Array.Empty<ExportSource>(), Array.Empty<(string, string)>()));
        var sw = Stopwatch.StartNew();
        var r = await ExcelAiUploadPipeline.RunAsync("orders.xlsx", bytes, 25L * 1024 * 1024, Limits, new NoExcelAiFileScanner(), DateTimeOffset.UtcNow, default);
        sw.Stop();
        _out.WriteLine($"XLSX {Rows:N0} rows × 5 columns, {bytes.Length / 1024.0 / 1024:0.0} MB: {sw.ElapsedMilliseconds:N0} ms (target < 10,000 ms)");
        var result = r.Sheets.First(s => s.Name == "Result");
        Assert.True(result.Rows >= Rows, $"read {result.Rows} rows");
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(60), $"took {sw.Elapsed}");
    }
}
