using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using BunonBrain.Application.Access;
using BunonBrain.Application.Dtos.ExcelAi;
using BunonBrain.Application.ExcelAi.Catalog;
using BunonBrain.Application.ExcelAi.Runtime;
using BunonBrain.Application.ExcelAi.Skills;
using BunonBrain.Application.ExcelAi.Upload;
using BunonBrain.Application.Iot;
using BunonBrain.Application.Planning;
using BunonBrain.Application.Production;
using BunonBrain.Domain.Entities;
using BunonBrain.Infrastructure.ExcelAi.Upload;
using BunonBrain.Infrastructure.Planning;
using Microsoft.EntityFrameworkCore;

namespace BunonBrain.Infrastructure.ExcelAi.Runtime;

// The analysis skills as tools (build prompt sections 8–9). Planning data is read the way the
// Planning module reads it (lines, capacity settings, shifts, holidays, allocations) and only
// within the caller's factory and lines; nothing is written. A skill's inputs are stored with
// its result ("state"), so a simulation starts from exactly what the proposal used.
internal sealed partial class ExcelAiToolbox
{
    private const int MaxWindowDays = CapacityService.MaxDays;
    private const int MaxGivenLines = 30;
    private const int MaxDelayOrders = 100;

    private readonly Dictionary<string, (string Tool, JsonObject Stored)> _results = new(StringComparer.Ordinal);
    private IReadOnlySet<string>? _excelPerms;
    private SkillRuleset? _ruleset;
    private FactoryClock? _clock;

    /// <summary>The factory's ruleset, once a skill used it (the run records its version).</summary>
    public SkillRuleset? UsedRuleset => _ruleset;

    private static readonly HashSet<string> SkillTools = new(StringComparer.Ordinal)
    {
        AgentTools.ComputeCapacity, AgentTools.ProposeAllocation, AgentTools.Simulate, AgentTools.Reconcile,
        AgentTools.ForecastDelayRisk, AgentTools.QualityDhu, AgentTools.Pivot,
    };

    private async Task<Outcome> SkillAsync(ToolCall call, ExcelAiStepLabel label, CancellationToken ct)
    {
        var raw = call.Args;
        try
        {
            return call.Tool switch
            {
                AgentTools.ComputeCapacity => await CapacityToolAsync(raw, label, false, ct),
                AgentTools.ProposeAllocation => await CapacityToolAsync(raw, label, true, ct),
                AgentTools.Simulate => await SimulateAsync(raw, label, ct),
                AgentTools.Reconcile => await ReconcileAsync(raw, label, ct),
                AgentTools.ForecastDelayRisk => await DelayAsync(raw, label, ct),
                AgentTools.QualityDhu => await DhuAsync(raw, label, ct),
                _ => await PivotAsync(raw, label, ct),
            };
        }
        catch (ArgError e) { return Fail("error", raw, label, e.Message); }
    }

    // ── Capacity, allocation, simulation ────────────────────────────────────

    /// <summary>Pieces on the line's first working day without overtime.</summary>
    private static decimal? PerDay(LineCapacity c, decimal smv) =>
        c.Line.Days.Where(d => d.ProductiveMinutes > 0).OrderBy(d => d.Date).Select(d => (decimal?)SkillValues.Round(c.Line.Operators!.Value * (decimal)d.ProductiveMinutes * c.Line.EfficiencyPct!.Value / 100m / smv)).FirstOrDefault();

    private sealed record PlanBuild(PlanInput Input, bool Given, string Scope, Guid? StyleId);

    private async Task<Outcome> CapacityToolAsync(JsonObject raw, ExcelAiStepLabel label, bool allocate, CancellationToken ct)
    {
        var requests = allocate ? Requests(raw) : new List<PlanRequest>();
        var (build, error) = await PlanAsync(raw, requests, label, ct);
        if (error is not null) return error;
        var input = build!.Input;
        var r = await RulesetAsync(ct);
        label = Label(label, ("lines", input.Lines.Count.ToString(CultureInfo.InvariantCulture)));

        ToolTable table;
        JsonObject extra;
        if (allocate)
        {
            var a = Allocator.Allocate(input, r);
            table = Allocator.Table(a, input);
            extra = Allocator.Extra(a, input, r);
        }
        else
        {
            var caps = input.Lines.Select(l => Allocator.Capacity(l, input.Smv, input.Overtime, r)).ToList();
            table = CapacityTable(caps, input, r);
            extra = new JsonObject
            {
                ["skill"] = "capacity", ["smv"] = input.Smv, ["smvSource"] = input.SmvSource, ["from"] = Iso(input.From), ["to"] = Iso(input.To),
                ["ruleset"] = r.ToJson(), ["formula"] = Allocator.Formula,
            };
        }
        extra["inputs"] = build.Given ? "given in the question" : "planning setup of the factory";
        var stored = EvidenceCodec.Table(table, Array.Empty<string>(), build.Given ? null : PlanSource(input, build.Scope, raw), null, Array.Empty<string>(), extra);
        stored["state"] = new JsonObject { ["args"] = raw.DeepClone(), ["input"] = InputJson(input) };
        return Ok(stored, (JsonObject)raw.DeepClone(), label);
    }

