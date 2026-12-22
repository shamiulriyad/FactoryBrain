using System.Text.Json.Nodes;
using BunonBrain.Application.Abstractions.Interfaces;
using BunonBrain.Application.Access;
using BunonBrain.Application.Dtos.Access;
using BunonBrain.Application.Dtos.ExcelAi;
using BunonBrain.Domain.Entities;
using BunonBrain.Infrastructure.ExcelAi.Runtime;
using BunonBrain.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BunonBrain.Infrastructure.ExcelAi;

/// <summary>
/// Feedback on answers and the feature's own numbers (sections 17–18). Feedback: one thumbs up or down per person per
/// answer, with an optional reason, kept for evaluation. Metrics (administrators): runs and their outcomes, latency,
/// steps, tool errors and refusals, tokens, uploads and their refusals, queue depth, feedback, proposals approved or
/// rejected (the override rate), the circuit breaker, and alerts when the model's or the parser's failure rate is high.
/// Everything is computed from the stored runs; nothing personal is reported.
/// </summary>
public sealed class ExcelAiMetricsService : IExcelAiMetricsService
{
    public const string FeedbackKind = "feedback";
    public const int MaxReason = 500;
    public const int MaxDays = 90;
    /// <summary>An alert needs at least this many events, so one bad call in a quiet week is not an alert.</summary>
    public const int AlertMinimum = 5;
    public const double ModelFailureAlert = 0.2, ParseFailureAlert = 0.2, NegativeFeedbackAlert = 0.5;
    private static readonly HashSet<string> ModelFailures = new(StringComparer.Ordinal) { "model_unavailable", "invalid_reply", "time_limit" };
    /// <summary>Refusals because the file could not be read (the parser's failure rate); the others are rules working as meant.</summary>
    private static readonly HashSet<string> ParseFailures = new(StringComparer.Ordinal)
    {
        BunonBrain.Application.ExcelAi.Upload.RejectCodes.CorruptFile, BunonBrain.Application.ExcelAi.Upload.RejectCodes.CsvNotUtf8,
        BunonBrain.Application.ExcelAi.Upload.RejectCodes.NoData, BunonBrain.Application.ExcelAi.Upload.RejectCodes.EmptyFile,
        BunonBrain.Application.ExcelAi.Upload.RejectCodes.ScanFailed,
    };

    private readonly BunonBrainDbContext _db;
    private readonly ExcelAiRunQueue _queue;
    private readonly ExcelAiModelBreaker _breaker;

    private readonly ReadLanes? _lanes;

    public ExcelAiMetricsService(BunonBrainDbContext db, ExcelAiRunQueue queue, ExcelAiModelBreaker breaker, ReadLanes? lanes = null)
    {
        _db = db; _queue = queue; _breaker = breaker; _lanes = lanes;
    }

