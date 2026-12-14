using System.Text.Json;
using BunonBrain.Application.ExcelAi.Catalog;
using BunonBrain.Application.ExcelAi.Runtime;
using BunonBrain.Application.ExcelAi.Skills;
using BunonBrain.Application.Planning;

namespace BunonBrain.Api.Tests;

/// <summary>
/// Excel AI phase E5: the analysis skills with hand-computed expected values (arithmetic in the comments):
/// capacity and allocation (golden test GT-1), simulation (GT-2), reconciliation (GT-3), delay risk, DHU, pivot,
/// the ruleset, and that skill tables pass the answer's own checks.
/// </summary>
public sealed class ExcelAiSkillsUnitTests
{
    // 2027-01-03 is a Sunday; Friday 2027-01-08 is the weekly day off.
    private static readonly DateOnly Sun = new(2027, 1, 3);

    private static List<CapacityDay> Days(int count, double minutes, DateOnly? start = null) =>
        Enumerable.Range(0, count).Select(i => new CapacityDay((start ?? Sun).AddDays(i), minutes)).ToList();

    /// <summary>GT-1: 5 working days, SMV 12.0, 480 minutes a day, max planned utilisation 90 %.</summary>
    private static PlanInput Gt1(int quantity = 3000, OvertimeSpec? overtime = null) => new(
        12.0m, "given", Sun, Sun.AddDays(4),
        new[]
        {
            new PlanLine("A", "Line A", 40, 60m, Days(5, 480), 2000m),
            new PlanLine("B", "Line B", 36, 55m, Days(5, 480), 3960m),
        },
        new[] { new PlanRequest("New order", quantity, null) }, overtime);

    private static LinePlacement Line(AllocationResult r, string id) => r.Lines.Single(l => l.Capacity.Line.Id == id);

    // ── GT-1 ────────────────────────────────────────────────────────────────

    [Fact]
    public void GT1_allocation_fills_line_A_to_its_cap_and_leaves_680_unallocated()
    {
        var r = Allocator.Allocate(Gt1(), SkillRuleset.Default);
        var a = Line(r, "A");
        var b = Line(r, "B");
        // Line A: 40 × 480 × 0.60 ÷ 12 = 960/day → 4,800 in 5 days; cap 0.9 × 4,800 = 4,320; room 4,320 − 2,000 = 2,320.
        Assert.Equal(4800m, a.Capacity.Capacity);
        Assert.Equal(4320m, a.Capacity.CapLimit);
        Assert.Equal(2320m, a.Capacity.Room);
        Assert.Equal(2320, a.Added);
        Assert.Equal(4320m, a.NewTotal);
        Assert.Equal(90.0m, a.UtilizationPct);                       // 4,320 ÷ 4,800
        Assert.Equal("proposed", a.Action);
        Assert.Equal(Allocator.NearCap, a.Risk);                     // at the cap
        Assert.Equal(Sun.AddDays(4), a.ProjectedCompletion);         // 960 × 5 = 4,800 ≥ 4,320 on day 5 (960 × 4 = 3,840 < 4,320)
        // Line B: 36 × 480 × 0.55 ÷ 12 = 792/day → 3,960; cap 0.9 × 3,960 = 3,564 < committed 3,960 → room 0.
        Assert.Equal(3960m, b.Capacity.Capacity);
        Assert.Equal(3564m, b.Capacity.CapLimit);
        Assert.Equal(0m, b.Capacity.Room);
        Assert.Equal(0, b.Added);
        Assert.Equal(Allocator.OverCap, b.Risk);
        Assert.Contains("3564", b.Reason);
        // 3,000 − 2,320 = 680 unallocated, with a shortfall warning.
        Assert.Equal(3000, r.Requested);
        Assert.Equal(2320, r.Allocated);
        Assert.Equal(680, r.Unallocated);
        Assert.Contains(r.Warnings, w => w.Contains("680 of 3000"));
    }