    private static ToolTable CapacityTable(IReadOnlyList<LineCapacity> caps, PlanInput input, SkillRuleset r)
    {
        var columns = new[]
        {
            SkillValues.Group("line", "string", "Production line."),
            SkillValues.Metric("operators", "operators", "Operators assumed."),
            SkillValues.Metric("efficiency_pct", "%", "Line efficiency assumed."),
            SkillValues.Metric("working_days", "days", "Working days in the window (days off and holidays excluded)."),
            SkillValues.Metric("pieces_per_day", "pcs/day", "Operators × productive minutes of a full day × efficiency ÷ 100 ÷ SMV (first working day)."),
            SkillValues.Metric("window_capacity", "pcs", "Sum of capacity over the window's working days, plus overtime."),
            SkillValues.Metric("overtime_capacity", "pcs", "Sum of the capacity overtime adds."),
            SkillValues.Metric("committed", "pcs", "Sum of pieces already committed in the window."),
            SkillValues.Metric("max_planned", "pcs", "Window capacity × max planned utilisation (ruleset)."),
            SkillValues.Metric("room", "pcs", "Sum of pieces that still fit under the cap."),
            SkillValues.Field("status", "string", "ok, incomplete (inputs missing) or unavailable."),
            SkillValues.Field("note", "string", "What is missing or why the line is unavailable."),
        };
        var rows = caps.Select(c => new object?[]
        {
            c.Line.Name, c.Line.Operators is { } o ? (decimal)o : null, c.Line.EfficiencyPct, (decimal)c.WorkingDays,
            c.Complete ? PerDay(c, input.Smv) : null,
            c.Complete ? c.Capacity : null, c.Complete ? c.OvertimeCapacity : null, SkillValues.Round(c.Line.Committed), c.Complete ? c.CapLimit : null,
            c.Complete && c.Line.Unavailable is null ? c.Room : null,
            c.Line.Unavailable is not null ? "unavailable" : c.Complete ? "ok" : "incomplete",
            c.Line.Unavailable ?? (c.Complete ? null : string.Join(" ", c.Missing)),
        }).ToList();
        var ok = caps.Where(c => c.Complete).ToList();
        var totals = new object?[]
        {
            null, null, null, null, null, ok.Sum(c => c.Capacity), ok.Sum(c => c.OvertimeCapacity), caps.Sum(c => SkillValues.Round(c.Line.Committed)),
            ok.Sum(c => c.CapLimit), ok.Where(c => c.Line.Unavailable is null).Sum(c => c.Room), null, null,
        };
        var notes = new List<string> { $"SMV {input.Smv} min ({input.SmvSource}); max planned utilisation {r.MaxUtilizationPct}% ({r.Label})." };
        if (input.Overtime is { } ot) notes.Add($"Overtime {ot.HoursPerDay} h a day on the first {ot.Days} working day(s).");
        return new ToolTable(columns, rows, totals, rows.Count, false, 0, notes, new BlockPeriod(input.From, input.To), $"Line capacity · {Iso(input.From)} – {Iso(input.To)}");
    }

