using BunonBrain.Application.Access;
using BunonBrain.Application.ExcelAi;
using BunonBrain.Application.ExcelAi.Catalog;
using BunonBrain.Infrastructure.ExcelAi.Catalog;
using P = BunonBrain.Application.Access.Permissions;
using R = BunonBrain.Application.Access.SystemRoles;

namespace BunonBrain.Api.Tests;

/// <summary>
/// Excel AI phase E2 without a database: the catalog's own rules (allow-listed
/// columns only, every source readable, nothing personal or medical, who opens
/// what) and the query engine's arithmetic, checked by hand.
/// </summary>
public sealed class ExcelAiCatalogUnitTests
{
    private static IReadOnlySet<string> PermsOf(params string[] roles) => AccessCatalog.PermissionsFor(roles).ToHashSet(StringComparer.Ordinal);
    private static IReadOnlySet<string> ExcelAiOf(params string[] roles) => ExcelAiPolicy.Effective(roles, PermsOf(roles), Array.Empty<string>());
    private static IReadOnlyList<string> SourcesOf(params string[] roles) => DataCatalog.For(PermsOf(roles), ExcelAiOf(roles)).Select(s => s.Id).ToList();
    private static CatalogSource S(string id) => DataCatalog.Find(id)!;

    // ── The catalog ────────────────────────────────────────────────────────

    [Fact]
    public void Every_source_has_a_reader_unique_columns_and_consistent_rules()
    {
        Assert.Equal(13, DataCatalog.All.Count);
        Assert.Equal(DataCatalog.All.Count, DataCatalog.All.Select(s => s.Id).Distinct().Count());
        Assert.Equal(DataCatalog.All.Select(s => s.Id).OrderBy(x => x), SourceReaders.All.Keys.OrderBy(x => x));
        foreach (var s in DataCatalog.All)
        {
            Assert.Equal(s.Columns.Count, s.Columns.Select(c => c.Name).Distinct().Count());
            Assert.NotEmpty(s.RequiredAnyOf);
            Assert.All(s.RequiredAnyOf, g => Assert.NotEmpty(g));
            Assert.NotEmpty(s.Definitions);
            Assert.InRange(s.PastDays, 1, s.MaxPeriodDays);
            Assert.InRange(s.DefaultFutureDays, 0, Math.Max(0, s.FutureDays));
            Assert.InRange(s.DefaultLimit, 1, DataCatalog.HardMaxRows);
            if (s.DateColumn is { } dc) Assert.Equal(ColumnTypes.Date, s.Column(dc)!.Type);
            Assert.All(s.Columns.Where(c => c.Measure), c => Assert.Equal(ColumnTypes.Number, c.Type));
            foreach (var r in s.Ratios)
            {
                Assert.True(r.Numerator.Column is null || s.Column(r.Numerator.Column) is not null, $"{s.Id}.{r.Name} numerator");
                Assert.True(r.Denominator.Column is null || s.Column(r.Denominator.Column) is not null, $"{s.Id}.{r.Name} denominator");
                Assert.All(r.InvalidGroupBy ?? Array.Empty<string>(), g => Assert.NotNull(s.Column(g)));
            }
            if (s.MinGroup is { } m)
            {
                var col = s.Columns[s.IndexOf(m.Column)];
                Assert.True(m.Distinct ? col.Hidden : col.Measure, $"{s.Id} min-group column");
            }
            // Hidden columns are internal only: not callable by name and listed last so visible indexes are stable.
            foreach (var h in s.Columns.Where(c => c.Hidden)) Assert.Null(s.Column(h.Name));
            // Personal columns only in person-level sources, and person-level sources are personal.
            Assert.True(!s.Columns.Any(c => c.Personal) || s.PersonLevel, $"{s.Id} has a personal column but isn't person-level");
            if (s.PersonLevel) Assert.Equal(Sensitivity.Personal, s.Sensitivity);
        }
    }