    [Fact]
    public void GT1_table_has_the_required_columns_and_reconciles()
    {
        var input = Gt1();
        var r = Allocator.Allocate(input, SkillRuleset.Default);
        var t = Allocator.Table(r, input);
        Assert.Equal(new[] { "line", "committed", "added", "new_total", "window_capacity", "max_planned", "utilization_pct", "projected_completion", "risk", "action", "reason" },
            t.Columns.Select(c => c.Name));
        Assert.Equal(new object?[] { null, 5960m, 2320m, 8280m, 8760m, 7884m, 94.5m, null, null, null, null }, t.Totals);   // 8,280 ÷ 8,760 = 94.52 %
        Assert.Contains("680 of 3000 pieces could not be placed.", t.Notes);
        var stored = EvidenceCodec.Table(t, Array.Empty<string>(), null, null, Array.Empty<string>(), Allocator.Extra(r, input, SkillRuleset.Default));
        using var doc = JsonDocument.Parse(stored.ToJsonString());
        var ev = EvidenceCodec.Evidence("t1", AgentTools.ProposeAllocation, doc.RootElement);
        Assert.Empty(AnswerBuilder.Reconcile(new[] { ev }));
        // The figures the model may quote: 680 and 2320 are in the stored result.
        var ledger = new NumberLedger();
        ledger.AddJson(doc.RootElement);
        Assert.Empty(ledger.Unverified("Line A takes 2,320 pieces; 680 stay unallocated at the 90% cap."));
    }

    // ── GT-2 ────────────────────────────────────────────────────────────────

    [Fact]
    public void GT2_two_hours_overtime_on_line_A_places_everything_on_A()
    {
        var before = Gt1();
        var after = Allocator.Apply(before, new Scenario("OT on A", new OvertimeSpec(2m, 5, new[] { "Line A" })));
        var rb = Allocator.Allocate(before, SkillRuleset.Default);
        var ra = Allocator.Allocate(after, SkillRuleset.Default);
        var a = Line(ra, "A");
        // Extra minutes per operator 120 × 5 = 600; extra capacity 40 × 600 × 0.60 ÷ 12 = 1,200 → 6,000; cap 5,400; room 3,400 ≥ 3,000.
        Assert.Equal(1200m, a.Capacity.OvertimeCapacity);
        Assert.Equal(6000m, a.Capacity.Capacity);
        Assert.Equal(5400m, a.Capacity.CapLimit);
        Assert.Equal(3400m, a.Capacity.Room);
        Assert.Equal(3000, a.Added);
        Assert.Equal(0, Line(ra, "B").Added);
        Assert.Equal(0, ra.Unallocated);
        Assert.Equal(0m, Line(ra, "B").Capacity.OvertimeCapacity);   // overtime only on A

        var t = Allocator.CompareTable(rb, ra, after, "OT on A");
        var rowA = t.Rows.Single(x => (string)x[0]! == "Line A");
        Assert.Equal(new object?[] { "Line A", 2320m, 3000m, 680m, 4800m, 6000m, 90.0m, 83.3m, Allocator.NearCap, Allocator.Ok, "2027-01-07" }, rowA);   // 5,000 ÷ 6,000 = 83.3 %; 1,200 a day → 5,000 on day 5
        Assert.Contains("Unallocated: 680 before, 0 with the scenario (change -680).", t.Notes);
        Assert.Null(before.Overtime);                                 // the base input is left as it was
    }

    [Fact]
    public void Overtime_efficiency_comes_from_the_ruleset_when_set()
    {
        var r = SkillRuleset.Default with { OvertimeEfficiencyPct = 50m };
        var cap = Allocator.Capacity(Gt1().Lines[0], 12m, new OvertimeSpec(2m, 5, null), r);
        Assert.Equal(1000m, cap.OvertimeCapacity);                    // 40 × 600 × 0.50 ÷ 12
    }