    public async Task<AccessResult<ExcelAiFeedbackDto>> FeedbackAsync(AccessContext caller, Guid runId, ExcelAiFeedbackWrite body, CancellationToken ct)
    {
        var rating = body?.Rating?.Trim().ToLowerInvariant() switch { "up" => 1, "down" => -1, _ => 0 };
        if (rating == 0) return AccessResult<ExcelAiFeedbackDto>.Invalid("rating_required", "Rate the answer up or down.");
        var reason = string.IsNullOrWhiteSpace(body!.Reason) ? null : body.Reason.Trim();
        if (reason is { Length: > MaxReason }) return AccessResult<ExcelAiFeedbackDto>.Invalid("reason_too_long", $"The reason has at most {MaxReason} characters.");
        var run = await _db.ExcelAiRuns.AsNoTracking().FirstOrDefaultAsync(r => r.Id == runId, ct);
        if (run is null || !caller.CanAccessFactory(run.FactoryId)) return AccessResult<ExcelAiFeedbackDto>.NotFound("run_not_found", "Run not found.");
        var open = await ExcelAiAccess.OpenAsync(_db, caller, run.FactoryId, ct);
        if (open.Error is not null) return open.Error.As<ExcelAiFeedbackDto>();
        if (run.UserId != caller.UserId && !open.Permissions!.Contains(Permissions.ExcelAiViewAllSessions))
            return AccessResult<ExcelAiFeedbackDto>.NotFound("run_not_found", "Run not found.");
        if (!await _db.ExcelAiMessages.AnyAsync(m => m.RunId == runId && m.Role == "ASSISTANT", ct))
            return AccessResult<ExcelAiFeedbackDto>.Conflict("no_answer", "This question has no answer to rate.");

        // One rating per person and answer: a second click changes it.
        var mine = await _db.ExcelAiDecisions.Where(d => d.RunId == runId && d.ActorUserId == caller.UserId && d.UserResponse == null).ToListAsync(ct);
        var row = mine.FirstOrDefault(d => JsonNode.Parse(d.BlockJson)?["kind"]?.GetValue<string>() == FeedbackKind);
        var now = DateTimeOffset.UtcNow;
        if (row is null)
        {
            row = new ExcelAiDecision { RunId = runId, FactoryId = run.FactoryId, BlockJson = new JsonObject { ["kind"] = FeedbackKind }.ToJsonString(), ActorUserId = caller.UserId, ActorEmail = caller.Email };
            _db.ExcelAiDecisions.Add(row);
        }
        row.Rating = rating;
        row.Reason = reason;
        row.CreatedAt = now;
        await _db.SaveChangesAsync(ct);
        return AccessResult<ExcelAiFeedbackDto>.Ok(new ExcelAiFeedbackDto(runId, rating > 0 ? "up" : "down", reason, now));
    }

