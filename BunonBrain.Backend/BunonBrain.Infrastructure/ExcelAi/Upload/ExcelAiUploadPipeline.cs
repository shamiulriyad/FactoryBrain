using System.Security.Cryptography;
using BunonBrain.Application.Abstractions.Interfaces;
using BunonBrain.Application.ExcelAi.Upload;

namespace BunonBrain.Infrastructure.ExcelAi.Upload;

/// <summary>The scanner the server ships with: none. Datasets say "no malware scanner configured".</summary>
public sealed class NoExcelAiFileScanner : IExcelAiFileScanner
{
    public Task<ExcelAiScanResult> ScanAsync(byte[] content, string fileName, CancellationToken ct) =>
        Task.FromResult(new ExcelAiScanResult(ExcelAiScanResult.NotConfigured, null));
}

/// <summary>
/// The checks and parsing of one uploaded file, in order: type and signature
/// (<see cref="FileGuard"/>) → size and structure limits → malware scan hook
/// → parse → shape → profile → proposed mapping. Throws
/// <see cref="UploadRejectedException"/> when the file is refused. No database.
/// </summary>
internal static class ExcelAiUploadPipeline
{
    public sealed record Result(string Kind, string Hash, IReadOnlyList<SheetInfo> Sheets, DatasetProfile Profile, IReadOnlyList<ParsedSheet> Parsed);

    public static async Task<Result> RunAsync(string fileName, byte[] content, long maxBytes, ParseLimits limits, IExcelAiFileScanner scanner,
        DateTimeOffset now, CancellationToken ct)
    {
        var kind = FileGuard.Inspect(fileName, content, maxBytes);

        var scan = await scanner.ScanAsync(content, fileName, ct);
        if (scan.Status == ExcelAiScanResult.Infected)
            throw new UploadRejectedException(RejectCodes.MalwareDetected, "The malware scanner flagged this file. It was deleted.");
        if (scan.Status != ExcelAiScanResult.Clean && scan.Status != ExcelAiScanResult.NotConfigured)
            throw new UploadRejectedException(RejectCodes.ScanFailed, "The malware scan could not finish, so the file was not accepted. Try again later.");

        var book = kind == FileGuard.Xlsx ? XlsxReader.Read(content, limits) : CsvParser.Parse(content, limits);

        var infos = new List<SheetInfo>();
        var profiles = new List<SheetProfile>();
        var parsed = new List<ParsedSheet>();
        foreach (var sheet in book.Sheets)
        {
            if (sheet.SkipReason is not null)
            {
                infos.Add(new SheetInfo(sheet.Name, sheet.Hidden, false, sheet.SkipReason, null, 0, 0, 0));
                continue;
            }
            var shaped = TableShaper.Shape(sheet);
            if (shaped.Columns.Count == 0 || shaped.Rows.Count == 0)
            {
                infos.Add(new SheetInfo(sheet.Name, false, false, "empty", shaped.HeaderRow, shaped.HeaderRows, shaped.Rows.Count, shaped.Columns.Count));
                continue;
            }
            var (data, profile) = DatasetProfiler.Profile(shaped, kind);
            profiles.Add(profile with { Proposed = ColumnMapper.Propose(data.Columns) });
            parsed.Add(data);
            infos.Add(new SheetInfo(sheet.Name, false, true, null, shaped.HeaderRow, shaped.HeaderRows, data.Rows.Count, data.Columns.Count));
        }
        if (parsed.Count == 0) throw new UploadRejectedException(RejectCodes.NoData, "No sheet in the file has a table with data.");

        var hash = Convert.ToHexStringLower(SHA256.HashData(content));
        var notes = book.Notes.ToList();
        if (scan.Status == ExcelAiScanResult.NotConfigured) notes.Add(DatasetNote.Of("no_malware_scanner"));
        var datasetProfile = new DatasetProfile(kind, hash, scan.Status == ExcelAiScanResult.Clean ? "clean" : "not_configured", scan.Engine,
            profiles, notes, now);
        return new Result(kind, hash, infos, datasetProfile, parsed);
    }
}