    [Fact]
    public void Scenarios_change_operators_efficiency_lines_material_and_quantity()
    {
        var s = Allocator.Apply(Gt1(), new Scenario(EfficiencyChangePts: 5m, OperatorsChange: -4, UnavailableLines: new[] { "B" }, MaterialDelayDays: 1, Quantity: 1000));
        var a = s.Lines[0];
        Assert.Equal(36, a.Operators);
        Assert.Equal(65m, a.EfficiencyPct);
        Assert.Equal(0, a.Days[0].ProductiveMinutes);                 // material arrives a working day late
        Assert.NotNull(s.Lines[1].Unavailable);
        Assert.Equal(1000, s.Requests[0].Quantity);
        var r = Allocator.Allocate(s, SkillRuleset.Default);
        // A: 36 × 480 × 0.65 ÷ 12 = 936/day × 4 days = 3,744; cap 3,369.6; room ⌊3,369.6 − 2,000⌋ = 1,369 ≥ 1,000.
        Assert.Equal(3744m, Line(r, "A").Capacity.Capacity);
        Assert.Equal(1000, Line(r, "A").Added);
        Assert.Equal(Allocator.Unavailable, Line(r, "B").Risk);
    }

    // ── Allocation rules ────────────────────────────────────────────────────

    [Fact]
    public void Earlier_due_dates_are_placed_first_and_equal_room_goes_by_line_name()
    {
        var lines = new[]
        {
            new PlanLine("2", "Line Z", 10, 50m, Days(1, 600), 0m),     // 10 × 600 × 0.5 ÷ 10 = 300; cap 270
            new PlanLine("1", "Line Y", 10, 50m, Days(1, 600), 0m),
        };
        var input = new PlanInput(10m, "given", Sun, Sun, lines,
            new[] { new PlanRequest("Late", 300, Sun.AddDays(9)), new PlanRequest("Early", 300, Sun.AddDays(2)) }, null);
        var r = Allocator.Allocate(input, SkillRuleset.Default);
        // Early (300) first: Line Y (name before Z at equal room 270) takes 270, Line Z 30; Late gets Z's remaining 240, 60 left.
        Assert.Equal(270, Line(r, "1").Added);
        Assert.Equal(270, Line(r, "2").Added);
        Assert.Equal(60, r.Unallocated);
        Assert.Contains(r.Warnings, w => w.StartsWith("60 of 300 pieces of Late"));
    }

    [Fact]
    public void Holidays_and_days_off_have_no_capacity_and_incomplete_lines_are_left_out()
    {
        var days = Days(3, 480);
        days[1] = days[1] with { ProductiveMinutes = 0 };              // a holiday
        var l = new PlanLine("A", "A", 40, 60m, days, 0m);
        Assert.Equal(1920m, Allocator.Capacity(l, 12m, null, SkillRuleset.Default).Capacity);   // 2 days × 960
        var missing = Allocator.Capacity(l with { EfficiencyPct = null }, 12m, null, SkillRuleset.Default);
        Assert.False(missing.Complete);
        var r = Allocator.Allocate(new PlanInput(12m, "given", Sun, Sun.AddDays(2), new[] { l with { EfficiencyPct = null } }, new[] { new PlanRequest("X", 10, null) }, null), SkillRuleset.Default);
        Assert.Equal(Allocator.Incomplete, r.Lines[0].Risk);
        Assert.Equal(10, r.Unallocated);
    }

    [Fact]
    public void Minimum_batch_and_changeover_loss_follow_the_ruleset()
    {
        var r = SkillRuleset.Default with { MinBatch = 500, ChangeoverLossPct = 10m };
        var lines = new[]
        {
            new PlanLine("A", "A", 40, 60m, Days(5, 480), 4000m),                         // 4,800, cap 4,320, room 320
            new PlanLine("B", "B", 40, 60m, Days(5, 480), 0m, RunsOtherStyle: true),       // 4,800 − 10 % = 4,320; cap 3,888
        };
        var res = Allocator.Allocate(new PlanInput(12m, "given", Sun, Sun.AddDays(4), lines, new[] { new PlanRequest("X", 4500, null) }, null), r);
        // B (most room) takes 3,888, 612 left; A's 320 is under the batch of 500 and would not finish the request → skipped.
        Assert.Equal(0, Line(res, "A").Added);
        Assert.Contains("minimum batch", Line(res, "A").Reason);
        Assert.Equal(480m, Line(res, "B").Capacity.ChangeoverLoss);
        Assert.Equal(3888, Line(res, "B").Added);
        Assert.Equal(612, res.Unallocated);
    }