    [Fact]
    public void No_source_exposes_names_contact_card_medical_or_credential_data()
    {
        var banned = new[] { "name_bn", "full_name", "worker_name", "phone", "email", "address", "card", "rfid", "medical", "diagnos", "prescription", "password",
            "secret", "token", "date_of_birth", "gender", "emergency", "grievance", "complaint", "salary", "wage" };
        foreach (var s in DataCatalog.All)
            foreach (var c in s.Columns)
                Assert.False(banned.Any(b => c.Name.Contains(b, StringComparison.OrdinalIgnoreCase)), $"{s.Id}.{c.Name} looks like excluded data");
    }

    [Fact]
    public void GT4_only_HR_and_administrators_open_person_level_attendance()
    {
        var people = S(DataCatalog.People);
        var allowed = AccessCatalog.AllRoles.Select(r => r.Id).Where(r => DataCatalog.For(PermsOf(r), ExcelAiOf(r)).Contains(people)).OrderBy(x => x).ToList();
        Assert.Equal(new[] { R.FactoryAdmin, R.HrOfficer, R.SuperAdmin }.OrderBy(x => x), allowed);
        Assert.DoesNotContain(DataCatalog.People, SourcesOf(R.StoreOfficer));
        Assert.DoesNotContain(DataCatalog.People, SourcesOf(R.ProductionSupervisor));
        Assert.DoesNotContain(DataCatalog.People, SourcesOf(R.ManagementViewer));
    }

    [Fact]
    public void Roles_without_Excel_AI_get_no_source_and_each_role_gets_what_its_module_permissions_open()
    {
        foreach (var role in new[] { R.Worker, R.Doctor, R.SecurityOfficer }.Where(r => AccessCatalog.AllRoles.Any(x => x.Id == r)))
            Assert.Empty(SourcesOf(role));
        // Excel AI permissions alone open nothing: the module permission is needed too.
        Assert.Empty(DataCatalog.For(new HashSet<string> { P.ExcelAiView, P.ExcelAiQueryInternal }, new HashSet<string> { P.ExcelAiView, P.ExcelAiQueryInternal }));
        // Module permissions without excel_ai.query_internal open nothing either.
        Assert.Empty(DataCatalog.For(PermsOf(R.PlanningOfficer), new HashSet<string> { P.ExcelAiView }));

        Assert.Contains(DataCatalog.ProductionTargets, SourcesOf(R.PlanningOfficer));
        Assert.Contains(DataCatalog.Store, SourcesOf(R.StoreOfficer));
        Assert.Contains(DataCatalog.Finance, SourcesOf(R.AccountsOfficer));
        Assert.DoesNotContain(DataCatalog.Finance, SourcesOf(R.StoreOfficer));
        Assert.Contains(DataCatalog.Quality, SourcesOf(R.QcOfficer));
        Assert.Contains(DataCatalog.Attendance, SourcesOf(R.HrOfficer));
        // Switching a role off in the factory settings removes its catalog.
        var switched = ExcelAiPolicy.Effective(new[] { R.PlanningOfficer }, PermsOf(R.PlanningOfficer), new[] { R.PlanningOfficer });
        Assert.Empty(DataCatalog.For(PermsOf(R.PlanningOfficer), switched));
    }

    // ── The query engine ───────────────────────────────────────────────────

    private static readonly DateOnly D1 = new(2026, 12, 1), D2 = new(2026, 12, 2);

    /// <summary>production.targets_and_counts rows: date, line_id, line_name, shift, order_number, buyer, target_pcs, actual_pcs, actual_basis, state.</summary>
    private static object?[] T(DateOnly d, string line, decimal target, decimal? actual) =>
        new object?[] { d, line, "Line " + line, "Day", "PO-1", "Buyer", target, actual, actual is null ? "NONE" : "COUNTER", "ON_TRACK" };

    private static readonly IReadOnlyList<object?[]> Targets = new[]
    {
        T(D1, "L1", 100, 80),
        T(D1, "L2", 200, 210),
        T(D2, "L1", 100, null), // no evidence: not zero output
        T(D2, "L2", 200, 190),
    };

