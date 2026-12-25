using BunonBrain.Application.Access;
using BunonBrain.Application.Agents;
using BunonBrain.Application.Iot;
using System.Globalization;
using System.Text;
using System.Text.Json;
using BunonBrain.Infrastructure.Persistence;
using BunonBrain.Infrastructure.Production;
using BunonBrain.Domain.Entities;
using BunonBrain.Domain.Enums;
using BunonBrain.Application.Abstractions;
using BunonBrain.Application.Dtos.Agents;
using BunonBrain.Application.Abstractions.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace BunonBrain.Infrastructure.Services;

/// <summary>
/// The agents. Each agent is a shared template that works separately for
/// every company: a run reads only that company's own data (the floor agents:
/// its lines' output against plan, its orders at risk, its downtime and its
/// devices; the department agents: its buyer orders, plans, store, QC and
/// attendance, see <see cref="AgentDepartmentReadings"/>), asks the Python RAG service (<see cref="IPyRagClient"/>) one
/// question built from the agent's purpose and those readings, and stores
/// the answer (insight, approval, floor alert) under that company. A
/// platform administrator sees every company's agents; everyone else sees
/// only their own company's. No source cited → <see cref="AgentNoSourceException"/>;
/// service down → <see cref="PyRagUnavailableException"/>. Either way nothing is stored.
/// </summary>
public sealed class AgentRunService : IAgentRunService
{
    private readonly BunonBrainDbContext _db;
    private readonly IFloorAlertService _alerts;
    private readonly IProductionAnalysisService _production;
    private readonly IPyRagClient _rag;
    private readonly ILogger<AgentRunService> _log;

    public const string RunSource = "rag";
    /// <summary>The readings cover this many days, today included.</summary>
    public const int ReadingDays = 7;
    private const int MaxPerSlice = 8;
    private const int HistorySize = 10;

    public AgentRunService(
        BunonBrainDbContext db, IFloorAlertService alerts, IProductionAnalysisService production,
        IPyRagClient rag, ILogger<AgentRunService> log)
    { _db = db; _alerts = alerts; _production = production; _rag = rag; _log = log; }

    public async Task<AgentRunResponse> RunAsync(AccessContext caller, string agentId, Guid? factoryId, CancellationToken ct)
    {
        var agent = await _db.Agents.AsNoTracking().FirstOrDefaultAsync(a => a.Id == agentId, ct);
        if (agent is null) throw new KeyNotFoundException($"agent_not_found:{agentId}");
        var factory = await ResolveFactoryAsync(caller, factoryId, ct);

        var context = await ReadContextAsync(caller, agent, factory.Id, ct);
        // This company's own documents plus the shared library, never another company's.
        var result = await _rag.QueryAsync(BuildQuestion(agent, factory, context), _rag.Options.ScopeFor(factory.Id), ct);
        if (result.Sources.Count == 0 || string.IsNullOrWhiteSpace(result.Answer))
        {
            _log.LogInformation("Agent {AgentId} ({Factory}): RAG answer cited no source; nothing stored.", agent.Id, factory.Code);
            throw new AgentNoSourceException(result.Answer);
        }

        // The run's insight, approval and alert belong to the company it worked for.
        var persist = await PersistRunAsync(agent, result, context, factory.Id, ct);
        return new AgentRunResponse(
            Source: RunSource,
            AgentId: agentId,
            Insight: ToLite(persist.Insight),
            ApprovalPending: persist.ApprovalPending,
            ApprovalReason: persist.ApprovalReason,
            FloorAlertId: persist.FloorAlertId,
            ActivityEventId: persist.ActivityEventId,
            EnergyInsight: null,
            Warning: null
        );
    }