    [Fact]
    public void A_ruleset_version_overrides_the_defaults_within_limits()
    {
        var id = Guid.NewGuid();
        var (r, e) = SkillRuleset.FromJson("""{"maxUtilizationPct":85,"overtimeEfficiencyPct":55,"reconcileTolerancePct":1}""", id, 3);
        Assert.Null(e);
        Assert.Equal(85m, r!.MaxUtilizationPct);
        Assert.Equal(55m, r.OvertimeEfficiencyPct);
        Assert.Equal(1m, r.ReconcileTolerancePct);
        Assert.Equal(5m, r.DhuThresholdPct);
        Assert.Equal("ruleset v3", r.Label);
        Assert.NotNull(SkillRuleset.FromJson("""{"maxUtilizationPct":400}""", id, 1).Error);
        Assert.NotNull(SkillRuleset.FromJson("""{"surprise":1}""", id, 1).Error);
        Assert.NotNull(SkillRuleset.FromJson("""{"minBatch":2.5}""", id, 1).Error);
        Assert.NotNull(SkillRuleset.FromJson("not json", id, 1).Error);
        // With 85 %: line A of GT-1 caps at 4,080, room 2,080.
        Assert.Equal(2080m, Allocator.Capacity(Gt1().Lines[0], 12m, null, r).Room);
    }

    // ── GT-3 reconciliation ─────────────────────────────────────────────────

    private static SkillTable Supplier() => new("supplier.xlsx · Sheet1",
        new[] { new SkillColumn("po_number", "string"), new SkillColumn("quantity", "number"), new SkillColumn("colour", "string"), new SkillColumn("Contact", "string", Personal: true) },
        new List<object?[]>
        {
            new object?[] { "PO-1", 100m, "Red", "x" },
            new object?[] { "PO-2", 200m, "Blue", "x" },
            new object?[] { "PO-3", 300m, "Green", "x" },
            new object?[] { "PO-4", 400m, "Black", "x" },
            new object?[] { "PO-5", 50m, "White", "x" },
            new object?[] { "PO-5", 50m, "White", "x" },
            new object?[] { null, null, null, null },
        });

    private static SkillTable Grn() => new("grn.csv · CSV",
        new[] { new SkillColumn("po_number", "string"), new SkillColumn("received", "number"), new SkillColumn("colour", "string") },
        new List<object?[]>
        {
            new object?[] { "po-1 ", 100.4m, "Red" },     // 0.4 ≤ 0.5 % of 100 → within
            new object?[] { "PO-2", 202m, "Blue" },        // 2 > 0.5 % of 200 = 1 → difference
            new object?[] { "PO-3", 300m, "green" },       // colour equal ignoring case
            new object?[] { "PO-5", 100m, "White" },       // A's two PO-5 rows add up to 100
            new object?[] { "PO-6", 10m, "Grey" },         // not in A
        });