    [Fact]
    public void Sums_group_and_achievement_skip_items_without_evidence()
    {
        var q = new InternalQuery(new[] { new QueryMetric(Aggs.Sum, "target_pcs"), new QueryMetric(Aggs.Sum, "actual_pcs"), new QueryMetric(Ratio: "achievement_pct") }, new[] { "line_id" });
        Assert.Empty(QueryEngine.Validate(S(DataCatalog.ProductionTargets), q));
        var t = QueryEngine.Run(S(DataCatalog.ProductionTargets), Targets, q);
        Assert.Equal(new[] { "line_id", "sum_target_pcs", "sum_actual_pcs", "achievement_pct" }, t.Columns.Select(c => c.Name));
        // L1: target 100 + 100 = 200; counted 80 (day 2 has no evidence); achievement 80 ÷ 100 × 100 = 80.00 (not 80 ÷ 200 = 40).
        Assert.Equal(new object?[] { "L1", 200m, 80m, 80.00m }, t.Rows[0]);
        // L2: 200 + 200 = 400; 210 + 190 = 400; 400 ÷ 400 × 100 = 100.00.
        Assert.Equal(new object?[] { "L2", 400m, 400m, 100.00m }, t.Rows[1]);
        // Totals over every matched row: 600 target, 480 counted, 480 ÷ 500 × 100 = 96.00.
        Assert.Equal(new object?[] { null, 600m, 480m, 96.00m }, t.Totals);
        Assert.Equal(4, t.InputRows);
        Assert.False(t.Truncated);
    }

    [Fact]
    public void Ratio_with_only_unknown_actuals_is_empty_not_zero()
    {
        var rows = new[] { T(D2, "L1", 100, null) };
        var t = QueryEngine.Run(S(DataCatalog.ProductionTargets), rows, new InternalQuery(new[] { new QueryMetric(Ratio: "achievement_pct"), new QueryMetric(Aggs.Sum, "actual_pcs") }));
        Assert.Equal(new object?[] { null, null }, t.Rows[0]);
    }

    [Fact]
    public void Count_distinct_average_min_max_and_rounding()
    {
        var q = new InternalQuery(new[]
        {
            new QueryMetric(Aggs.Count), new QueryMetric(Aggs.CountDistinct, "line_id"), new QueryMetric(Aggs.Avg, "actual_pcs"),
            new QueryMetric(Aggs.Min, "date"), new QueryMetric(Aggs.Max, "target_pcs"), new QueryMetric(Aggs.Count, "actual_pcs", As: "with_data"),
        });
        Assert.Empty(QueryEngine.Validate(S(DataCatalog.ProductionTargets), q));
        var t = QueryEngine.Run(S(DataCatalog.ProductionTargets), Targets, q);
        // 4 rows; 2 lines; average actual (80 + 210 + 190) ÷ 3 = 160; earliest 2026-12-01; largest target 200; 3 rows with an actual.
        Assert.Equal(new object?[] { 4m, 2m, 160m, D1, 200m, 3m }, t.Rows[0]);
        Assert.Null(t.Totals); // no grouping: the row is the total
        // 1 ÷ 3 rounds to 4 decimals, away from zero.
        var avg = QueryEngine.Run(S(DataCatalog.ProductionTargets), new[] { T(D1, "L1", 1, 1), T(D1, "L2", 1, 0), T(D2, "L1", 1, 0) },
            new InternalQuery(new[] { new QueryMetric(Aggs.Avg, "actual_pcs") }));
        Assert.Equal(0.3333m, avg.Rows[0][0]);
    }

    [Fact]
    public void Filters_read_values_as_the_column_type()
    {
        var s = S(DataCatalog.ProductionTargets);
        int Matched(params QueryFilter[] f)
        {
            var q = new InternalQuery(new[] { new QueryMetric(Aggs.Count) }, Filters: f);
            Assert.Empty(QueryEngine.Validate(s, q));
            return QueryEngine.Run(s, Targets, q).MatchedRows;
        }
        Assert.Equal(2, Matched(new QueryFilter("line_id", FilterOps.Eq, "l1"))); // text: case ignored
        Assert.Equal(2, Matched(new QueryFilter("line_id", FilterOps.Neq, "L1")));
        Assert.Equal(4, Matched(new QueryFilter("line_id", FilterOps.In, Values: new[] { "L1", "L2" })));
        Assert.Equal(2, Matched(new QueryFilter("target_pcs", FilterOps.Gt, "150")));
        Assert.Equal(2, Matched(new QueryFilter("target_pcs", FilterOps.Lte, "100.0")));
        Assert.Equal(2, Matched(new QueryFilter("date", FilterOps.Gte, "2026-12-02")));
        Assert.Equal(1, Matched(new QueryFilter("actual_pcs", FilterOps.IsNull)));
        Assert.Equal(3, Matched(new QueryFilter("actual_pcs", FilterOps.NotNull)));
        Assert.Equal(4, Matched(new QueryFilter("line_name", FilterOps.Contains, "line")));
        Assert.Equal(1, Matched(new QueryFilter("line_id", FilterOps.Eq, "L2"), new QueryFilter("actual_pcs", FilterOps.Lt, "200")));
        Assert.Equal(0, Matched(new QueryFilter("actual_pcs", FilterOps.Gt, "1000")));
    }