    public async Task<AgentRunResponse?> RunForMachineAsync(AccessContext caller, MachineAlert alert, CancellationToken ct)
    {
        var insightId = MachineInsightId.Of(alert.MachineId, alert.EventId);
        if (await _db.Insights.AsNoTracking().AnyAsync(i => i.Id == insightId, ct)) return null;
        var agent = await _db.Agents.AsNoTracking().FirstOrDefaultAsync(a => a.Id == MachineAgentRules.AgentId, ct)
            ?? throw new KeyNotFoundException($"agent_not_found:{MachineAgentRules.AgentId}");
        var factory = await ResolveFactoryAsync(caller, alert.FactoryId, ct);
        var machine = await _db.Machines.AsNoTracking().FirstOrDefaultAsync(m => m.Id == alert.MachineId && m.FactoryId == factory.Id, ct)
            ?? throw new KeyNotFoundException($"machine_not_found:{alert.MachineId}");
        var line = await _db.Workstations.AsNoTracking().Where(w => w.Id == machine.WorkstationId)
            .Join(_db.ProductionLines, w => w.LineId, l => l.Id, (w, l) => l.Name).FirstOrDefaultAsync(ct);

        var context = await ReadMachineAsync(machine, alert, ct);
        var question = MachineAgentRules.Question(agent.Purpose, factory.Name, machine.Code, machine.MachineType, line, alert.Condition, alert.Reason,
            context.Select(c => (c.Label, c.Value)));
        var result = await _rag.QueryAsync(question, _rag.Options.ScopeFor(factory.Id), ct);
        if (result.Sources.Count == 0 || string.IsNullOrWhiteSpace(result.Answer)) throw new AgentNoSourceException(result.Answer);

        var persist = await PersistRunAsync(agent, result, context, factory.Id, ct,
            new MachineRun(insightId, MachineAgentRules.Title(machine.Code, alert.Condition, alert.Simulated), MachineAgentRules.Action(machine.Code)));
        return new AgentRunResponse(RunSource, agent.Id, ToLite(persist.Insight), persist.ApprovalPending, persist.ApprovalReason,
            persist.FloorAlertId, persist.ActivityEventId, null, null);
    }

    /// <summary>One machine's sensors: the alert, the state and readings now, and the highest values of the last hour.</summary>
    private async Task<IReadOnlyList<AgentReading>> ReadMachineAsync(Machine machine, MachineAlert alert, CancellationToken ct)
    {
        var src = alert.Simulated ? "Machine sensor (SIMULATED)" : "Machine sensor";
        var list = new List<AgentReading> { new("machines", "Alert", alert.Reason, src) };
        var s = await _db.MachineStates.AsNoTracking().FirstOrDefaultAsync(x => x.MachineId == machine.Id, ct);
        if (s is not null) list.Add(new("machines", "Now", SensorText(s), src));
        var hour = DateTimeOffset.UtcNow.AddHours(-1);
        var max = await _db.MachineTelemetry.AsNoTracking().Where(t => t.MachineId == machine.Id && t.OccurredAt >= hour)
            .GroupBy(t => 1).Select(g => new { N = g.Count(), Temp = g.Max(t => t.TemperatureC), Vib = g.Max(t => t.VibrationMmS) }).FirstOrDefaultAsync(ct);
        if (max is not null && (max.Temp ?? max.Vib) is not null)
            list.Add(new("machines", "Highest in the last hour", string.Join(", ", new[] { Degrees(max.Temp), Vibration(max.Vib) }.OfType<string>()) + $" ({max.N} readings)", src));
        list.Add(new("machines", "Data source", alert.Simulated ? "SIMULATED: from the IoT simulator, not a real machine" : "REAL: from a registered sensor", src));
        return list;
    }

    private static string? Degrees(double? v) => v is { } x ? string.Create(CultureInfo.InvariantCulture, $"temperature {x:0.#} °C") : null;
    private static string? Vibration(double? v) => v is { } x ? string.Create(CultureInfo.InvariantCulture, $"vibration {x:0.#} mm/s") : null;

    private static string SensorText(MachineState s) => string.Join(", ", new[]
    {
        $"state {s.State}", Degrees(s.TemperatureC), Vibration(s.VibrationMmS),
        s.PowerWatts is { } w ? string.Create(CultureInfo.InvariantCulture, $"power {w:0} W") : null,
        string.IsNullOrWhiteSpace(s.ErrorCode) ? null : $"error {s.ErrorCode}",
    }.OfType<string>());