    [Fact]
    public void GT3_reconciliation_counts_matches_missing_rows_and_differences_exactly()
    {
        var res = Reconciler.Run(Supplier(), Grn(), new[] { new ReconcileKey("po_number", "po_number") },
            new[] { new ReconcileCompare("quantity", "received"), new ReconcileCompare("colour", "colour") }, SkillRuleset.Default);
        Assert.Null(res.Error);
        Assert.Equal(3, res.Extra["matched"]!.GetValue<int>());           // PO-1, PO-3, PO-5
        Assert.Equal(1, res.Extra["mismatched"]!.GetValue<int>());        // PO-2
        Assert.Equal(1, res.Extra["missingInB"]!.GetValue<int>());        // PO-4
        Assert.Equal(1, res.Extra["missingInA"]!.GetValue<int>());        // PO-6
        Assert.Equal(1, res.Extra["duplicateKeysA"]!.GetValue<int>());    // PO-5
        var t = res.Table!;
        Assert.Equal(new[] { "PO-2", "PO-4", "PO-6", "PO-1", "PO-3", "PO-5" }, t.Rows.Select(r => (string)r[0]!));
        Assert.Equal(new[] { Reconciler.Mismatch, Reconciler.MissingInB, Reconciler.MissingInA, Reconciler.Matched, Reconciler.Matched, Reconciler.Matched },
            t.Rows.Select(r => (string)r[1]!));
        // PO-2: A 200, B 202, B − A = 2, 2 ÷ 200 = 1.00 %.
        Assert.Equal(new object?[] { "PO-2", Reconciler.Mismatch, 200m, 202m, 2m, 1.00m, "Blue", "Blue" }, t.Rows[0]);
        Assert.Contains("3 matched, 1 with differences, 1 only in A (supplier.xlsx · Sheet1), 1 only in B (grn.csv · CSV).", t.Notes);

        // An absolute tolerance of 5 pieces lets PO-2 pass.
        var abs = Reconciler.Run(Supplier(), Grn(), new[] { new ReconcileKey("po_number", "po_number") }, new[] { new ReconcileCompare("quantity", "received", ToleranceAbs: 5m) }, SkillRuleset.Default);
        Assert.Equal(4, abs.Extra["matched"]!.GetValue<int>());
        Assert.Equal(0, abs.Extra["mismatched"]!.GetValue<int>());
    }

    [Fact]
    public void Reconciliation_refuses_person_columns_and_unknown_columns()
    {
        Assert.Contains("identifies people", Reconciler.Run(Supplier(), Grn(), new[] { new ReconcileKey("Contact", "po_number") }, Array.Empty<ReconcileCompare>(), SkillRuleset.Default).Error);
        Assert.Contains("no column 'nope'", Reconciler.Run(Supplier(), Grn(), new[] { new ReconcileKey("nope", "po_number") }, Array.Empty<ReconcileCompare>(), SkillRuleset.Default).Error);
        var blocked = Grn() with { Columns = Grn().Columns.Select(c => c.Name == "received" ? c with { Problem = "received failed the data-quality check" } : c).ToList() };
        Assert.Equal("received failed the data-quality check",
            Reconciler.Run(Supplier(), blocked, new[] { new ReconcileKey("po_number", "po_number") }, new[] { new ReconcileCompare("quantity", "received") }, SkillRuleset.Default).Error);
    }

    // ── Delay risk ──────────────────────────────────────────────────────────