    [Fact]
    public void Sorting_puts_empty_values_last_and_the_limit_says_the_result_is_cut()
    {
        var s = S(DataCatalog.ProductionTargets);
        var q = new InternalQuery(new[] { new QueryMetric(Aggs.Sum, "actual_pcs", As: "counted") }, new[] { "date", "line_id" },
            Sort: new[] { new QuerySort("counted", Desc: true) }, Limit: 3);
        var t = QueryEngine.Run(s, Targets, q);
        // 210, 190, 80 — the empty one (day 2, L1) is last and cut by the limit of 3.
        Assert.Equal(new object?[] { 210m, 190m, 80m }, t.Rows.Select(r => r[2]));
        Assert.True(t.Truncated);
        Assert.Equal(4, t.GroupCount);
        // Ascending keeps empty values last too.
        var asc = QueryEngine.Run(s, Targets, q with { Sort = new[] { new QuerySort("counted") }, Limit = null });
        Assert.Equal(new object?[] { 80m, 190m, 210m, null }, asc.Rows.Select(r => r[2]));
    }

    [Fact]
    public void Raw_rows_come_back_in_catalog_order_and_the_same_query_gives_the_same_table()
    {
        var s = S(DataCatalog.ProductionTargets);
        var q = new InternalQuery(Sort: new[] { new QuerySort("target_pcs", Desc: true) }, Limit: 2);
        var a = QueryEngine.Run(s, Targets, q);
        var b = QueryEngine.Run(s, Targets, q);
        Assert.Equal(s.Columns.Select(c => c.Name), a.Columns.Select(c => c.Name));
        Assert.Equal(2, a.Rows.Count);
        Assert.True(a.Truncated);
        Assert.Equal(a.Rows.Select(r => string.Join("|", r)), b.Rows.Select(r => string.Join("|", r)));
    }

    [Fact]
    public void Number_keys_group_regardless_of_trailing_zeros()
    {
        var s = S(DataCatalog.ProductionPlans);
        object?[] A(decimal? eff, decimal qty) => new object?[] { "PO", "B", "ST", 12m, "APPROVED", "L1", "Line", qty, D1, D2, "PLANNED", "NORMAL", false, 40m, eff, 1000m, D2 };
        // 60, 60.0 and 60.00 are one value: one distinct efficiency, and an "eq 60" filter matches all three.
        var t = QueryEngine.Run(s, new[] { A(60m, 10), A(60.0m, 20), A(60.00m, 30) },
            new InternalQuery(new[] { new QueryMetric(Aggs.CountDistinct, "line_efficiency_pct"), new QueryMetric(Aggs.Sum, "quantity") },
                Filters: new[] { new QueryFilter("line_efficiency_pct", FilterOps.Eq, "60") }));
        Assert.Equal(new object?[] { 1m, 60m }, t.Rows[0]);
    }

