using System.Globalization;
using BunonBrain.Application.Abstractions.Interfaces;
using BunonBrain.Application.Access;
using BunonBrain.Application.Attendance;
using BunonBrain.Application.Dtos.Rag;
using BunonBrain.Domain.Entities;
using BunonBrain.Infrastructure.Access;
using BunonBrain.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BunonBrain.Infrastructure.Rag;

/// <summary>
/// Deployment defaults for each company's monthly Knowledge limits, from the environment:
/// <list type="bullet">
/// <item><c>KNOWLEDGE_LIMIT_PDFS_PER_MONTH</c> (default 50), <c>KNOWLEDGE_LIMIT_PAGES_PER_MONTH</c> (3000),
/// <c>KNOWLEDGE_LIMIT_FIGURES_PER_MONTH</c> (500), <c>KNOWLEDGE_LIMIT_SCANNED_PAGES_PER_MONTH</c> (300); 0 = no limit.</item>
/// <item><c>KNOWLEDGE_LIMITS_ENFORCE</c>: true refuses new PDFs once a limit is reached; default false (warnings only).</item>
/// <item><c>KNOWLEDGE_LIMIT_WARN_PERCENT</c> (default 80): when a warning starts.</item>
/// <item><c>KNOWLEDGE_USAGE_TIME_ZONE</c> (default Asia/Dhaka): where a month starts.</item>
/// </list>
/// A platform administrator can override any of them per company (<see cref="KnowledgeUsageLimit"/>).
/// </summary>
public sealed record KnowledgeUsageOptions(int MaxPdfs, int MaxPages, int MaxFigures, int MaxScannedPages, bool Enforce, int WarnPercent, TimeZoneInfo Zone)
{
    public const int MaxLimit = 1_000_000;

    public static KnowledgeUsageOptions FromEnvironment(Func<string, string?> env)
    {
        static int Count(string? raw, int fallback) =>
            int.TryParse(raw?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) && v is >= 0 and <= MaxLimit ? v : fallback;
        var warn = int.TryParse(env("KNOWLEDGE_LIMIT_WARN_PERCENT")?.Trim(), out var w) && w is >= 1 and <= 100 ? w : 80;
        var zone = AttendanceRules.ResolveTimeZone(env("KNOWLEDGE_USAGE_TIME_ZONE")?.Trim() is { Length: > 0 } z ? z : AttendanceRules.DefaultTimeZone)
                   ?? AttendanceRules.ResolveTimeZone(AttendanceRules.DefaultTimeZone) ?? TimeZoneInfo.Utc;
        return new(
            Count(env("KNOWLEDGE_LIMIT_PDFS_PER_MONTH"), 50),
            Count(env("KNOWLEDGE_LIMIT_PAGES_PER_MONTH"), 3000),
            Count(env("KNOWLEDGE_LIMIT_FIGURES_PER_MONTH"), 500),
            Count(env("KNOWLEDGE_LIMIT_SCANNED_PAGES_PER_MONTH"), 300),
            string.Equals(env("KNOWLEDGE_LIMITS_ENFORCE")?.Trim(), "true", StringComparison.OrdinalIgnoreCase),
            warn,
            zone);
    }

    /// <summary>The first day of the local month <paramref name="utc"/> falls in.</summary>
    public DateOnly MonthOf(DateTime utc)
    {
        var local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Zone);
        return new DateOnly(local.Year, local.Month, 1);
    }
}

/// <summary>
/// Counts each company's PDFs, pages, figures and scanned pages per month and
/// compares them with its limits. By default this only warns; a company (or the
/// whole deployment) set to enforce refuses new PDFs once a limit is reached.
/// The PDF that crosses a limit is still taken: until Ask has read it, its
/// figures and scanned pages aren't known. Text documents aren't counted (they
/// cost no vision calls), and neither is the shared library's limit.
/// </summary>
public sealed class KnowledgeUsageService
{
    private readonly BunonBrainDbContext _db;
    private readonly KnowledgeUsageOptions _options;

    public KnowledgeUsageService(BunonBrainDbContext db, KnowledgeUsageOptions options) { _db = db; _options = options; }

    public KnowledgeUsageOptions Options => _options;