    [Fact]
    public void Delay_risk_explains_each_order_from_pace_plan_and_allocation()
    {
        var today = new DateOnly(2027, 1, 4);                             // Monday; Fridays are off
        static bool Working(DateOnly d) => d.DayOfWeek != DayOfWeek.Friday;
        var dec30 = new DateOnly(2026, 12, 30); var dec31 = new DateOnly(2026, 12, 31);
        var orders = new[]
        {
            // 600 left at 200/day → 3 working days → Jan 7; due Jan 10 has 5 working days left (5,6,7,9,10) → needs 120/day; 200 ≥ 132 → on track.
            new DelayOrder("O1", "B", "S", 1000, 400, new DateOnly(2027, 1, 10), 1000, 200m, new[] { (dec30, 200), (dec31, 200) }, "VERIFIED"),
            // 800 left at 100/day → 8 working days → Jan 13 > Jan 10 → late by 3; needs 160/day, plan 150/day.
            new DelayOrder("O2", "B", "S", 1000, 200, new DateOnly(2027, 1, 10), 1000, 150m, new[] { (dec30, 100), (dec31, 100) }, "VERIFIED"),
            // No output and nothing planned ahead; 200 of 500 not allocated.
            new DelayOrder("O3", "B", "S", 500, null, new DateOnly(2027, 1, 20), 300, null, Array.Empty<(DateOnly, int)>(), "NONE"),
            // Plan pace 100/day → 6 working days (5,6,7,9,10,11) → Jan 11 ≤ Jan 14; 9 days left → 66.7/day needed.
            new DelayOrder("O4", "B", "S", 600, null, new DateOnly(2027, 1, 14), 600, 100m, Array.Empty<(DateOnly, int)>(), "NONE"),
            new DelayOrder("O5", "B", "S", 100, 100, new DateOnly(2027, 1, 14), 100, null, new[] { (dec30, 50), (dec31, 50) }, "VERIFIED"),
            // Due Jan 2 has passed with 50 left: 2 days late.
            new DelayOrder("O6", "B", "S", 100, 50, new DateOnly(2027, 1, 2), 100, null, new[] { (dec30, 25), (dec31, 25) }, "VERIFIED"),
            // 500 left at 125/day → 4 days → Jan 9 = due; needs 125/day; 125 < 125 × 1.1 → at risk.
            new DelayOrder("O7", "B", "S", 1000, 500, new DateOnly(2027, 1, 9), 1000, 125m, new[] { (dec30, 125), (dec31, 125) }, "VERIFIED"),
        };
        var res = DelayRisk.Assess(orders, today, Working, SkillRuleset.Default, "test");
        var t = res.Table!;
        Assert.Equal(new[] { "O6", "O2", "O7", "O3", "O1", "O4", "O5" }, t.Rows.Select(r => (string)r[0]!));
        object? Cell(string order, string col) => t.Rows.Single(r => (string)r[0]! == order)[t.Columns.ToList().FindIndex(c => c.Name == col)];
        Assert.Equal(DelayRisk.OnTrack, Cell("O1", "risk"));
        Assert.Equal("2027-01-07", Cell("O1", "projected_completion"));
        Assert.Equal(120m, Cell("O1", "needed_per_day"));
        Assert.Equal(5m, Cell("O1", "working_days_left"));
        Assert.Equal(DelayRisk.Late, Cell("O2", "risk"));
        Assert.Equal("2027-01-13", Cell("O2", "projected_completion"));
        Assert.Equal(3m, Cell("O2", "days_late"));
        Assert.Equal(160m, Cell("O2", "needed_per_day"));
        Assert.Contains("the plan makes 150 a day but 160 are needed", (string)Cell("O2", "driver")!);
        Assert.Contains("output (100 a day) is below the plan (150 a day)", (string)Cell("O2", "driver")!);
        Assert.Equal(DelayRisk.NoData, Cell("O3", "risk"));
        Assert.Contains("200 pieces are not allocated to any line", (string)Cell("O3", "driver")!);
        Assert.Equal(DelayRisk.OnTrack, Cell("O4", "risk"));
        Assert.Equal("PLAN", Cell("O4", "pace_basis"));
        Assert.Equal("2027-01-11", Cell("O4", "projected_completion"));
        Assert.Equal(66.7m, Cell("O4", "needed_per_day"));
        Assert.Equal(DelayRisk.Complete, Cell("O5", "risk"));
        Assert.Equal(DelayRisk.Late, Cell("O6", "risk"));
        Assert.Equal(2m, Cell("O6", "days_late"));
        Assert.Equal(DelayRisk.AtRisk, Cell("O7", "risk"));
        Assert.Equal(2, res.Extra["late"]!.GetValue<int>());
        Assert.Equal(1, res.Extra["atRisk"]!.GetValue<int>());
    }

    // ── DHU and pivot ───────────────────────────────────────────────────────

    private static SkillTable QcLog() => new("qc.xlsx · Log",
        new[] { new SkillColumn("line", "string"), new SkillColumn("colour", "string"), new SkillColumn("defects", "number"), new SkillColumn("checked", "number") },
        new List<object?[]>
        {
            new object?[] { "L1", "Red", 5m, 100m },
            new object?[] { "L1", "Blue", 3m, 100m },
            new object?[] { "L2", "Red", 12m, 150m },
            new object?[] { "L3", "Red", 0m, 50m },
        });