    [Fact]
    public void DHU_counts_inspected_pieces_once_and_cant_be_split_by_defect_category()
    {
        var s = S(DataCatalog.Quality);
        // date, inspection_ref, line_id, stage, product_type, production_order, outcome, defect_category, defect_category_name, defects, critical, major, minor
        object?[] I(string insp, string line, string? cat, decimal defects) => new object?[] { D1, insp, line, "END_OF_LINE", "Tee", null, null, cat, cat, defects, 0m, defects, 0m };
        var rows = new[]
        {
            I("QC-1", "L1", "STAIN", 2), I("QC-1", "L1", "OPEN_SEAM", 1), // one piece, 3 defects in two categories
            I("QC-2", "L1", null, 0),                                       // one piece, no defect
            I("QC-3", "L2", "STAIN", 1),
        };
        var q = new InternalQuery(new[] { new QueryMetric(Aggs.Sum, "defects"), new QueryMetric(Aggs.CountDistinct, "inspection_ref", As: "inspected"), new QueryMetric(Ratio: "dhu_pct") }, new[] { "line_id" });
        Assert.Empty(QueryEngine.Validate(s, q));
        var t = QueryEngine.Run(s, rows, q);
        // L1: 3 defects ÷ 2 pieces × 100 = 150.00; L2: 1 ÷ 1 × 100 = 100.00; total 4 ÷ 3 × 100 = 133.33.
        Assert.Equal(new object?[] { "L1", 3m, 2m, 150.00m }, t.Rows[0]);
        Assert.Equal(new object?[] { "L2", 1m, 1m, 100.00m }, t.Rows[1]);
        Assert.Equal(133.33m, t.Totals![3]);
        var bad = QueryEngine.Validate(s, q with { GroupBy = new[] { "defect_category" } });
        Assert.Contains(bad, e => e.Code == "ratio_not_valid_for_group");
    }

    [Fact]
    public void Small_attendance_groups_are_hidden_by_different_workers_not_worker_days()
    {
        var s = S(DataCatalog.Attendance);
        // One row per worker-day: date, line_id, department, shift, worker_days, scheduled, scheduled_started, present, absent,
        // late, early, missing, net_hours, ot_hours, worker_key (hidden).
        object?[] A(string line, int day, string worker, bool absent) =>
            new object?[] { D1.AddDays(day), line, "Sewing", "Day", 1m, 1m, 1m, absent ? 0m : 1m, absent ? 1m : 0m, 0m, 0m, 0m, absent ? 0m : 8m, 0m, worker };
        var rows = new List<object?[]>
        {
            A("L1", 0, "w1", false), A("L1", 0, "w2", false), A("L1", 0, "w3", true), A("L1", 0, "w4", false),
        };
        // L2: one worker over 5 days. 5 worker-days, but still only one person: must be hidden.
        for (var d = 0; d < 5; d++) rows.Add(A("L2", d, "w9", d < 2));
        var q = new InternalQuery(new[] { new QueryMetric(Aggs.Sum, "absent"), new QueryMetric(Ratio: "absence_pct") }, new[] { "line_id" });
        var t = QueryEngine.Run(s, rows, q);
        // L1: 1 ÷ 4 × 100 = 25.00. Totals: 3 absent of 9 scheduled-started = 33.33.
        Assert.Single(t.Rows);
        Assert.Equal(new object?[] { "L1", 1m, 25.00m }, t.Rows[0]);
        Assert.Equal(1, t.HiddenGroups);
        Assert.Equal(new object?[] { null, 3m, 33.33m }, t.Totals);
        Assert.Contains(t.Notes, n => n.Contains("fewer than 3 different workers"));
        // A whole result about fewer than 3 different workers hides even the totals.
        var tiny = QueryEngine.Run(s, rows.Where(r => (string)r[1]! == "L2").ToList(), q);
        Assert.Empty(tiny.Rows);
        Assert.Null(tiny.Totals);
        // The hidden worker key is never callable or returned.
        Assert.Contains(QueryEngine.Validate(s, q with { GroupBy = new[] { "worker_key" } }), e => e.Code == "unknown_column");
        Assert.Contains(QueryEngine.Validate(s, q with { Metrics = new[] { new QueryMetric(Aggs.CountDistinct, "worker_key") } }), e => e.Code == "unknown_column");
        Assert.Contains(QueryEngine.Validate(s, q with { Filters = new[] { new QueryFilter("worker_key", FilterOps.Eq, "w9") } }), e => e.Code == "unknown_column");
        Assert.DoesNotContain(t.Columns, c => c.Name == "worker_key");
        // Raw rows are never returned from an aggregate-only source.
        Assert.Contains(QueryEngine.Validate(s, new InternalQuery()), e => e.Code == "aggregate_required");
    }