    /// <summary>"2026-12" → its first day; null for anything else.</summary>
    public static DateOnly? ParseMonth(string? raw) =>
        DateOnly.TryParseExact(raw?.Trim() + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

    /// <summary>One metric's state against its limit (0 = no limit).</summary>
    public static KnowledgeUsageMetric Metric(string key, string label, int used, int limit, int warnPercent)
    {
        if (limit <= 0) return new(key, label, used, 0, null, "unlimited");
        var percent = (int)Math.Min(999, Math.Floor(used * 100.0 / limit));
        var state = used >= limit ? "reached" : percent >= warnPercent ? "warning" : "ok";
        return new(key, label, used, limit, percent, state);
    }

    /// <summary>Records a PDF just added (its text layer's page count until Ask has read it).</summary>
    public async Task RecordUploadAsync(string documentId, Guid? factoryId, int pages, CancellationToken ct)
    {
        if (await _db.KnowledgeUsageEntries.AnyAsync(e => e.DocumentId == documentId, ct)) return;
        var now = DateTime.UtcNow;
        _db.KnowledgeUsageEntries.Add(new KnowledgeUsageEntry
        {
            DocumentId = documentId, FactoryId = factoryId, Month = _options.MonthOf(now), RecordedAt = now, Pages = Math.Max(0, pages),
        });
        await _db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// What the RAG service read from a PDF replaces the upload's estimate (the
    /// month stays the upload's). Tracked in <paramref name="db"/>, saved with the
    /// caller's next SaveChanges.
    /// </summary>
    public static async Task ApplyProcessedAsync(BunonBrainDbContext db, KnowledgeUsageOptions options, ManualDocument doc, PyRagPdfResult read, CancellationToken ct)
    {
        var entry = db.KnowledgeUsageEntries.Local.FirstOrDefault(e => e.DocumentId == doc.Id)
                    ?? await db.KnowledgeUsageEntries.FirstOrDefaultAsync(e => e.DocumentId == doc.Id, ct);
        if (entry is null)
        {
            // Added before usage was counted: it counts in the month Ask reads it.
            var now = DateTime.UtcNow;
            entry = new KnowledgeUsageEntry { DocumentId = doc.Id, FactoryId = doc.FactoryId, Month = options.MonthOf(now), RecordedAt = now };
            db.KnowledgeUsageEntries.Add(entry);
        }
        entry.Pages = read.Pages;
        entry.Figures = read.Figures;
        entry.Tables = read.Tables;
        entry.ScannedPages = read.ScannedPages;
        entry.Processed = true;
    }

    public async Task<KnowledgeUsageReport?> ReportAsync(Guid factoryId, DateOnly month, CancellationToken ct)
    {
        var factory = await _db.Factories.AsNoTracking().Where(f => f.Id == factoryId).Select(f => new { f.Id, f.Code, f.Name }).FirstOrDefaultAsync(ct);
        if (factory is null) return null;
        var limit = await _db.KnowledgeUsageLimits.AsNoTracking().FirstOrDefaultAsync(l => l.FactoryId == factoryId, ct);
        var totals = await Totals(month, factoryId).ToListAsync(ct);
        return Build(factory.Id, factory.Code, factory.Name, month, totals.FirstOrDefault(), limit);
    }

    /// <summary>Every company (active or not), busiest first.</summary>
    public async Task<List<KnowledgeUsageReport>> ReportAllAsync(DateOnly month, CancellationToken ct)
    {
        var factories = await _db.Factories.AsNoTracking().Select(f => new { f.Id, f.Code, f.Name }).ToListAsync(ct);
        var limits = await _db.KnowledgeUsageLimits.AsNoTracking().ToDictionaryAsync(l => l.FactoryId, ct);
        var totals = (await Totals(month, null).ToListAsync(ct)).Where(t => t.FactoryId is not null).ToDictionary(t => t.FactoryId!.Value);
        return factories
            .Select(f => Build(f.Id, f.Code, f.Name, month, totals.GetValueOrDefault(f.Id), limits.GetValueOrDefault(f.Id)))
            .OrderByDescending(r => r.Metrics.Max(m => m.Percent ?? 0))
            .ThenByDescending(r => r.Metrics[0].Used)
            .ThenBy(r => r.FactoryCode, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>This month's report for an upload to <paramref name="factoryId"/>; <c>UploadsBlocked</c> says whether to refuse it.</summary>
    public async Task<KnowledgeUsageReport?> CheckUploadAsync(Guid factoryId, CancellationToken ct) =>
        await ReportAsync(factoryId, _options.MonthOf(DateTime.UtcNow), ct);

    public async Task SetLimitsAsync(Guid factoryId, KnowledgeUsageLimitsRequest req, AccessContext caller, string? traceId, CancellationToken ct)
    {
        var row = await _db.KnowledgeUsageLimits.FirstOrDefaultAsync(l => l.FactoryId == factoryId, ct);
        var before = row is null ? "default" : Describe(row.MaxPdfs, row.MaxPages, row.MaxFigures, row.MaxScannedPages, row.Enforce);
        if (row is null)
        {
            row = new KnowledgeUsageLimit { FactoryId = factoryId };
            _db.KnowledgeUsageLimits.Add(row);
        }
        row.MaxPdfs = req.MaxPdfs;
        row.MaxPages = req.MaxPages;
        row.MaxFigures = req.MaxFigures;
        row.MaxScannedPages = req.MaxScannedPages;
        row.Enforce = req.Enforce;
        row.UpdatedAt = DateTime.UtcNow;
        row.UpdatedBy = caller.Email;
        _db.AuditLog.Add(AccessAudit.Entry(caller.Actor, "knowledge.limits.updated", "knowledge_usage_limit", factoryId.ToString(),
            before, Describe(req.MaxPdfs, req.MaxPages, req.MaxFigures, req.MaxScannedPages, req.Enforce),
            "Knowledge monthly limits changed.", traceId, factoryId));
        await _db.SaveChangesAsync(ct);
    }

    private static string Describe(int? pdfs, int? pages, int? figures, int? scans, bool? enforce) =>
        $"pdf={pdfs?.ToString() ?? "-"} pg={pages?.ToString() ?? "-"} fig={figures?.ToString() ?? "-"} scan={scans?.ToString() ?? "-"} enf={(enforce is null ? "-" : enforce.Value ? "y" : "n")}";

    private sealed record Total(Guid? FactoryId, int Pdfs, int Pages, int Figures, int ScannedPages, int Pending);

    private IQueryable<Total> Totals(DateOnly month, Guid? factoryId)
    {
        var q = _db.KnowledgeUsageEntries.AsNoTracking().Where(e => e.Month == month);
        if (factoryId is { } id) q = q.Where(e => e.FactoryId == id);
        return q.GroupBy(e => e.FactoryId).Select(g => new Total(
            g.Key, g.Count(), g.Sum(e => e.Pages), g.Sum(e => e.Figures), g.Sum(e => e.ScannedPages), g.Count(e => !e.Processed)));
    }

    private KnowledgeUsageReport Build(Guid id, string code, string name, DateOnly month, Total? t, KnowledgeUsageLimit? own)
    {
        var o = _options;
        var w = o.WarnPercent;
        var metrics = new List<KnowledgeUsageMetric>
        {
            Metric("pdfs", "PDFs", t?.Pdfs ?? 0, own?.MaxPdfs ?? o.MaxPdfs, w),
            Metric("pages", "Pages", t?.Pages ?? 0, own?.MaxPages ?? o.MaxPages, w),
            Metric("figures", "Charts, diagrams and pictures", t?.Figures ?? 0, own?.MaxFigures ?? o.MaxFigures, w),
            Metric("scannedPages", "Scanned pages", t?.ScannedPages ?? 0, own?.MaxScannedPages ?? o.MaxScannedPages, w),
        };
        var enforced = own?.Enforce ?? o.Enforce;
        var warnings = metrics
            .Where(m => m.State is "warning" or "reached")
            .Select(m => m.State == "reached"
                ? $"{m.Label}: {m.Used} of {m.Limit} this month, the limit is reached." + (enforced ? " New PDFs are refused until next month." : "")
                : $"{m.Label}: {m.Used} of {m.Limit} this month ({m.Percent}%).")
            .ToList();
        var blocked = enforced && metrics.Any(m => m.State == "reached");
        return new KnowledgeUsageReport(id, code, name, month.ToString("yyyy-MM", CultureInfo.InvariantCulture), enforced, w, metrics, warnings, blocked,
            t?.Pending ?? 0, new KnowledgeUsageLimitsDto(own?.MaxPdfs, own?.MaxPages, own?.MaxFigures, own?.MaxScannedPages, own?.Enforce));
    }
}