    [Fact]
    public void DHU_is_defects_per_hundred_inspected_and_flags_the_threshold()
    {
        var res = QualityDhu.Run(QcLog(), "defects", "checked", new[] { "line" }, SkillRuleset.Default);
        var t = res.Table!;
        // L2 12 ÷ 150 × 100 = 8.00 (above 5 %); L1 8 ÷ 200 × 100 = 4.00; L3 0.
        Assert.Equal(new object?[] { "L2", 12m, 150m, 8.00m, "ABOVE_THRESHOLD" }, t.Rows[0]);
        Assert.Equal(new object?[] { "L1", 8m, 200m, 4.00m, "OK" }, t.Rows[1]);
        Assert.Equal(new object?[] { "L3", 0m, 50m, 0.00m, "OK" }, t.Rows[2]);
        Assert.Equal(new object?[] { null, 20m, 400m, 5.00m, null }, t.Totals);   // 20 ÷ 400
        Assert.Contains("1 group(s) above the 5% DHU threshold.", t.Notes);
        // Without an inspected column, each row is one inspected piece: L1 8 defects ÷ 2 rows × 100 = 400.
        var rows = QualityDhu.Run(QcLog(), "defects", null, new[] { "line" }, SkillRuleset.Default).Table!;
        Assert.Equal(400.00m, rows.Rows.Single(r => (string)r[0]! == "L1")[3]);
    }

    [Fact]
    public void Pivot_spreads_column_values_with_row_and_column_totals()
    {
        var t = Pivot.Run(QcLog(), "line", "colour", "defects", "sum").Table!;
        Assert.Equal(new[] { "line", "Blue", "Red", "total" }, t.Columns.Select(c => c.Name));
        Assert.Equal(new object?[] { "L1", 3m, 5m, 8m }, t.Rows[0]);
        Assert.Equal(new object?[] { "L2", null, 12m, 12m }, t.Rows[1]);
        Assert.Equal(new object?[] { null, 3m, 17m, 20m }, t.Totals);
        Assert.Empty(AnswerBuilder.Reconcile(new[] { new ToolEvidence("t1", AgentTools.Pivot, t, null, null, Array.Empty<string>()) }));
        var count = Pivot.Run(QcLog(), "line", "colour", null, "count").Table!;
        Assert.Equal(new object?[] { "L1", 1m, 1m, 2m }, count.Rows[0]);
        Assert.NotNull(Pivot.Run(QcLog(), "line", "colour", "line", "sum").Error);           // not a number column
        Assert.NotNull(Pivot.Run(QcLog(), "line", "colour", "defects", "median").Error);
    }

    // ── Sources of a two-table result ───────────────────────────────────────

    [Fact]
    public void A_result_read_from_two_files_lists_both_as_sources()
    {
        var res = Reconciler.Run(Supplier(), Grn(), new[] { new ReconcileKey("po_number", "po_number") }, Array.Empty<ReconcileCompare>(), SkillRuleset.Default);
        var a = new ExternalSourceRef(Guid.NewGuid(), "supplier.xlsx", "Sheet1");
        var b = new ExternalSourceRef(Guid.NewGuid(), "grn.csv", "CSV");
        var stored = EvidenceCodec.Table(res.Table!, Array.Empty<string>(), null, a, Array.Empty<string>(), res.Extra, null, new[] { b });
        using var doc = JsonDocument.Parse(stored.ToJsonString());
        var ev = EvidenceCodec.Evidence("t3", AgentTools.Reconcile, doc.RootElement);
        Assert.Equal(new[] { "supplier.xlsx", "grn.csv" }, AnswerBuilder.Sources(new[] { ev }).External.Select(x => x.File));
    }

    [Fact]
    public void The_new_tools_are_in_the_protocol()
    {
        var text = AgentTools.Protocol(new[] { "PlanningOfficer" });
        foreach (var t in new[] { "compute_capacity", "propose_allocation", "simulate", "reconcile", "forecast_delay_risk", "quality_dhu", "pivot" })
        {
            Assert.True(AgentTools.Known(t));
            Assert.Contains($"- {t} ", text);
        }
        // Whole numbers in a result are stored as numbers, never as text.
        Assert.Equal("[30,7,2.5,null]", AgentProtocol.Row(new object?[] { 30, 7L, 2.5d, null }).ToJsonString());
    }
}
