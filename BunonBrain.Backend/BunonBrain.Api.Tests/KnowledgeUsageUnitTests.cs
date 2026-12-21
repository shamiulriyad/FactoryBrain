using BunonBrain.Infrastructure.Rag;
using Xunit;

namespace BunonBrain.Api.Tests;

/// <summary>Monthly Knowledge limits: settings, month boundaries and metric states.</summary>
public sealed class KnowledgeUsageUnitTests
{
    private static KnowledgeUsageOptions Options(params (string Key, string Value)[] vars)
    {
        var map = vars.ToDictionary(v => v.Key, v => v.Value);
        return KnowledgeUsageOptions.FromEnvironment(k => map.GetValueOrDefault(k));
    }

    [Fact]
    public void Defaults_warn_only_with_generous_limits()
    {
        var o = Options();
        Assert.Equal((50, 3000, 500, 300, false, 80), (o.MaxPdfs, o.MaxPages, o.MaxFigures, o.MaxScannedPages, o.Enforce, o.WarnPercent));
    }

    [Fact]
    public void Settings_are_read_and_bad_values_fall_back_to_the_default()
    {
        var o = Options(("KNOWLEDGE_LIMIT_PDFS_PER_MONTH", "0"), ("KNOWLEDGE_LIMIT_PAGES_PER_MONTH", "-5"),
            ("KNOWLEDGE_LIMIT_FIGURES_PER_MONTH", "abc"), ("KNOWLEDGE_LIMIT_SCANNED_PAGES_PER_MONTH", " 12 "),
            ("KNOWLEDGE_LIMITS_ENFORCE", "TRUE"), ("KNOWLEDGE_LIMIT_WARN_PERCENT", "150"));
        Assert.Equal((0, 3000, 500, 12, true, 80), (o.MaxPdfs, o.MaxPages, o.MaxFigures, o.MaxScannedPages, o.Enforce, o.WarnPercent));
        Assert.Equal(90, Options(("KNOWLEDGE_LIMIT_WARN_PERCENT", "90")).WarnPercent);
    }

    [Fact]
    public void A_month_starts_at_midnight_in_dhaka_not_utc()
    {
        var o = Options();
        // 30 Nov 17:59 UTC is 23:59 in Dhaka; 18:00 UTC is already 1 December there.
        Assert.Equal(new DateOnly(2026, 11, 1), o.MonthOf(new DateTime(2026, 11, 30, 17, 59, 0, DateTimeKind.Utc)));
        Assert.Equal(new DateOnly(2026, 12, 1), o.MonthOf(new DateTime(2026, 11, 30, 18, 0, 0, DateTimeKind.Utc)));
        var utc = Options(("KNOWLEDGE_USAGE_TIME_ZONE", "UTC"));
        Assert.Equal(new DateOnly(2026, 11, 1), utc.MonthOf(new DateTime(2026, 11, 30, 23, 0, 0, DateTimeKind.Utc)));
    }

    [Theory]
    [InlineData(0, 10, "ok", 0)]
    [InlineData(7, 10, "ok", 70)]
    [InlineData(8, 10, "warning", 80)]
    [InlineData(10, 10, "reached", 100)]
    [InlineData(14, 10, "reached", 140)]
    [InlineData(2, 3, "ok", 66)]
    public void Each_metric_is_ok_then_warning_then_reached(int used, int limit, string state, int percent)
    {
        var m = KnowledgeUsageService.Metric("pdfs", "PDFs", used, limit, warnPercent: 80);
        Assert.Equal((state, percent), (m.State, m.Percent));
    }

    [Fact]
    public void A_limit_of_zero_means_no_limit()
    {
        var m = KnowledgeUsageService.Metric("pages", "Pages", 12_345, 0, 80);
        Assert.Equal(("unlimited", (int?)null, 0), (m.State, m.Percent, m.Limit));
    }

    [Theory]
    [InlineData("2026-12", 2026, 12)]
    [InlineData(" 2027-01 ", 2027, 1)]
    public void Months_are_read_as_year_and_month(string raw, int year, int month) =>
        Assert.Equal(new DateOnly(year, month, 1), KnowledgeUsageService.ParseMonth(raw));

    [Theory]
    [InlineData("2026-13")]
    [InlineData("12-2026")]
    [InlineData("2026-12-05")]
    [InlineData("")]
    [InlineData(null)]
    public void Anything_else_is_not_a_month(string? raw) => Assert.Null(KnowledgeUsageService.ParseMonth(raw));
}