    private async Task<Outcome> SimulateAsync(JsonObject raw, ExcelAiStepLabel label, CancellationToken ct)
    {
        if (!(await ExcelPermsAsync(ct)).Contains(Permissions.ExcelAiSimulate))
            return Fail("denied", raw, label, "This person's role can't run simulations.");
        var baseId = Str(raw, "base") ?? throw new ArgError("Give \"base\": the id of a propose_allocation (or simulate) result, e.g. \"t2\".");
        if (!_results.TryGetValue(baseId, out var b) || b.Stored["state"] is not JsonObject state || state["input"] is not JsonObject inputJson)
            return Fail("error", raw, label, $"{baseId} is not an allocation proposal of this run; run propose_allocation first.");
        var before = ReadInput(inputJson);

        // A window change rebuilds the lines for the new window (same arguments otherwise).
        var after = before;
        var newFrom = Date(raw, "from"); var newTo = Date(raw, "to"); var newDays = Int(raw, "workingDays");
        if (newFrom is not null || newTo is not null || newDays is not null)
        {
            var args = (JsonObject)state["args"]!.DeepClone();
            if (args["given"] is JsonObject g) { if (newDays is not null) g["workingDays"] = newDays; if (newFrom is { } nf) args["from"] = Iso(nf); }
            else { if (newFrom is { } nf) args["from"] = Iso(nf); if (newTo is { } nt) args["to"] = Iso(nt); }
            var (build, error) = await PlanAsync(args, before.Requests, label, ct);
            if (error is not null) return error;
            after = build!.Input;
        }
        var scenario = new Scenario(Str(raw, "label"), Overtime(raw), Dec(raw, "efficiencyChangePts") ?? 0, Int(raw, "operatorsChange") ?? 0,
            StrList(raw, "unavailableLines"), Int(raw, "materialDelayDays") ?? 0, Int(raw, "quantity"), Date(raw, "dueDate"));
        if (scenario.MaterialDelayDays is < 0 or > 60) throw new ArgError("materialDelayDays must be 0 to 60.");
        if (scenario.Quantity is <= 0 or > 10_000_000) throw new ArgError("quantity must be 1 to 10,000,000.");
        if (scenario.IsEmpty && ReferenceEquals(after, before)) throw new ArgError("Describe a change: overtime, efficiencyChangePts, operatorsChange, unavailableLines, materialDelayDays, quantity, dueDate or a new window.");
        after = Allocator.Apply(after, scenario);

        var r = await RulesetAsync(ct);
        var ra = Allocator.Allocate(before, r);
        var rb = Allocator.Allocate(after, r);
        var name = scenario.Label ?? "scenario";
        var table = Allocator.CompareTable(ra, rb, after, name);
        var extra = new JsonObject
        {
            ["skill"] = "simulation", ["base"] = baseId, ["scenario"] = Allocator.DescribeScenario(scenario),
            ["unallocatedBefore"] = ra.Unallocated, ["unallocatedAfter"] = rb.Unallocated, ["unallocatedChange"] = rb.Unallocated - ra.Unallocated,
            ["allocatedBefore"] = ra.Allocated, ["allocatedAfter"] = rb.Allocated,
            ["assumptions"] = new JsonArray(rb.Assumptions.Select(x => (JsonNode)JsonValue.Create(x)!).ToArray()),
            ["warnings"] = new JsonArray(rb.Warnings.Select(x => (JsonNode)JsonValue.Create(x)!).ToArray()),
            ["ruleset"] = r.ToJson(), ["writes"] = "nothing: a simulation never changes factory data",
        };
        var source = b.Stored["internal"] is JsonObject io ? io.Deserialize<InternalSourceRef>(JsonOpts) : null;
        var stored = EvidenceCodec.Table(table, Array.Empty<string>(), source, null, Array.Empty<string>(), extra);
        stored["state"] = new JsonObject { ["args"] = state["args"]!.DeepClone(), ["input"] = InputJson(after) };
        return Ok(stored, (JsonObject)raw.DeepClone(), Label(label, ("scenario", name)));
    }