    [Fact]
    public void People_are_never_ranked_but_may_be_grouped_and_counted()
    {
        var s = S(DataCatalog.People);
        var byWorker = new InternalQuery(new[] { new QueryMetric(Aggs.Sum, "late_minutes", As: "late") }, new[] { "worker_code" });
        Assert.Empty(QueryEngine.Validate(s, byWorker));
        Assert.Empty(QueryEngine.Validate(s, byWorker with { Sort = new[] { new QuerySort("worker_code") } }));
        Assert.Contains(QueryEngine.Validate(s, byWorker with { Sort = new[] { new QuerySort("late", Desc: true) } }), e => e.Code == "ranking_not_allowed");
        Assert.Contains(QueryEngine.Validate(s, new InternalQuery()), e => e.Code == "aggregate_required");
        // Counting workers per department is fine, and so is sorting departments.
        var byDept = new InternalQuery(new[] { new QueryMetric(Aggs.CountDistinct, "worker_code", As: "workers") }, new[] { "department" }, Sort: new[] { new QuerySort("workers", true) });
        Assert.Empty(QueryEngine.Validate(s, byDept));
    }

    [Theory]
    [InlineData("unknown_column", "{\"groupBy\":[\"full_name\"]}")]
    [InlineData("group_by_measure", "{\"groupBy\":[\"target_pcs\"]}")]
    [InlineData("duplicate_group_by", "{\"groupBy\":[\"line_id\",\"line_id\"]}")]
    [InlineData("not_a_measure", "{\"metrics\":[{\"agg\":\"sum\",\"column\":\"line_id\"}]}")]
    [InlineData("unknown_agg", "{\"metrics\":[{\"agg\":\"median\",\"column\":\"target_pcs\"}]}")]
    [InlineData("column_required", "{\"metrics\":[{\"agg\":\"sum\"}]}")]
    [InlineData("unknown_ratio", "{\"metrics\":[{\"ratio\":\"dhu_pct\"}]}")]
    [InlineData("invalid_metric", "{\"metrics\":[{\"ratio\":\"achievement_pct\",\"agg\":\"sum\"}]}")]
    [InlineData("invalid_alias", "{\"metrics\":[{\"agg\":\"count\",\"as\":\"Robert'); DROP TABLE x;--\"}]}")]
    [InlineData("duplicate_name", "{\"groupBy\":[\"line_id\"],\"metrics\":[{\"agg\":\"count\",\"as\":\"line_id\"}]}")]
    [InlineData("unknown_operator", "{\"filters\":[{\"column\":\"line_id\",\"op\":\"like\",\"value\":\"x\"}]}")]
    [InlineData("filter_value_invalid", "{\"filters\":[{\"column\":\"target_pcs\",\"op\":\"gt\",\"value\":\"lots\"}]}")]
    [InlineData("filter_value_invalid", "{\"filters\":[{\"column\":\"date\",\"op\":\"eq\",\"value\":\"14/12/2026\"}]}")]
    [InlineData("filter_value_required", "{\"filters\":[{\"column\":\"line_id\",\"op\":\"in\"}]}")]
    [InlineData("invalid_filter", "{\"filters\":[{\"column\":\"target_pcs\",\"op\":\"contains\",\"value\":\"1\"}]}")]
    [InlineData("invalid_filter", "{\"filters\":[{\"column\":\"line_id\",\"op\":\"gt\",\"value\":\"a\"}]}")]
    [InlineData("invalid_sort", "{\"groupBy\":[\"line_id\"],\"sort\":[{\"by\":\"target_pcs\"}]}")]
    [InlineData("invalid_limit", "{\"limit\":0}")]
    [InlineData("invalid_limit", "{\"limit\":5001}")]
    public void Bad_queries_are_refused_with_a_stable_code(string code, string json)
    {
        var q = System.Text.Json.JsonSerializer.Deserialize<InternalQuery>(json, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))!;
        var errors = QueryEngine.Validate(S(DataCatalog.ProductionTargets), q);
        Assert.Contains(errors, e => e.Code == code);
    }
}