    /// <summary>
    /// One entry per agent per company the caller reaches, with that
    /// company's run counts (insights stored today / in total) and last run,
    /// and the RAG service's configured model. Status follows the service's health.
    /// </summary>
    public async Task<IReadOnlyList<AgentRosterItem>> RosterAsync(AccessContext caller, Guid? factoryId = null, CancellationToken ct = default)
    {
        // The RAG service's health is an HTTP call, not a query: ask it while the database answers.
        var healthTask = _rag.HealthAsync(ct);
        var agents = await _db.Agents.AsNoTracking().OrderBy(a => a.Id).ToListAsync(ct);
        var factories = await VisibleFactoriesAsync(caller, factoryId, ct);
        var today = DateTime.UtcNow.Date;
        var counts = await OpsScope.Insights(_db, caller)
            .GroupBy(i => new { i.FactoryId, i.AgentId })
            .Select(g => new { g.Key.FactoryId, g.Key.AgentId, Total = g.Count(), Today = g.Count(i => i.CreatedAt >= today), Last = g.Max(i => (DateTime?)i.CreatedAt) })
            .ToListAsync(ct);
        var health = await healthTask;
        var model = ModelLabel();
        var status = Ready(health) ? "ready" : "unavailable";

        var list = new List<AgentRosterItem>();
        foreach (var f in factories)
            foreach (var a in agents)
            {
                var c = counts.FirstOrDefault(x => x.AgentId == a.Id && x.FactoryId == f.Id);
                list.Add(Item(a, f, model, status, c?.Today ?? 0, c?.Total ?? 0, c?.Last));
            }
        return list;
    }

    /// <summary>How the agent works for one company, read without running it. Null when the agent does not exist.</summary>
    public async Task<AgentWorkingView?> WorkingAsync(AccessContext caller, string agentId, Guid? factoryId, CancellationToken ct)
    {
        var agent = await _db.Agents.AsNoTracking().FirstOrDefaultAsync(a => a.Id == agentId, ct);
        if (agent is null) return null;
        var factory = await ResolveFactoryAsync(caller, factoryId, ct);

        var healthTask = _rag.HealthAsync(ct); // an HTTP call: asked while the database answers
        var context = await ReadContextAsync(caller, agent, factory.Id, ct);
        var health = await healthTask;
        var o = _rag.Options;

        var runs = OpsScope.Insights(_db, caller).Where(i => i.AgentId == agent.Id && i.FactoryId == factory.Id);
        var insights = await runs.OrderByDescending(i => i.CreatedAt).Take(HistorySize).ToListAsync(ct);
        var ids = insights.Select(i => i.Id).ToList();
        var approvals = await _db.Approvals.AsNoTracking().Where(a => ids.Contains(a.InsightId))
            .Select(a => new { a.InsightId, a.Id, a.Stage }).ToListAsync(ct);
        var today = DateTime.UtcNow.Date;
        var total = await runs.CountAsync(ct);
        var todayCount = await runs.CountAsync(i => i.CreatedAt >= today, ct);

        var history = insights.Select(i =>
        {
            var apr = approvals.FirstOrDefault(a => a.InsightId == i.Id);
            return new AgentRunHistoryItem(
                i.Id, i.Title, i.Finding, Wire(i.Stage), i.Confidence, i.CreatedAt,
                i.Factors.Select(f => new AgentRunFactor(f.Label, f.Magnitude)).ToList(),
                i.Evidence.SelectMany(e => e.PreviewIds ?? new List<string>()).Distinct().ToList(),
                apr?.Id, apr is null ? null : Wire(apr.Stage));
        }).ToList();

        var risk = agent.Risk;
        return new AgentWorkingView(
            Agent: Item(agent, factory, ModelLabel(), Ready(health) ? "ready" : "unavailable", todayCount, total, insights.FirstOrDefault()?.CreatedAt),
            ReadingWindow: $"last {ReadingDays} days",
            Readings: context,
            Question: BuildQuestion(agent, factory, context),
            ApprovalRequired: risk != RiskTier.Low,
            ApprovalReason: risk != RiskTier.Low ? ApprovalReasonFor(agent) : null,
            AlertSeverity: Severity(risk).ToString().ToLowerInvariant(),
            Rag: new AgentRagStatus(health.Reachable, health.Ready, health.Qdrant, health.LlmProvider, health.LlmModel ?? o.LlmModel,
                o.EmbeddingModel, o.Collection, health.Error),
            History: history);
    }

    // ── Which company ────────────────────────────────────────────────────────

    private async Task<List<Factory>> VisibleFactoriesAsync(AccessContext caller, Guid? factoryId, CancellationToken ct)
    {
        var q = _db.Factories.AsNoTracking();
        if (caller.IsPlatform) q = q.Where(f => f.IsActive);
        else
        {
            var ids = caller.FactoryIds.ToList();
            q = q.Where(f => ids.Contains(f.Id));
        }
        if (factoryId is { } only) q = q.Where(f => f.Id == only);
        return await q.OrderBy(f => f.Name).ToListAsync(ct);
    }