    /// <summary>The allocator's input: the person's own numbers ("given"), or the factory's planning setup for a window.</summary>
    private async Task<(PlanBuild? Build, Outcome? Error)> PlanAsync(JsonObject raw, IReadOnlyList<PlanRequest> requests, ExcelAiStepLabel label, CancellationToken ct)
    {
        var clock = await ClockAsync(ct);
        var overtime = Overtime(raw);
        var given = raw["given"] as JsonObject;
        var smvGiven = Dec(raw, "smv");
        if (smvGiven is <= 0 or > 1000) throw new ArgError("smv must be above 0 and at most 1000 minutes.");

        if (given is not null)
        {
            var smv = smvGiven ?? throw new ArgError("With \"given\" numbers, give \"smv\" too.");
            var dayCount = Int(given, "workingDays") ?? throw new ArgError("given.workingDays is required (1 to 93).");
            var minutes = Dec(given, "minutesPerDay") ?? throw new ArgError("given.minutesPerDay is required (productive minutes a day).");
            if (dayCount is < 1 or > MaxWindowDays) throw new ArgError($"given.workingDays must be 1 to {MaxWindowDays}.");
            if (minutes is <= 0 or > 1440) throw new ArgError("given.minutesPerDay must be above 0 and at most 1440.");
            var start = Date(raw, "from") ?? clock.Today(DateTimeOffset.UtcNow).AddDays(1);
            // The person's working days, laid on the factory calendar (days off and holidays skipped) to date the result.
            var dates = new List<DateOnly>();
            for (var d = start; dates.Count < dayCount && d.DayNumber - start.DayNumber < 400; d = d.AddDays(1)) if (clock.IsCapacityDay(d)) dates.Add(d);
            if (dates.Count < dayCount) { dates.Clear(); for (var i = 0; i < dayCount; i++) dates.Add(start.AddDays(i)); }
            var end = dates[^1];
            var set = dates.ToHashSet();
            var calendar = Enumerable.Range(0, end.DayNumber - start.DayNumber + 1).Select(i => start.AddDays(i))
                .Select(d => new CapacityDay(d, set.Contains(d) ? (double)minutes : 0)).ToList();
            if (given["lines"] is not JsonArray gl || gl.Count is 0 or > MaxGivenLines) throw new ArgError($"given.lines: 1 to {MaxGivenLines} lines with name, operators, efficiencyPct and committed.");
            var lines = new List<PlanLine>();
            foreach (var n in gl)
            {
                if (n is not JsonObject lo || Str(lo, "name") is not { } name) throw new ArgError("Each given line needs a \"name\".");
                var ops = Int(lo, "operators"); var eff = Dec(lo, "efficiencyPct"); var committed = Dec(lo, "committed") ?? 0;
                if (ops is < 0 or > 10_000 || eff is < 0 or > 200 || committed < 0) throw new ArgError($"Line {name}: operators 0–10000, efficiencyPct 0–200, committed ≥ 0.");
                lines.Add(new PlanLine(name, name, ops, eff, calendar, committed, null, false, "given in the question", "given in the question"));
            }
            if (lines.Select(l => l.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != lines.Count) throw new ArgError("Line names must differ.");
            return (new PlanBuild(new PlanInput(smv, "given in the question", start, end, lines, requests, overtime), true, "given", null), null);
        }

        // Factory data: the planning source's permission, the caller's factory and lines.
        if (!await PlanningAllowedAsync(ct))
            return (null, Fail("denied", raw, label, "source_not_allowed: This person's role can't read production planning data."));
        var from = Date(raw, "from") ?? throw new ArgError("Give \"from\" and \"to\" (yyyy-MM-dd), or \"given\" numbers.");
        var to = Date(raw, "to") ?? throw new ArgError("Give \"to\" (yyyy-MM-dd).");
        if (to < from) throw new ArgError("\"to\" can't be before \"from\".");
        if (to.DayNumber - from.DayNumber + 1 > MaxWindowDays) throw new ArgError($"A window covers at most {MaxWindowDays} days.");

        decimal smvValue; string smvSource; Guid? styleId = null;
        if (Str(raw, "style") is { } code)
        {
            var style = await _db.ProductionStyles.AsNoTracking().Include(s => s.Operations)
                .FirstOrDefaultAsync(s => s.FactoryId == _session.FactoryId && s.Code.ToUpper() == code.Trim().ToUpper(), ct);
            if (style is null) throw new ArgError($"No style '{code}' in this factory.");
            styleId = style.Id;
            var (smv, basis) = StyleSmv.Resolve(style.ApprovedSmv, style.Operations.Select(o => o.Smv));
            if (smvGiven is { } sg) { smvValue = sg; smvSource = $"given in the question (style {style.Code})"; }
            else if (smv is null) throw new ArgError($"Style {style.Code} has no SMV (no approved SMV and no complete operation bulletin). Ask the person for the SMV and pass \"smv\".");
            else { smvValue = (decimal)Math.Round(smv.Value, 4); smvSource = $"style {style.Code}, {ProductionWire.SmvBasisName(basis)}"; }
        }
        else if (smvGiven is { } sg2) { smvValue = sg2; smvSource = "given in the question"; }
        else throw new ArgError("Give \"style\" (a style code) or \"smv\".");

        var linesQ = _db.ProductionLines.AsNoTracking().Where(l => l.FactoryId == _session.FactoryId);
        if (_caller.IsLineScoped) { var mine = _caller.LineIds.ToList(); linesQ = linesQ.Where(l => mine.Contains(l.Id)); }
        var all = await linesQ.OrderBy(l => l.Name).ToListAsync(ct);
        var wanted = StrList(raw, "lines");
        if (wanted is { Count: > 0 })
        {
            var unknown = wanted.Where(w => !all.Any(l => Same(w, l))).ToList();
            // A line outside the caller's scope looks exactly like one that doesn't exist (GT-4).
            if (unknown.Count > 0) return (null, Fail("denied", raw, label, $"No line {string.Join(", ", unknown)} in this person's scope. Lines: {string.Join(", ", all.Select(l => l.Name))}."));
            all = all.Where(l => wanted.Any(w => Same(w, l))).ToList();
        }
        if (all.Count == 0) return (null, Fail("error", raw, label, "No production line is in this person's scope."));

        var ids = all.Select(l => l.Id).ToList();
        var settings = await _db.LineCapacitySettings.AsNoTracking().Where(s => ids.Contains(s.LineId)).ToDictionaryAsync(s => s.LineId, ct);
        var assigned = await _db.Assignments.AsNoTracking().Where(a => ids.Contains(a.LineId) && a.EndAt == null && a.Status == "Active")
            .GroupBy(a => a.LineId).Select(g => new { g.Key, Count = g.Select(a => a.WorkerId).Distinct().Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        var allocs = await _db.ProductionAllocations.AsNoTracking()
            .Where(a => ids.Contains(a.LineId) && (a.Status == AllocationStatuses.Planned || a.Status == AllocationStatuses.Active) && a.PlannedStart <= to && a.PlannedEnd >= from)
            .ToListAsync(ct);
        var orderStyles = await _db.ProductionOrders.AsNoTracking().Where(o => allocs.Select(a => a.OrderId).Contains(o.Id)).ToDictionaryAsync(o => o.Id, o => o.StyleId, ct);
        var days = Enumerable.Range(0, to.DayNumber - from.DayNumber + 1).Select(i => from.AddDays(i)).Select(d => new CapacityDay(d, clock.CapacityMinutes(d))).ToList();
        var overrides = raw["overrides"] as JsonObject;

        var lines2 = new List<PlanLine>();
        foreach (var l in all)
        {
            settings.TryGetValue(l.Id, out var st);
            int? ops = st?.PlannedOperators; string? opsSrc = ops is null ? null : "line capacity settings";
            if (ops is null && assigned.TryGetValue(l.Id, out var n) && n > 0) { ops = n; opsSrc = "workers assigned to the line"; }
            decimal? eff = st?.EfficiencyPct is { } e ? (decimal)e : null; string? effSrc = eff is null ? null : "line capacity settings";
            var mineAllocs = allocs.Where(a => a.LineId == l.Id).ToList();
            var committed = mineAllocs.Sum(a => (decimal)CapacityEstimator.Commit(a.Id, a.OrderId, "", a.Quantity, a.PlannedStart, a.PlannedEnd, a.Status, from, to, clock.IsCapacityDay).OverlappingQuantity);
            var other = styleId is { } sid && mineAllocs.Any(a => orderStyles.TryGetValue(a.OrderId, out var os) && os != sid);
            if (overrides is not null && overrides.FirstOrDefault(kv => Same(kv.Key, l)).Value is JsonObject ov)
            {
                if (Int(ov, "operators") is { } oo) { if (oo is < 0 or > 10_000) throw new ArgError("operators must be 0 to 10000."); ops = oo; opsSrc = "given in the question"; }
                if (Dec(ov, "efficiencyPct") is { } oe) { if (oe is < 0 or > 200) throw new ArgError("efficiencyPct must be 0 to 200."); eff = oe; effSrc = "given in the question"; }
                if (Dec(ov, "committed") is { } oc) { if (oc < 0) throw new ArgError("committed can't be negative."); committed = oc; }
            }
            lines2.Add(new PlanLine(l.Id, l.Name, ops, eff, days, SkillValues.Round(committed), l.IsActive ? null : "The line is deactivated.", other, opsSrc, effSrc));
        }
        var scope = _caller.IsLineScoped ? "your lines" : "your factory";
        return (new PlanBuild(new PlanInput(smvValue, smvSource, from, to, lines2, requests, overtime), false, scope, styleId), null);
    }

    private static List<PlanRequest> Requests(JsonObject raw)
    {
        var list = new List<PlanRequest>();
        if (raw["requests"] is JsonArray arr)
        {
            if (arr.Count is 0 or > 20) throw new ArgError("requests: 1 to 20 items with label, quantity and dueDate.");
            foreach (var n in arr)
            {
                if (n is not JsonObject o) throw new ArgError("Each request is an object.");
                list.Add(Request(o, $"request {list.Count + 1}"));
            }
        }
        else list.Add(Request(raw, "the request"));
        return list;
    }

    private static PlanRequest Request(JsonObject o, string fallback)
    {
        var q = Int(o, "quantity") ?? throw new ArgError("Give \"quantity\": the pieces to place.");
        if (q is < 1 or > 10_000_000) throw new ArgError("quantity must be 1 to 10,000,000.");
        return new PlanRequest(Str(o, "label") ?? fallback, q, Date(o, "dueDate"));
    }

    private static OvertimeSpec? Overtime(JsonObject raw)
    {
        if (raw["overtime"] is not JsonObject o) return null;
        var h = Dec(o, "hoursPerDay") ?? throw new ArgError("overtime.hoursPerDay is required.");
        var d = Int(o, "days") ?? throw new ArgError("overtime.days is required.");
        if (h is <= 0 or > 8) throw new ArgError("overtime.hoursPerDay must be above 0 and at most 8.");
        if (d is < 1 or > MaxWindowDays) throw new ArgError($"overtime.days must be 1 to {MaxWindowDays}.");
        return new OvertimeSpec(h, d, StrList(o, "lines"));
    }

    private InternalSourceRef PlanSource(PlanInput input, string scope, JsonObject raw) =>
        new(DataCatalog.ProductionPlans, "Production lines, capacity settings, shifts, holidays and allocations", DateTimeOffset.UtcNow, input.From, input.To, scope, null, Hash(raw));

    // ── Delay risk ──────────────────────────────────────────────────────────

    private async Task<Outcome> DelayAsync(JsonObject raw, ExcelAiStepLabel label, CancellationToken ct)
    {
        if (!await PlanningAllowedAsync(ct))
            return Fail("denied", raw, label, "source_not_allowed: This person's role can't read production planning data.");
        var within = Int(raw, "dueWithinDays") ?? 30;
        if (within is < 1 or > 180) throw new ArgError("dueWithinDays must be 1 to 180.");
        var clock = await ClockAsync(ct);
        var now = DateTimeOffset.UtcNow;
        var today = clock.Today(now);
        var fid = _session.FactoryId;

        var lineFilter = StrList(raw, "lines");
        var lines = await _db.ProductionLines.AsNoTracking().Where(l => l.FactoryId == fid).ToListAsync(ct);
        var visible = lines.Where(l => _caller.CanAccessLine(l.Id, fid)).ToList();
        if (lineFilter is { Count: > 0 })
        {
            var unknown = lineFilter.Where(w => !visible.Any(l => Same(w, l))).ToList();
            if (unknown.Count > 0) return Fail("denied", raw, label, $"No line {string.Join(", ", unknown)} in this person's scope.");
            visible = visible.Where(l => lineFilter.Any(w => Same(w, l))).ToList();
        }
        var lineIds = visible.Select(l => l.Id).ToList();
        var restrict = _caller.IsLineScoped || lineFilter is { Count: > 0 };

        var horizon = today.AddDays(within);
        var q = PlanningScope.Orders(_db, _caller).Where(o => o.FactoryId == fid && o.DueDate <= horizon
            && (o.Status == ProductionOrderStatus.Planned || o.Status == ProductionOrderStatus.InProgress || o.Status == ProductionOrderStatus.OnHold));
        // A line-scoped person (or a line filter) sees orders that have work on those lines only.
        if (restrict) q = q.Where(o => _db.ProductionAllocations.Any(a => a.OrderId == o.Id && a.Status != AllocationStatuses.Cancelled && lineIds.Contains(a.LineId)));
        var orders = await q.OrderBy(o => o.DueDate).ThenBy(o => o.OrderNumber).Take(MaxDelayOrders + 1).ToListAsync(ct);
        var more = orders.Count > MaxDelayOrders;
        if (more) orders = orders.Take(MaxDelayOrders).ToList();
        var ids = orders.Select(o => o.Id).ToList();
        var outputs = await OrderOutputs.ForOrdersAsync(_db, fid, ids, clock, IotSourceTypes.Real, now, ct);
        var allocs = await _db.ProductionAllocations.AsNoTracking().Where(a => ids.Contains(a.OrderId) && a.Status != AllocationStatuses.Cancelled).ToListAsync(ct);
        var styleIds = orders.Select(o => o.StyleId).Distinct().ToList();
        var styles = await _db.ProductionStyles.AsNoTracking().Where(s => styleIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Code, ct);

        var list = orders.Select(o =>
        {
            var mine = allocs.Where(a => a.OrderId == o.Id).ToList();
            decimal? perDay = null;
            foreach (var a in mine.Where(a => a.Status is AllocationStatuses.Planned or AllocationStatuses.Active && a.PlannedEnd > today))
            {
                var wd = 0;
                for (var d = a.PlannedStart; d <= a.PlannedEnd; d = d.AddDays(1)) if (clock.IsCapacityDay(d)) wd++;
                if (wd > 0) perDay = (perDay ?? 0) + a.Quantity / (decimal)wd;
            }
            var output = outputs.GetValueOrDefault(o.Id);
            return new DelayOrder(o.OrderNumber, o.Buyer, styles.GetValueOrDefault(o.StyleId), o.Quantity, output?.Produced, o.DueDate, mine.Sum(a => a.Quantity), perDay,
                output?.CompletedDays ?? Array.Empty<(DateOnly, int)>(), output?.Basis ?? "NONE");
        }).ToList();
        var r = await RulesetAsync(ct);
        var scope = restrict ? string.Join(", ", visible.Select(l => l.Name)) : "your factory";
        var res = DelayRisk.Assess(list, today, clock.IsCapacityDay, r, scope);
        var table = res.Table!;
        if (more) table = table with { Truncated = true, Notes = table.Notes.Append($"Only the first {MaxDelayOrders} orders by due date are checked.").ToList() };
        if (orders.Count == 0) table = table with { Notes = table.Notes.Append($"No open order is due by {Iso(horizon)} in this scope.").ToList() };
        res.Extra["dueBy"] = Iso(horizon);
        var src = new InternalSourceRef(DataCatalog.ProductionPlans, "Production orders, allocations and counted output", now, today, horizon, scope, IotSourceTypes.Real, Hash(raw));
        return Ok(EvidenceCodec.Table(table, Array.Empty<string>(), src, null, Array.Empty<string>(), res.Extra), (JsonObject)raw.DeepClone(), label);
    }

    // ── Table skills: reconcile, DHU, pivot ─────────────────────────────────

    private sealed record TableRef(SkillTable Table, InternalSourceRef? Internal, ExternalSourceRef? External, IReadOnlyList<string> Quality);

    private async Task<Outcome> ReconcileAsync(JsonObject raw, ExcelAiStepLabel label, CancellationToken ct)
    {
        var (a, ea) = await TableAsync(raw["a"], raw, label, "a", ct); if (ea is not null) return ea;
        var (b, eb) = await TableAsync(raw["b"], raw, label, "b", ct); if (eb is not null) return eb;
        var keys = Pairs(raw, "keys").Select(p => new ReconcileKey(p.A, p.B)).ToList();
        var compares = new List<ReconcileCompare>();
        if (raw["compare"] is JsonArray arr)
            foreach (var n in arr)
            {
                if (n is not JsonObject o || Str(o, "a") is not { } ca) throw new ArgError("Each compare item needs \"a\" (and \"b\" when the name differs).");
                compares.Add(new ReconcileCompare(ca, Str(o, "b") ?? ca, Dec(o, "tolerancePct"), Dec(o, "toleranceAbs")));
            }
        var r = await RulesetAsync(ct);
        var res = Reconciler.Run(a!.Table, b!.Table, keys, compares, r);
        if (res.Error is not null) return Fail("error", raw, label, res.Error);
        return Ok(StoreTable(res, new[] { a, b }), (JsonObject)raw.DeepClone(), Label(label, ("a", a.Table.Label), ("b", b.Table.Label)));
    }

    private async Task<Outcome> DhuAsync(JsonObject raw, ExcelAiStepLabel label, CancellationToken ct)
    {
        var (t, e) = await TableAsync(raw["table"], raw, label, "table", ct); if (e is not null) return e;
        var r = await RulesetAsync(ct);
        var res = QualityDhu.Run(t!.Table, Str(raw, "defects") ?? throw new ArgError("Give \"defects\": the defects column."), Str(raw, "inspected"),
            StrList(raw, "groupBy") ?? new List<string>(), r);
        if (res.Error is not null) return Fail("error", raw, label, res.Error);
        return Ok(StoreTable(res, new[] { t }), (JsonObject)raw.DeepClone(), Label(label, ("source", t.Table.Label)));
    }

    private async Task<Outcome> PivotAsync(JsonObject raw, ExcelAiStepLabel label, CancellationToken ct)
    {
        var (t, e) = await TableAsync(raw["table"], raw, label, "table", ct); if (e is not null) return e;
        var res = Pivot.Run(t!.Table, Str(raw, "rows") ?? throw new ArgError("Give \"rows\": a column."), Str(raw, "columns") ?? throw new ArgError("Give \"columns\": a column."),
            Str(raw, "value"), Str(raw, "agg") ?? "sum");
        if (res.Error is not null) return Fail("error", raw, label, res.Error);
        return Ok(StoreTable(res, new[] { t }), (JsonObject)raw.DeepClone(), Label(label, ("source", t.Table.Label)));
    }

    private static JsonObject StoreTable(SkillOutput res, IReadOnlyList<TableRef> inputs)
    {
        var internals = inputs.Select(i => i.Internal).OfType<InternalSourceRef>().ToList();
        var externals = inputs.Select(i => i.External).OfType<ExternalSourceRef>().ToList();
        var stored = EvidenceCodec.Table(res.Table!, Array.Empty<string>(), internals.FirstOrDefault(), externals.FirstOrDefault(),
            inputs.SelectMany(i => i.Quality).Distinct().ToList(), res.Extra, internals.Skip(1).ToList(), externals.Skip(1).ToList());
        return stored;
    }

    /// <summary>A table to analyse: {"dataset":"&lt;id&gt;","sheet":"&lt;name&gt;"} (confirmed columns) or {"result":"t2"} (an earlier table of this run).</summary>
    private async Task<(TableRef? Ref, Outcome? Error)> TableAsync(JsonNode? spec, JsonObject raw, ExcelAiStepLabel label, string field, CancellationToken ct)
    {
        if (spec is not JsonObject o) throw new ArgError($"Give \"{field}\": {{\"dataset\":\"<id>\",\"sheet\":\"<name>\"}} or {{\"result\":\"t2\"}}.");
        if (Str(o, "result") is { } id)
        {
            if (!_results.TryGetValue(id, out var res)) return (null, Fail("error", raw, label, $"There is no result {id} in this run."));
            using var doc = JsonDocument.Parse(res.Stored.ToJsonString());
            var ev = EvidenceCodec.Evidence(id, res.Tool, doc.RootElement);
            if (ev.Table is null) return (null, Fail("error", raw, label, $"{id} ({res.Tool}) has no table."));
            var personal = res.Stored["personal"] is JsonArray pa ? pa.Select(x => x?.GetValue<string>()).OfType<string>().ToHashSet(StringComparer.Ordinal) : new HashSet<string>();
            var cols = ev.Table.Columns.Select(c => new SkillColumn(c.Name, c.Type, personal.Contains(c.Name))).ToList();
            var quality = ev.QualityNotes.ToList();
            if (ev.Table.Truncated) quality.Add($"{id} holds only part of its rows; the analysis uses the {ev.Table.Rows.Count} rows kept.");
            return (new TableRef(new SkillTable($"{id} ({ev.Table.SourceLabel})", cols, ev.Table.Rows), ev.Internal, ev.External, quality), null);
        }
        var (d, sp, error) = await FindSheetAsync(raw, new ToolArgs(Dataset: Str(o, "dataset"), Sheet: Str(o, "sheet")), label, ct);
        if (error is not null) return (null, error);
        var mapping = ExcelAiUploadService.ReadMapping(d!).Sheets.FirstOrDefault(x => x.Sheet == sp!.Sheet);
        if (d!.Status != "READY" || mapping is null)
            return (null, Fail("error", raw, label, $"The person has not confirmed what the columns of {d.FileName} / {sp!.Sheet} mean. Ask them to confirm the columns first."));
        var sheet = (await ParsedAsync(d, ct))?.FirstOrDefault(s => s.Name == sp!.Sheet);
        if (sheet is null) return (null, Fail("error", raw, label, $"The data of {d.FileName} is no longer available; it must be uploaded again."));
        var source = DatasetSource.Build(d.Id, d.FileName, sheet, mapping);
        var blocked = mapping.Quality.Columns.Where(q => q.Status == QualityStatus.Blocking).Select(q => q.Concept).ToHashSet(StringComparer.Ordinal);
        var columns = source.Columns.Select(c => new SkillColumn(c.Name, c.Type, c.Personal,
            blocked.Contains(c.Name) ? $"'{c.Name}' of {d.FileName} failed the data-quality check; tell the person what is wrong and don't use it." : null)).ToList();
        var notes = mapping.Quality.Columns.Where(q => q.Status == QualityStatus.Warning).Select(q => $"{d.FileName}: {q.Concept}: {q.Empty} empty, {q.Invalid} not valid, {q.OutOfRange} out of range").ToList();
        return (new TableRef(new SkillTable($"{d.FileName} · {sp!.Sheet}", columns, sheet.Rows), null, new ExternalSourceRef(d.Id, d.FileName, sp.Sheet), notes), null);
    }

    // ── Shared ──────────────────────────────────────────────────────────────

    private async Task<IReadOnlySet<string>> ExcelPermsAsync(CancellationToken ct)
    {
        if (_excelPerms is not null) return _excelPerms;
        var open = await ExcelAiAccess.OpenAsync(_db, _caller, _session.FactoryId, ct);
        _excelPerms = open.Permissions ?? new HashSet<string>();
        return _excelPerms;
    }

    /// <summary>Planning data through Excel AI: the factory-data switch and the planning source's own permission (as query_internal).</summary>
    private async Task<bool> PlanningAllowedAsync(CancellationToken ct) =>
        (await ExcelPermsAsync(ct)).Contains(Permissions.ExcelAiQueryInternal) && DataCatalog.Allowed(DataCatalog.Find(DataCatalog.ProductionPlans)!, _caller.Permissions);

    private async Task<FactoryClock> ClockAsync(CancellationToken ct) => _clock ??= await FactoryClock.LoadAsync(_db, _session.FactoryId, ct);

    private async Task<SkillRuleset> RulesetAsync(CancellationToken ct) => _ruleset ??= await ExcelAiRulesets.ActiveAsync(_db, _session.FactoryId, ct);

    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    private static JsonObject InputJson(PlanInput i) => PlanInputJson.Write(i);

    private static PlanInput ReadInput(JsonObject o) => PlanInputJson.Read(o);

    private static bool Same(string nameOrId, ProductionLine l) =>
        string.Equals(nameOrId.Trim(), l.Id, StringComparison.OrdinalIgnoreCase) || string.Equals(nameOrId.Trim(), l.Name, StringComparison.OrdinalIgnoreCase);

    private static string Hash(JsonObject raw) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw.ToJsonString())))[..16].ToLowerInvariant();