    public async Task<AccessResult<ExcelAiMetricsDto>> MetricsAsync(AccessContext caller, Guid? factoryId, int? days, CancellationToken ct)
    {
        var open = await ExcelAiAccess.OpenAsync(_db, caller, factoryId, ct);
        if (open.Error is not null) return open.Error.As<ExcelAiMetricsDto>();
        if (!open.Permissions!.Contains(Permissions.ExcelAiManageSettings)) return AccessResult<ExcelAiMetricsDto>.Forbidden("permission_denied", "Only administrators see the usage numbers.");
        var span = Math.Clamp(days ?? 7, 1, MaxDays);
        var fid = open.Factory!.Id;
        var to = DateTimeOffset.UtcNow;
        var from = to.AddDays(-span);

        // Six independent reads, side by side when lanes are there (the tool steps follow the same runs by a subquery).
        var reads = ReadLanes.Start(_lanes, _db, ct);
        var runsT = reads.Run(x => x.ExcelAiRuns.AsNoTracking().Where(r => r.FactoryId == fid && r.StartedAt >= from)
            .Select(r => new { r.Id, r.Status, r.ErrorCode, r.StartedAt, r.EndedAt, r.StepCount, r.InputTokens, r.OutputTokens }).ToListAsync(ct));
        var toolsT = reads.Run(x => x.ExcelAiRunSteps.AsNoTracking()
            .Where(s => x.ExcelAiRuns.Any(r => r.Id == s.RunId && r.FactoryId == fid && r.StartedAt >= from) && s.Type == "TOOL")
            .GroupBy(s => s.Status).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct));
        var uploadsT = reads.Run(x => x.ExcelAiDatasets.AsNoTracking().Where(d => d.FactoryId == fid && d.Origin == "EXTERNAL" && d.CreatedAt >= from)
            .Select(d => new { d.Status, d.RejectCode }).ToListAsync(ct));
        var feedbackT = reads.Run(x => x.ExcelAiDecisions.AsNoTracking().Where(d => d.FactoryId == fid && d.CreatedAt >= from && d.Rating != null && d.UserResponse == null)
            .Select(d => d.Rating!.Value).ToListAsync(ct));
        var proposalsT = reads.Run(x => x.ExcelAiActions.AsNoTracking().Where(a => a.FactoryId == fid && a.Type == "APPLY_DRAFT" && a.CreatedAt >= from)
            .GroupBy(a => a.Status).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct));
        var exportsT = reads.Run(x => x.ExcelAiActions.AsNoTracking().CountAsync(a => a.FactoryId == fid && a.Type == "EXPORT" && a.CreatedAt >= from, ct));
        await Task.WhenAll(runsT, toolsT, uploadsT, feedbackT, proposalsT, exportsT);
        var runs = runsT.Result;
        var tools = toolsT.Result;
        var ended = runs.Where(r => r.Status == "SUCCEEDED" && r.EndedAt is not null).Select(r => (r.EndedAt!.Value - r.StartedAt).TotalMilliseconds).OrderBy(x => x).ToList();
        var failed = runs.Where(r => r.Status == "FAILED").ToList();
        var modelFailed = failed.Count(r => r.ErrorCode is { } c && ModelFailures.Contains(c));

        var uploads = uploadsT.Result;
        var rejected = uploads.Where(u => u.Status == "REJECTED").ToList();
        var parseFailed = rejected.Count(u => u.RejectCode is { } c && ParseFailures.Contains(c));

        var feedback = feedbackT.Result;
        var proposals = proposalsT.Result;
        int P(string s) => proposals.FirstOrDefault(p => p.Key == s)?.Count ?? 0;
        int T(string s) => tools.FirstOrDefault(t => t.Key == s)?.Count ?? 0;
        var exports = exportsT.Result;

        var alerts = new List<ExcelAiAlertDto>();
        void Rate(string code, int part, int whole, double threshold)
        {
            if (whole < AlertMinimum) return;
            var rate = (double)part / whole;
            if (rate >= threshold) alerts.Add(new ExcelAiAlertDto(code, Math.Round(rate, 3), threshold, part, whole));
        }
        Rate("model_failure_rate", modelFailed, runs.Count, ModelFailureAlert);
        Rate("parse_failure_rate", parseFailed, uploads.Count, ParseFailureAlert);
        Rate("negative_feedback_rate", feedback.Count(r => r < 0), feedback.Count, NegativeFeedbackAlert);
        if (_breaker.IsOpen) alerts.Add(new ExcelAiAlertDto("model_paused", 1, 1, ExcelAiModelBreaker.FailureThreshold, ExcelAiModelBreaker.FailureThreshold));

        var decided = P("APPROVED") + P("REJECTED");
        return AccessResult<ExcelAiMetricsDto>.Ok(new ExcelAiMetricsDto(
            fid, from, to,
            new ExcelAiRunMetricsDto(runs.Count, runs.Count(r => r.Status == "SUCCEEDED"), failed.Count, runs.Count(r => r.Status == "CANCELLED"),
                runs.Count(r => r.Status is "QUEUED" or "RUNNING"),
                failed.GroupBy(r => r.ErrorCode ?? "unknown").ToDictionary(g => g.Key, g => g.Count()),
                Percentile(ended, 0.5), Percentile(ended, 0.95), runs.Count == 0 ? 0 : Math.Round(runs.Average(r => r.StepCount), 1),
                runs.Sum(r => (long)(r.InputTokens ?? 0)), runs.Sum(r => (long)(r.OutputTokens ?? 0))),
            new ExcelAiToolMetricsDto(T("OK") + T("ERROR") + T("DENIED"), T("ERROR"), T("DENIED")),
            new ExcelAiUploadMetricsDto(uploads.Count, rejected.Count, parseFailed, rejected.GroupBy(u => u.RejectCode ?? "unknown").ToDictionary(g => g.Key, g => g.Count())),
            new ExcelAiFeedbackMetricsDto(feedback.Count(r => r > 0), feedback.Count(r => r < 0)),
            new ExcelAiProposalMetricsDto(P("PENDING_APPROVAL") + decided, P("APPROVED"), P("REJECTED"), P("PENDING_APPROVAL"), decided == 0 ? null : Math.Round((double)P("REJECTED") / decided, 3)),
            exports, _queue.Count, _breaker.IsOpen, _breaker.OpenUntil, alerts));
    }

    /// <summary>The p-th percentile (nearest rank) of sorted values, in whole milliseconds; null when there are none.</summary>
    public static long? Percentile(IReadOnlyList<double> sorted, double p)
    {
        if (sorted.Count == 0) return null;
        var rank = (int)Math.Ceiling(p * sorted.Count);
        return (long)Math.Round(sorted[Math.Clamp(rank - 1, 0, sorted.Count - 1)]);
    }
}