    /// <summary>
    /// The company a run or preview is for: the one asked for (when the caller
    /// reaches it), else the caller's only company. Throws
    /// <see cref="KeyNotFoundException"/> (factory_not_found) for a company out
    /// of reach and <see cref="AgentFactoryRequiredException"/> when the
    /// caller reaches several and chose none.
    /// </summary>
    private async Task<Factory> ResolveFactoryAsync(AccessContext caller, Guid? factoryId, CancellationToken ct)
    {
        if (factoryId is { } wanted)
        {
            var f = OpsScope.CanReach(caller, wanted) ? await _db.Factories.AsNoTracking().FirstOrDefaultAsync(x => x.Id == wanted, ct) : null;
            return f ?? throw new KeyNotFoundException(FactoryNotFound);
        }
        var visible = await VisibleFactoriesAsync(caller, null, ct);
        return visible.Count == 1 ? visible[0] : throw new AgentFactoryRequiredException();
    }

    /// <summary>The <see cref="KeyNotFoundException"/> message for a company out of reach.</summary>
    public const string FactoryNotFound = "factory_not_found";

    // ── Context: this company's readings the question is about ──────────────

    private async Task<IReadOnlyList<AgentReading>> ReadContextAsync(AccessContext caller, AgentDefinition agent, Guid factoryId, CancellationToken ct)
    {
        var slices = agent.ContextSlices;
        bool all = slices.Contains("*");
        bool lines = all || slices.Contains("lines"), targets = all || slices.Contains("targets"),
             orders = all || slices.Contains("orders"), machines = all || slices.Contains("machines");
        var readings = new List<AgentReading>();
        var inv = CultureInfo.InvariantCulture;

        if (lines || targets || orders)
        {
            var res = await _production.SummaryAsync(caller, new SummaryQuery(null, null, null, null, null, factoryId), ct);
            if (res.Value is { } sum)
            {
                const string src = "Production output vs plan";
                if (targets && sum.Totals.Planned > 0)
                    readings.Add(new AgentReading("targets", "Whole factory",
                        string.Create(inv, $"output {sum.Totals.Actual} vs plan {sum.Totals.Planned} pcs ({Pct(sum.Totals.AchievementPct)} of target), efficiency {Pct(sum.Totals.EfficiencyPct)}, downtime {sum.Totals.DowntimeMinutes:0.#} min, {sum.FromDate} to {sum.ToDate}"),
                        src));
                if (lines || targets)
                {
                    // Lines furthest behind plan first; the question is about what needs attention.
                    foreach (var r in sum.ByLine.Where(r => (r.Planned > 0 && (r.AchievementPct ?? 0) < 100) || r.DowntimeMinutes > 0 || r.Reject > 0)
                                                .OrderBy(r => r.AchievementPct ?? 0).Take(MaxPerSlice))
                        readings.Add(new AgentReading(lines ? "lines" : "targets", r.Label,
                            string.Create(inv, $"output {r.Actual} vs plan {r.Planned} pcs ({Pct(r.AchievementPct)}), efficiency {Pct(r.EfficiencyPct)}, downtime {r.DowntimeMinutes:0.#} min, rework {r.Rework}, reject {r.Reject}"),
                            src));
                    var names = sum.ByLine.GroupBy(r => r.Key).ToDictionary(g => g.Key, g => g.First().Label);
                    foreach (var b in sum.Bottlenecks.Where(b => b.Operation is not null).Take(MaxPerSlice))
                        readings.Add(new AgentReading("lines", $"{names.GetValueOrDefault(b.LineId, b.LineId)} bottleneck",
                            string.Create(inv, $"style {b.StyleCode}: slowest operation {b.Operation}{(b.CapacityPerHour is { } c ? $", about {c:0} pcs/hour" : "")}"),
                            "Line balance (time study)"));
                }
                if (orders)
                    foreach (var o in sum.OrderRisks.Where(o => o.Level is "high" or "medium").Take(MaxPerSlice))
                        readings.Add(new AgentReading("orders", $"Order {o.OrderNumber}",
                            string.Create(inv, $"{o.Level} risk of missing due date {o.DueDate}, {o.RemainingQuantity} pcs left, needs {Rate(o.RequiredRatePerLineHour)} per line-hour, running at {Rate(o.ObservedRatePerLineHour)}"),
                            "Order due dates vs output rate"));
            }
        }

        if (machines)
        {
            var lineIds = ProductionScope.LineIds(_db, caller, factoryId);
            var since = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-(ReadingDays - 1));
            var stops = await _db.ProductionOutputEvents.AsNoTracking()
                .Where(e => !e.IsSuperseded && e.ProductionDate >= since && e.DowntimeMinutes > 0 && lineIds.Contains(e.LineId))
                .GroupBy(e => new { e.LineId, e.DowntimeReason })
                .Select(g => new { g.Key.LineId, g.Key.DowntimeReason, Minutes = g.Sum(e => e.DowntimeMinutes ?? 0), Times = g.Count() })
                .OrderByDescending(x => x.Minutes).Take(MaxPerSlice).ToListAsync(ct);
            var lineNames = await _db.ProductionLines.AsNoTracking().Where(l => lineIds.Contains(l.Id)).ToDictionaryAsync(l => l.Id, l => l.Name, ct);
            foreach (var s in stops)
                readings.Add(new AgentReading("machines", $"{lineNames.GetValueOrDefault(s.LineId, s.LineId)} downtime",
                    string.Create(inv, $"{s.Minutes:0.#} min stopped in {s.Times} hourly records, reason: {(string.IsNullOrWhiteSpace(s.DowntimeReason) ? "not given" : s.DowntimeReason)}"),
                    "Hourly output records (downtime)"));

            // Machines whose own sensors show a problem now (an alert raised, stopped or in error).
            var sensors = await _db.MachineStates.AsNoTracking()
                .Where(s => s.FactoryId == factoryId && !s.InMaintenance)
                .Join(_db.Machines, s => s.MachineId, m => m.Id, (s, m) => new { State = s, m.Code, m.WorkstationId })
                .Where(x => _db.Workstations.Any(w => w.Id == x.WorkstationId && lineIds.Contains(w.LineId)))
                .OrderBy(x => x.Code).ToListAsync(ct);
            foreach (var x in sensors
                .Select(x => new { x.State, x.Code, Raised = JsonSerializer.Deserialize<string[]>(x.State.ActiveConditions) ?? Array.Empty<string>() })
                .Where(x => x.Raised.Length > 0 || x.State.State is MachineStates.Error or MachineStates.Stopped)
                .OrderByDescending(x => x.Raised.Length).Take(MaxPerSlice))
                readings.Add(new AgentReading("machines", $"Machine {x.Code}",
                    SensorText(x.State) + (x.Raised.Length == 0 ? "" : $"; alerts: {string.Join(", ", x.Raised.Select(MachineAgentRules.Label))}"),
                    x.State.SourceType == IotSourceTypes.Simulated ? "Machine sensor (SIMULATED)" : "Machine sensor"));

            var devices = await _db.Devices.AsNoTracking()
                .Where(d => d.FactoryId == factoryId && d.Status != "Disabled" && (d.Status == "Maintenance" || d.ConnectionStatus == "Offline"))
                .OrderBy(d => d.Code).Take(MaxPerSlice).ToListAsync(ct);
            foreach (var d in devices)
                readings.Add(new AgentReading("machines", $"Device {d.Code} ({d.Name})",
                    d.Status == "Maintenance"
                        ? $"under maintenance{(d.StatusReason is { Length: > 0 } why ? $": {why}" : "")}"
                        : $"offline, last seen {(d.LastSeenAt is { } seen ? seen.UtcDateTime.ToString("yyyy-MM-dd HH:mm", inv) + " UTC" : "never")}",
                    "IoT devices"));
        }