    private static JsonArray Arr(IEnumerable<string> xs) => new(xs.Select(x => (JsonNode)JsonValue.Create(x)!).ToArray());

    /// <summary>A bad argument: the model is told what to fix.</summary>
    private sealed class ArgError(string message) : Exception(message);

    private static string? Str(JsonObject o, string k) => o[k] is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s) ? s.Trim() : null;

    private static decimal? Dec(JsonObject o, string k) => o[k] switch
    {
        null => null,
        JsonValue v when v.TryGetValue<decimal>(out var d) => d,
        JsonValue v when v.TryGetValue<string>(out var s) && decimal.TryParse(s.Trim().TrimEnd('%'), NumberStyles.Number, CultureInfo.InvariantCulture, out var p) => p,
        _ => throw new ArgError($"{k} must be a number."),
    };

    private static int? Int(JsonObject o, string k)
    {
        var d = Dec(o, k);
        if (d is null) return null;
        if (d != Math.Floor(d.Value) || d is > int.MaxValue or < int.MinValue) throw new ArgError($"{k} must be a whole number.");
        return (int)d.Value;
    }

    private static DateOnly? Date(JsonObject o, string k)
    {
        if (Str(o, k) is not { } s) return null;
        return DateOnly.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : throw new ArgError($"{k} must be a date yyyy-MM-dd.");
    }

    private static List<string>? StrList(JsonObject o, string k) => o[k] switch
    {
        null => null,
        JsonArray a => a.Select(x => x is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s) ? s.Trim() : throw new ArgError($"{k} must be a list of names."))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
        _ => throw new ArgError($"{k} must be a list."),
    };

    private static List<(string A, string B)> Pairs(JsonObject o, string k)
    {
        if (o[k] is not JsonArray a || a.Count == 0) throw new ArgError($"Give \"{k}\": [{{\"a\":\"<column>\",\"b\":\"<column>\"}}].");
        return a.Select(n => n switch
        {
            JsonValue v when v.TryGetValue<string>(out var s) => (s.Trim(), s.Trim()),
            JsonObject p when Str(p, "a") is { } x => (x, Str(p, "b") ?? x),
            _ => throw new ArgError($"Each {k} item is a column name or {{\"a\":\"<column>\",\"b\":\"<column>\"}}."),
        }).ToList();
    }
}
