using BunonBrain.Application.Access;
using BunonBrain.Application.Attendance;
using BunonBrain.Infrastructure.Persistence;
using BunonBrain.Domain.Entities;
using BunonBrain.Domain.Enums;
using BunonBrain.Application.Dtos.Qc;
using BunonBrain.Application.Abstractions.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace BunonBrain.Infrastructure.Services;

public sealed class QcService : IQcService
{
    private static readonly string[] Operations = { "cutting", "sewing", "buttonhole", "top_stitch", "qc_inspection", "finishing" };
    private static readonly string[] Lines     = { "line-1", "line-2", "line-3", "line-4", "line-5", "line-6" };

    private readonly BunonBrainDbContext _db;
    private readonly IFloorAlertService _alerts;
    public QcService(BunonBrainDbContext db, IFloorAlertService alerts)
    { _db = db; _alerts = alerts; }

    public async Task<QcDefectsResponse> BuildAsync(CancellationToken ct)
    {
        var cells = await _db.QcDefects.AsNoTracking().ToListAsync(ct);
        var operations = cells.Select(c => new QcOperationStats(
            c.Operation, c.LineId,
            c.Weeks.Select(w => new QcWeekBucket(w.WeekStart, w.Inspected, w.Defects, w.Major, w.Minor, w.Rework)).ToList(),
            new QcTotals(c.InspectedTotal, c.DefectsTotal, c.MajorTotal, c.MinorTotal, c.ReworkTotal)
        )).ToList();

        var candidates = operations.Select(o => new QcTopOperation(
            o.Operation, o.LineId,
            Rate(o.Totals.Defects, o.Totals.Inspected),
            Rate(o.Totals.Rework, o.Totals.Inspected)
        )).ToList();

        var topByDefect = candidates.OrderByDescending(x => x.DefectRatePct).Take(5).ToList();
        var topByRework = candidates.OrderByDescending(x => x.ReworkRatePct).Take(5).ToList();

        return new QcDefectsResponse(operations, topByDefect, topByRework,
            new QcMeta(
                Simulated: true,
                Source: "Simulated — Bosch-shaped defect/rework seed (no live QA capture, no external data file)",
                DefectSource: "Demo seed · Bosch-shaped taxonomy (cutting / sewing / buttonhole / top_stitch / qc_inspection / finishing)",
                GeneratedAt: DateTime.UtcNow,
                Notes: "Deterministic per-cell PRNG seed; same calendar day → identical payload (except generatedAt)."
            ));
    }

    public async Task<QcFlagResponse> FlagAsync(AccessContext caller, QcFlagRequest req, CancellationToken ct)
    {
        double worst = Math.Max(req.DefectRatePct ?? 0, req.ReworkRatePct ?? 0);
        var risk = worst >= 6 ? RiskTier.High : worst >= 3 ? RiskTier.Medium : RiskTier.Low;

        var stamp = ($"{req.Operation}-{req.LineId}").Replace('/', '-').Replace(' ', '-').ToLowerInvariant();
        // A flag belongs to the person's factory; the id includes it so two factories' flags never overwrite each other.
        // It also includes the day: flagging again the same day updates that flag, on a later day it is a new record.
        var factoryId = OpsScope.HomeFactory(caller);
        var now = DateTime.UtcNow;
        var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(now, AttendanceRules.ResolveTimeZone(AttendanceRules.DefaultTimeZone)!));
        var id = factoryId is { } f ? $"qc-flag-{f:N}-{day:yyyyMMdd}-{stamp}" : $"qc-flag-{day:yyyyMMdd}-{stamp}";

        var opTitle = req.Operation.Replace('_', ' ');
        // RemoveEmptyEntries: an id like "line--1" used to yield an empty
        // word and crash on w[0] (the validator now also rejects such ids).
        var lineTitle = string.Join(' ', req.LineId.Replace('-', ' ')
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(w => char.ToUpperInvariant(w[0]) + w[1..]));

        var insight = new Insight
        {
            Id = id,
            FactoryId = factoryId,
            AgentId = "qc-flag",
            AgentLabel = "QC Flag",
            Title  = $"Flagged {opTitle} on {lineTitle}",
            TitleBn = $"{lineTitle}-এ {opTitle} ফ্ল্যাগ করা হয়েছে",
            Finding  = $"User flagged {opTitle} on {lineTitle}. Defect rate {(req.DefectRatePct?.ToString("F2") ?? "—")}%, rework rate {(req.ReworkRatePct?.ToString("F2") ?? "—")}%. {(string.IsNullOrEmpty(req.Note) ? "No additional note." : "Note: " + req.Note)}",
            FindingBn = $"ইউজার {lineTitle}-এ {opTitle} ফ্ল্যাগ করেছেন। ত্রুটির হার {(req.DefectRatePct?.ToString("F2") ?? "—")}%, রি-ওয়ার্ক হার {(req.ReworkRatePct?.ToString("F2") ?? "—")}%।",
            Recommendation = new InsightRecommendation
            {
                Title = $"Review {opTitle} on {lineTitle}",
                TitleBn = $"{lineTitle}-এ {opTitle} পর্যালোচনা করুন",
                Action = $"Open the {opTitle} trend for {lineTitle}, validate the rate against the line-board SAH, and create an approval if the trend needs intervention.",
                ActionBn = $"{lineTitle}-এর {opTitle} প্রবণতা দেখুন, লাইন-বোর্ডের লক্ষ্যমাত্রার সাথে যাচাই করুন এবং প্রবণতা হস্তক্ষেপের প্রয়োজন হলে একটি অনুমোদন তৈরি করুন।",
                RiskTier = risk,
                TargetStage = Stage.Suggested
            },
            Confidence = 0.55,
            CreatedAt = now,
            UpdatedAt = now
        };

        var existing = await _db.Insights.FirstOrDefaultAsync(i => i.Id == id, ct);
        if (existing is null) await _db.Insights.AddAsync(insight, ct);
        else
        {
            // The new rates replace the old ones; when it was first raised and how far it was handled stay.
            insight.CreatedAt = existing.CreatedAt;
            insight.Stage = existing.Stage;
            insight.Pinned = existing.Pinned;
            _db.Entry(existing).CurrentValues.SetValues(insight);
            existing.Recommendation = insight.Recommendation;
        }

        await _db.ActivityEvents.AddAsync(new ActivityEvent
        {
            Id = $"act-{Guid.NewGuid():N}",
            Actor = "user",
            ActorLabel = "You",
            Verb = "flagged",
            VerbBn = "ফ্ল্যাগ করেছেন",
            Target = $"{opTitle} ({lineTitle})",
            TargetBn = $"{opTitle} ({lineTitle})",
            Outcome = "flagged",
            IsoDate = DateTime.UtcNow
        }, ct);

        await _db.SaveChangesAsync(ct);

        return new QcFlagResponse(id, DateTime.UtcNow);
    }

    private static double Rate(int part, int whole)
        => whole <= 0 ? 0 : Math.Round((double)part / whole * 100, 2);
}