        // The department agents read their own module's records. "*" (the
        // manager) stays on the floor readings above.
        if (slices.Contains(AgentDepartmentReadings.Merch))
            await AgentDepartmentReadings.ReadMerchAsync(_db, factoryId, MaxPerSlice, readings, ct);
        if (slices.Contains(AgentDepartmentReadings.Planning))
            await AgentDepartmentReadings.ReadPlanningAsync(_db, caller, factoryId, MaxPerSlice, readings, ct);
        if (slices.Contains(AgentDepartmentReadings.Stock))
            await AgentDepartmentReadings.ReadStockAsync(_db, factoryId, MaxPerSlice, readings, ct);
        if (slices.Contains(AgentDepartmentReadings.Quality))
            await AgentDepartmentReadings.ReadQualityAsync(_db, caller, factoryId, MaxPerSlice, readings, ct);
        if (slices.Contains(AgentDepartmentReadings.Workforce))
            await AgentDepartmentReadings.ReadWorkforceAsync(_db, caller, factoryId, MaxPerSlice, readings, ct);
        return readings;
    }

    /// <summary>What the agent looks at, in words, for the question when nothing is flagged.</summary>
    internal static string Scope(AgentDefinition agent)
    {
        var s = agent.ContextSlices;
        if (s.Contains("*") || s.All(x => x is "lines" or "targets" or "orders" or "machines")) return "line, order or machine";
        var words = s.Select(x => x switch
        {
            AgentDepartmentReadings.Merch => "buyer order, milestone or order document",
            AgentDepartmentReadings.Planning => "production order or line plan",
            AgentDepartmentReadings.Stock => "store item",
            AgentDepartmentReadings.Quality => "QC inspection or defect",
            AgentDepartmentReadings.Workforce => "attendance or overtime record",
            "lines" => "line", "targets" => "target", "orders" => "order", "machines" => "machine",
            _ => x
        }).Distinct().ToList();
        return words.Count == 1 ? words[0] : string.Join(", ", words.Take(words.Count - 1)) + " or " + words[^1];
    }

    private static string Pct(double? v) => v is { } x ? string.Create(CultureInfo.InvariantCulture, $"{x:0.#}%") : "n/a";
    private static string Rate(double? v) => v is { } x ? string.Create(CultureInfo.InvariantCulture, $"{x:0.#} pcs") : "n/a";

    private static string BuildQuestion(AgentDefinition agent, Factory factory, IReadOnlyList<AgentReading> context)
    {
        var q = new StringBuilder();
        q.AppendLine($"Role: {agent.Purpose}");
        q.AppendLine($"Company: {factory.Name}");
        q.AppendLine();
        if (context.Count == 0)
        {
            q.AppendLine($"No {Scope(agent)} of this company is behind plan or flagged in the last {ReadingDays} days.");
            q.AppendLine("According to the documents, which routine checks should be done now?");
        }
        else
        {
            q.AppendLine($"Current floor readings (last {ReadingDays} days):");
            foreach (var c in context) q.AppendLine($"- {c.Label}: {c.Value}");
            q.AppendLine();
            q.AppendLine("According to the documents, what are the likely causes and the corrective actions for these items? Answer in English.");
        }
        return q.ToString();
    }

    private static AgentRosterItem Item(AgentDefinition a, Factory f, string model, string status, int today, int total, DateTime? last) => new(
        a.Id, a.Name, a.NameBn, a.Purpose, a.PurposeBn, a.Risk, a.Execution, model, a.ContextSlices, status,
        today, total, a.Glyph, f.Id, f.Code, f.Name, last);

    private string ModelLabel()
    {
        var o = _rag.Options;
        return $"RAG · {o.LlmModel} · {o.EmbeddingModel} ({o.Collection})";
    }

    private static bool Ready(PyRagHealth h) => h.Reachable && h.Ready && h.Qdrant == "healthy";

    private static string ApprovalReasonFor(AgentDefinition agent) =>
        $"{agent.Name} is configured as {agent.Risk.ToString().ToLowerInvariant()} risk";

    private static FloorAlertSeverity Severity(RiskTier risk) =>
        risk == RiskTier.High ? FloorAlertSeverity.Critical : risk == RiskTier.Medium ? FloorAlertSeverity.Warn : FloorAlertSeverity.Info;

    private static string Wire(Stage s) => JsonNamingPolicy.SnakeCaseLower.ConvertName(s.ToString());

    // ── Persist: insight, approval, alert, activity ─────────────────────────

    private async Task<PersistResult> PersistRunAsync(AgentDefinition agent, PyRagAnswer result, IReadOnlyList<AgentReading> context, Guid factoryId, CancellationToken ct, MachineRun? machine = null)
    {
        var title = machine?.Title ?? Headline(result.Answer);
        var risk = agent.Risk;
        var insight = new Insight
        {
            Id = machine?.InsightId ?? $"ins-{Guid.NewGuid():N}",
            FactoryId = factoryId,
            AgentId = agent.Id,
            AgentLabel = agent.Name,
            Title = title,
            TitleBn = title,
            Finding = result.Answer,
            FindingBn = result.Answer,
            // What the agent looked at: the readings it put in the question.
            Factors = context.Select(c => new InsightFactor { Label = c.Label, LabelBn = c.Label, Magnitude = c.Value, MagnitudeBn = c.Value }).ToList(),
            Recommendation = new InsightRecommendation
            {
                Title = title,
                TitleBn = title,
                Action = machine?.Action ?? string.Empty,
                ActionBn = machine?.Action ?? string.Empty,
                RiskTier = risk,
                TargetStage = Stage.PendingApproval
            },
            Evidence = new List<EvidenceRow>
            {
                new()
                {
                    // The cited chunks (file + page). Filter stays null: the jsonb
                    // column can't take a Dictionary without dynamic JSON.
                    Domain = "manuals",
                    Count = result.Sources.Count,
                    PreviewIds = result.Sources.Select(s => s.Page is { } p ? $"{s.Source} p.{p}" : s.Source).Distinct().ToList()
                }
            },
            Stage = Stage.PendingApproval,
            // Similarity of the best cited chunk; a retrieval score, not a model-reported certainty.
            Confidence = Math.Clamp(result.Sources.Max(s => s.Score), 0.0, 1.0),
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        _db.Insights.Add(insight);

        var approvalPending = risk != RiskTier.Low;
        string? approvalReason = approvalPending ? ApprovalReasonFor(agent) : null;
        string? approvalId = null;
        if (approvalPending)
        {
            var app = new ApprovalRequest
            {
                Id = $"apr-{Guid.NewGuid():N}",
                FactoryId = factoryId,
                InsightId = insight.Id,
                Title = insight.Title,
                TitleBn = insight.TitleBn,
                Reason = approvalReason,
                RiskTier = risk,
                Stage = Stage.PendingApproval,
                CreatedAt = DateTime.UtcNow
            };
            _db.Approvals.Add(app);
            approvalId = app.Id;
        }

        var alert = await _alerts.PushAsync(new FloorAlert
        {
            Id = $"alert-{Guid.NewGuid():N}",
            FactoryId = factoryId,
            Channel = "whatsapp_sim",
            InsightId = insight.Id,
            ApprovalId = approvalId,
            BodyEn = $"{agent.Name}: {title}",
            BodyBn = $"{agent.NameBn}: {title}",
            Severity = Severity(risk),
            CreatedAt = DateTime.UtcNow,
            Read = false
        }, ct);

        var act = new ActivityEvent
        {
            Id = $"act-{Guid.NewGuid():N}",
            Actor = agent.Id,
            ActorLabel = agent.Name,
            Verb = "ran",
            VerbBn = "চলেছে",
            Target = insight.Title,
            TargetBn = insight.TitleBn,
            Outcome = "completed",
            IsoDate = DateTime.UtcNow
        };
        _db.ActivityEvents.Add(act);

        await _db.SaveChangesAsync(ct);
        return new PersistResult(insight, approvalPending, approvalReason, alert.Id, act.Id, approvalId);
    }

    /// <summary>First sentence (or line) of the answer, at most 140 characters.</summary>
    internal static string Headline(string answer)
    {
        var text = answer.Trim().TrimStart('*', '#', '-', ' ');
        var end = text.IndexOfAny(new[] { '\n', '.', '।', '?', '!' });
        var first = (end > 0 ? text[..(end + (text[end] == '\n' ? 0 : 1))] : text).Replace("**", "").Trim();
        return first.Length <= 140 ? first : first[..139].TrimEnd() + "…";
    }

    private static InsightLiteDto ToLite(Insight i) => new(
        i.Id, i.Title, i.TitleBn, i.Finding, i.FindingBn,
        i.Recommendation.Title, i.Recommendation.Action,
        i.Recommendation.RiskTier.ToString().ToLowerInvariant(),
        i.Stage.ToString().ToLowerInvariant(), i.Confidence);

    /// <summary>What a run about one machine stores instead of the general wording.</summary>
    private sealed record MachineRun(string InsightId, string Title, string Action);

    private sealed record PersistResult(
        Insight Insight, bool ApprovalPending, string? ApprovalReason,
        string FloorAlertId, string ActivityEventId, string? ApprovalId);
}
