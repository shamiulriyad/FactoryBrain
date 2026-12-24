using BunonBrain.Application.Iot;
using BunonBrain.Application.Access;
using BunonBrain.Application.Analytics;
using BunonBrain.Application.Attendance;
using BunonBrain.Application.Documents;
using BunonBrain.Application.Dtos.Access;
using BunonBrain.Application.Dtos.Analytics;
using BunonBrain.Domain.Entities;
using BunonBrain.Infrastructure.Documents;
using BunonBrain.Infrastructure.Persistence;
using BunonBrain.Infrastructure.Production;
using Microsoft.EntityFrameworkCore;

namespace BunonBrain.Infrastructure.Analytics;

/// <summary>
/// One module request, resolved: the caller's reach and validated filters (from
/// <see cref="AnalyticsContext"/>), the comparison days, the grouping and the
/// read lanes. Modules start every query from the scope helper of the module the
/// data belongs to, so analytics never shows a record its own page would hide.
/// </summary>
internal sealed class ModuleContext
{
    /// <summary>About five years: module queries read grouped or small rows, so long histories are fine.</summary>
    public const int MaxDays = 1830;
    public const int DefaultDays = 30;
    /// <summary>The most rows a module reads to work out medians and matches; reaching it is reported.</summary>
    public const int RowCap = 50_000;

    private readonly BunonBrainDbContext _db;
    /// <summary>The request's own context, for reads made one after another.</summary>
    public BunonBrainDbContext Db => _db;
    private readonly ReadLanes? _lanes;
    public AnalyticsContext Base { get; }
    public ModuleFilter Filter { get; }
    public ModuleDefinition Module { get; }
    public string Compare { get; }
    public DateOnly From => Base.Period.From;
    public DateOnly To => Base.Period.To;
    public (DateOnly From, DateOnly To)? Prev { get; }
    public string Grain { get; }
    public CancellationToken Ct { get; }
    /// <summary>Only the headline figures and trend are wanted (the system overview): a module may skip its other reads.</summary>
    public bool Headline { get; init; }
    public AccessContext Caller => Base.Caller;
    public Guid? FactoryId => Filter.FactoryId;
    public string? LineId => string.IsNullOrWhiteSpace(Filter.LineId) ? null : Filter.LineId.Trim();
    public string? Buyer => string.IsNullOrWhiteSpace(Filter.Buyer) ? null : Filter.Buyer.Trim();
    public DateOnly Today { get; }
    public DateTimeOffset Now => Base.Now;
    public List<string> Warnings { get; } = new();
    public IReadOnlyList<ReportFilter> Filters { get; }

    private ModuleContext(BunonBrainDbContext db, ReadLanes? lanes, AnalyticsContext b, ModuleFilter f, ModuleDefinition m, string compare,
        (DateOnly, DateOnly)? prev, string grain, IReadOnlyList<ReportFilter> filters, CancellationToken ct)
    {
        _db = db; _lanes = lanes; Base = b; Filter = f; Module = m; Compare = compare; Prev = prev; Grain = grain; Filters = filters; Ct = ct;
        Today = AttendanceCalculator.LocalDate(b.Now, b.Zone);
    }

    public static async Task<AccessResult<ModuleContext>> CreateAsync(BunonBrainDbContext db, ReadLanes? lanes, AccessContext caller, ModuleDefinition module,
        ModuleFilter f, bool headline, CancellationToken ct)
    {
        static AccessResult<ModuleContext> Bad(string code, string message) => AccessResult<ModuleContext>.Invalid(code, message);
        if (!module.Permissions.Any(caller.Has))
            return AccessResult<ModuleContext>.Forbidden("module_access_required", $"{module.Title} needs one of: {string.Join(", ", module.Permissions)}.");
        var warnings = new List<string>();
        void Unused(string name, bool given) { if (given && !module.Filters.Contains(name)) warnings.Add($"The {name} filter doesn't apply to {module.Title} and was not used."); }
        Unused(ModuleFilters.Department, f.DepartmentId is not null);
        Unused(ModuleFilters.Line, !string.IsNullOrWhiteSpace(f.LineId));
        Unused(ModuleFilters.Style, f.StyleId is not null);
        Unused(ModuleFilters.Buyer, !string.IsNullOrWhiteSpace(f.Buyer));
        if (f.Source is not null && IotSourceTypes.Parse(f.Source) is null) return Bad("source_invalid", "Source: REAL or SIMULATED.");
        Unused(ModuleFilters.Source, f.Source is not null && IotSourceTypes.Parse(f.Source) != IotSourceTypes.Real);
        f = f with
        {
            DepartmentId = module.Filters.Contains(ModuleFilters.Department) ? f.DepartmentId : null,
            LineId = module.Filters.Contains(ModuleFilters.Line) ? f.LineId : null,
            StyleId = module.Filters.Contains(ModuleFilters.Style) ? f.StyleId : null,
            Buyer = module.Filters.Contains(ModuleFilters.Buyer) ? f.Buyer : null,
            Source = module.Filters.Contains(ModuleFilters.Source) ? f.Source : null,
        };
        if (f.Buyer is { Length: > 120 }) return Bad("buyer_invalid", "The buyer name is too long.");
        if (Comparisons.Parse(f.Compare) is not { } compare) return Bad("compare_invalid", "Compare: NONE, PREVIOUS, YEAR or CUSTOM.");
        if (compare == Comparisons.Custom)
        {
            if (f.CompareFrom is null || f.CompareTo is null) return Bad("compare_dates_required", "A custom comparison needs compareFrom and compareTo.");
            if (f.CompareTo < f.CompareFrom) return Bad("invalid_period", "The comparison's end date can't be before its start date.");
            if (f.CompareTo.Value.DayNumber - f.CompareFrom.Value.DayNumber >= MaxDays) return Bad("invalid_period", $"The comparison can't be longer than {MaxDays} days.");
        }
        var from = f.From ?? f.To?.AddDays(-(DefaultDays - 1))
            ?? AttendanceCalculator.LocalDate(DateTimeOffset.UtcNow, AttendanceRules.ResolveTimeZone(AttendanceRules.DefaultTimeZone)!).AddDays(-(DefaultDays - 1));
        var b = await AnalyticsContext.CreateAsync(db, caller, new AnalyticsFilter(f.FactoryId, f.DepartmentId, null, f.LineId, From: from, To: f.To, Source: f.Source), ct, modules: true);
        if (b.Outcome != AccessOutcome.Ok) return new AccessResult<ModuleContext>(b.Outcome, null, b.Code, b.Message);
        var ctx = b.Value!;
        if (Grains.Parse(f.Grain, ctx.Period.Days) is not { } grain) return Bad("grain_invalid", "Group by: DAY, WEEK, MONTH, QUARTER or YEAR.");
        if (grain == Grains.Day && ctx.Period.Days > 366) { grain = Grains.Week; warnings.Add("More than a year is grouped by week, not by day."); }
        var filters = ctx.Filters.ToList();
        if (f.StyleId is { } style)
        {
            var s = await ProductionScope.Styles(db, caller, f.FactoryId).Where(x => x.Id == style).Select(x => new { x.Code, x.Name }).FirstOrDefaultAsync(ct);
            if (s is null) return Bad("style_not_in_scope", "The style is not in the selected factory.");
            filters.Add(new ReportFilter("Style", $"{s.Code} · {s.Name}"));
        }
        if (!string.IsNullOrWhiteSpace(f.Buyer)) filters.Add(new ReportFilter("Buyer", f.Buyer.Trim()));
        var r = new ModuleContext(db, lanes, ctx, f, module, compare, Comparisons.Range(compare, ctx.Period.From, ctx.Period.To, f.CompareFrom, f.CompareTo), grain, filters, ct) { Headline = headline };
        if (ctx.Period.Truncated) r.Warnings.Add($"The range was shortened to the last {MaxDays} days.");
        if (ctx.Simulated) r.Warnings.Add("SIMULATED data: not real events.");
        r.Warnings.AddRange(warnings);
        return AccessResult<ModuleContext>.Ok(r);
    }

    // ─── Reads ─────────────────────────────────────────────────────────────

    /// <summary>A round of independent reads, side by side in lanes when there are any (see <see cref="ReadLanes.Start"/>).</summary>
    public ReadLanes.Parts Round() => ReadLanes.Start(_lanes, _db, Ct);

    /// <summary>A context on another connection's DbContext, for the older analytics services.</summary>
    public AnalyticsContext On(BunonBrainDbContext db) => Base.On(db);

    /// <summary>The comparison days, or a range no record can be in.</summary>
    public (DateOnly From, DateOnly To) PrevOrNever => Prev ?? (new DateOnly(1900, 1, 2), new DateOnly(1900, 1, 1));

    /// <summary>The instants of factory-local days (end exclusive).</summary>
    public (DateTimeOffset From, DateTimeOffset Before) Instants(DateOnly from, DateOnly to) =>
        (AttendanceCalculator.ToUtc(from, TimeOnly.MinValue, Base.Zone), AttendanceCalculator.ToUtc(to.AddDays(1), TimeOnly.MinValue, Base.Zone));

    /// <summary>Bounds of the period (A–B) and the comparison (C–D) as instants, end exclusive.</summary>
    public (DateTimeOffset A, DateTimeOffset B, DateTimeOffset C, DateTimeOffset D) Bounds()
    {
        var (a, b) = Instants(From, To);
        if (Prev is not { } p) { var never = new DateTimeOffset(1900, 1, 1, 0, 0, 0, TimeSpan.Zero); return (a, b, never, never); }
        var (c, d) = Instants(p.From, p.To);
        return (a, b, c, d);
    }

    public (DateTime A, DateTime B, DateTime C, DateTime D) BoundsUtc()
    {
        var (a, b, c, d) = Bounds();
        return (a.UtcDateTime, b.UtcDateTime, c.UtcDateTime, d.UtcDateTime);
    }

    public DateOnly Local(DateTimeOffset t) => AttendanceCalculator.LocalDate(t, Base.Zone);
    public DateOnly Local(DateTime utc) => Local(new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)));
    public int LocalHour(DateTimeOffset t) => TimeZoneInfo.ConvertTime(t, Base.Zone).Hour;
    public int LocalHour(DateTime utc) => LocalHour(new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)));

    public bool InPeriod(DateOnly d) => d >= From && d <= To;
    public bool InPeriod(DateOnly? d) => d is { } x && InPeriod(x);
    public bool InPrev(DateOnly d) => Prev is { } p && d >= p.From && d <= p.To;
    public bool InPrev(DateOnly? d) => d is { } x && InPrev(x);

    /// <summary>The comparison value, or null when nothing is compared or the comparison days have no records at all.</summary>
    public double? Before(double value, bool hasRecords) => Prev is null || !hasRecords ? null : value;

    /// <summary>Says so when the records stop before the period does: a low figure may only mean nobody entered anything.</summary>
    public void Stopped(IEnumerable<DateOnly> recorded, string what, string? effect = null)
    {
        var until = To < Today ? To : Today.AddDays(-1);
        var last = recorded.Where(d => d >= From && d <= To).DefaultIfEmpty(DateOnly.MaxValue).Max();
        if (last == DateOnly.MaxValue || until.DayNumber - last.DayNumber < 3) return;
        lock (Warnings) Warnings.Add($"The last {what} in this period is from {last.ToString("d MMM yyyy", System.Globalization.CultureInfo.InvariantCulture)}; nothing was entered in the {until.DayNumber - last.DayNumber} days after it.{(effect is null ? "" : " " + effect)}");
    }

    /// <summary>Says so when one period has records on far fewer days than the other: its total is then not comparable.</summary>
    public void Uneven(int days, int before, string what)
    {
        if (Prev is null || days == 0 || before == 0 || Math.Min(days, before) * 4 > Math.Max(days, before) * 3) return;
        lock (Warnings) Warnings.Add($"This period has {what} on {days} days, the comparison period on {before}. Compare the averages and rates, not the totals.");
    }

    public List<T> Capped<T>(List<T> rows, string what)
    {
        if (rows.Count >= RowCap) lock (Warnings) Warnings.Add($"Only the latest {RowCap:N0} {what} were read: shorten the period for exact figures.");
        return rows;
    }

    /// <summary>Whether a document was approved (also when it was archived afterwards).</summary>
    public static bool IsApproved(string status, DateTimeOffset? decidedAt) =>
        status == DocumentStatuses.Approved || (status == DocumentStatuses.Archived && decidedAt is not null);

    public sealed record Doc(Guid Id, Guid FactoryId, string TypeCode, string Reference, string Status, DateTimeOffset? DecidedAt, DateTimeOffset CreatedAt,
        System.Text.Json.Nodes.JsonObject Data)
    {
        public bool Approved => IsApproved(Status, DecidedAt);
        /// <summary>Not refused and not withdrawn: a draft or waiting document still says something, a rejected one doesn't.</summary>
        public bool Live => Status != DocumentStatuses.Rejected && !(Status == DocumentStatuses.Archived && DecidedAt is null);
    }

    /// <summary>The current content of the visible documents of some types (the caller's document categories and factories only).</summary>
    public async Task<List<Doc>> DocsAsync(BunonBrainDbContext db, params string[] types)
    {
        if (!Caller.Has(Permissions.DocumentsView)) return new();
        var q = DocScope.Visible(db, Caller).Where(d => types.Contains(d.TypeCode));
        if (FactoryId is { } f) q = q.Where(d => d.FactoryId == f);
        var rows = await (from d in q
                          join v in db.FactoryDocumentVersions.AsNoTracking() on new { Id = d.Id, N = d.CurrentVersion } equals new { Id = v.DocumentId, N = v.Number }
                          orderby d.CreatedAt descending
                          select new { d.Id, d.FactoryId, d.TypeCode, d.Reference, d.Status, d.DecidedAt, d.CreatedAt, v.DataJson }).Take(RowCap).ToListAsync(Ct);
        return Capped(rows, "documents").Select(r => new Doc(r.Id, r.FactoryId, r.TypeCode, r.Reference, r.Status, r.DecidedAt, r.CreatedAt, DocJson.Parse(r.DataJson))).ToList();
    }

    /// <summary>The factories the request covers (for registers that are kept per factory).</summary>
    public Task<List<Guid>> FactoriesAsync(BunonBrainDbContext db)
    {
        if (FactoryId is { } f) return Task.FromResult(new List<Guid> { f });
        if (!Caller.IsPlatform) return Task.FromResult(Caller.FactoryIds.ToList());
        return db.Factories.AsNoTracking().Where(x => x.IsActive).Select(x => x.Id).ToListAsync(Ct);
    }

    public bool HasDocs(string permission) => Caller.Has(Permissions.DocumentsView) && Caller.HasAny(permission, Permissions.DocumentsControl);

    // ─── Charts ────────────────────────────────────────────────────────────

    public IReadOnlyList<DateOnly> Buckets => Grains.Buckets(From, To, Grain);

    /// <summary>Sums daily values into the page's grouping. Buckets without any record are null (or 0 when <paramref name="zero"/>).</summary>
    public IReadOnlyList<double?> Bucket(IReadOnlyDictionary<DateOnly, double> days, bool zero)
    {
        var sums = new Dictionary<DateOnly, double>();
        foreach (var (d, v) in days) if (InPeriod(d)) { var b = Grains.Start(d, Grain); sums[b] = sums.GetValueOrDefault(b) + v; }
        return Buckets.Select(b => sums.TryGetValue(b, out var v) ? Math.Round(v, 2) : zero ? 0 : (double?)null).ToList();
    }

    /// <summary>The comparison days moved onto the period's days, so both draw on one axis.</summary>
    public IReadOnlyDictionary<DateOnly, double> Shifted(IReadOnlyDictionary<DateOnly, double> days)
    {
        if (Prev is not { } p) return new Dictionary<DateOnly, double>();
        var shift = From.DayNumber - p.From.DayNumber;
        return days.Where(x => InPrev(x.Key)).ToDictionary(x => x.Key.AddDays(shift), x => x.Value);
    }

    /// <summary>One measure over time, with the comparison period as a second series when there is one.</summary>
    public ModuleChart Trend(string id, string title, string unit, string how, string label, IReadOnlyDictionary<DateOnly, double> days, bool zero = true,
        string type = ChartTypes.Line, bool average = false, string? note = null)
    {
        var series = new List<ModuleSeries> { new("actual", label) };
        var columns = new List<IReadOnlyList<double?>> { Bucket(days, zero) };
        var prev = Shifted(days);
        if (prev.Count > 0) { series.Add(new("previous", "Comparison period", SeriesRoles.Previous)); columns.Add(Bucket(prev, zero)); }
        if (average && Grain == Grains.Day && columns[0].Count(v => v is not null) >= 7)
        {
            series.Add(new("average", "7-day average", SeriesRoles.Average));
            columns.Add(ModuleMath.MovingAverage(columns[0], 7));
        }
        return Over(id, title, type, unit, how, series, columns, note);
    }

    /// <summary>Counts of dated things over time (a period without any is a real zero).</summary>
    public ModuleChart Count(string id, string title, string unit, string how, string label, IEnumerable<DateOnly> dates, string type = ChartTypes.Column, string? note = null) =>
        Trend(id, title, unit, how, label, dates.GroupBy(d => d).ToDictionary(g => g.Key, g => (double)g.Count()), true, type, false, note);

    /// <summary>Several measures over time, one per category.</summary>
    public ModuleChart Breakdown(string id, string title, string unit, string how, IEnumerable<(DateOnly Day, string Key, double N)> rows, Func<string, string> label,
        string type = ChartTypes.Stacked, int top = 6, string? note = null)
    {
        var list = rows.Where(r => InPeriod(r.Day)).ToList();
        var keys = list.GroupBy(r => r.Key).OrderByDescending(g => g.Sum(x => x.N)).ThenBy(g => g.Key, StringComparer.Ordinal).Select(g => g.Key).ToList();
        var shown = keys.Count > top ? keys.Take(top - 1).ToList() : keys;
        var series = shown.Select(k => new ModuleSeries(k, label(k))).ToList();
        IReadOnlyDictionary<DateOnly, double> Days(Func<string, bool> pick) => list.Where(r => pick(r.Key)).GroupBy(r => r.Day).ToDictionary(g => g.Key, g => g.Sum(x => x.N));
        var columns = shown.Select(k => Bucket(Days(x => x == k), true)).ToList();
        if (keys.Count > shown.Count) { series.Add(new("__other", "Other")); columns.Add(Bucket(Days(x => !shown.Contains(x)), true)); }
        return Over(id, title, type, unit, how, series, columns, note);
    }

    public ModuleChart Over(string id, string title, string type, string unit, string how, IReadOnlyList<ModuleSeries> series, IReadOnlyList<IReadOnlyList<double?>> columns, string? note = null) =>
        new(id, title, type, unit, series, Buckets.Select((b, i) => new ModulePoint(b.ToString("yyyy-MM-dd"), Grains.Label(b, Grain),
            series.Select((s, j) => (s.Key, V: columns[j][i])).ToDictionary(x => x.Key, x => x.V))).ToList(), how, note, null, true);

    private static IReadOnlyDictionary<string, double?> One(double? v) => new Dictionary<string, double?> { ["value"] = v };

    /// <summary>Named things compared by one measure, largest first.</summary>
    public static ModuleChart Bars(string id, string title, string unit, string how, IEnumerable<(string Key, string Label, double Value)> rows, string? drill = null, int top = 12,
        string type = ChartTypes.Bar, string? note = null, bool sort = true)
    {
        var all = rows.Where(r => type != ChartTypes.Donut || r.Value > 0).ToList();
        if (sort) all = all.OrderByDescending(r => r.Value).ThenBy(r => r.Label, StringComparer.Ordinal).ToList();
        var points = all.Take(top).Select(r => new ModulePoint(r.Key, r.Label, One(Math.Round(r.Value, 2)), drill is null ? null : r.Key)).ToList();
        if (all.Count > top)
        {
            if (type == ChartTypes.Donut) points.Add(new ModulePoint("__other", "Other", One(Math.Round(all.Skip(top).Sum(r => r.Value), 2))));
            else note = $"{(note is null ? "" : note + " ")}Top {top} of {all.Count}.";
        }
        return new ModuleChart(id, title, type, unit, new[] { new ModuleSeries("value", title) }, points, how, note, drill);
    }

    public static ModuleChart Donut(string id, string title, string unit, string how, IEnumerable<(string Key, string Label, double Value)> rows, string? note = null, string? drill = null) =>
        Bars(id, title, unit, how, rows, drill, 7, ChartTypes.Donut, note);

    /// <summary>Counts per category code, in words.</summary>
    public static IEnumerable<(string Key, string Label, double Value)> Tally(IEnumerable<string?> codes) =>
        codes.GroupBy(x => string.IsNullOrWhiteSpace(x) ? "" : x).Select(g => (g.Key, Words(g.Key), (double)g.Count()));

    /// <summary>Counts per name as people entered it.</summary>
    public static IEnumerable<(string Key, string Label, double Value)> Names(IEnumerable<string?> names) =>
        names.GroupBy(x => string.IsNullOrWhiteSpace(x) ? "" : x.Trim()).Select(g => (g.Key, g.Key == "" ? "Not recorded" : g.Key, (double)g.Count()));

    /// <summary>Causes from the most to the least with their running share.</summary>
    public static ModuleChart Pareto(string id, string title, string unit, string how, IEnumerable<(string Key, string Label, double Value)> rows, string? note = null, string? drill = null)
    {
        var all = rows.Where(r => r.Value > 0).OrderByDescending(r => r.Value).ThenBy(r => r.Label, StringComparer.Ordinal).ToList();
        var total = all.Sum(r => r.Value);
        double run = 0;
        var points = all.Take(12).Select(r =>
        {
            run += r.Value;
            return new ModulePoint(r.Key, r.Label, new Dictionary<string, double?> { ["value"] = Math.Round(r.Value, 2), ["cumulative"] = AnalyticsMath.Pct(run, total) }, drill is null ? null : r.Key);
        }).ToList();
        return new ModuleChart(id, title, ChartTypes.Pareto, unit, new[] { new ModuleSeries("value", title), new ModuleSeries("cumulative", "Cumulative share %", SeriesRoles.Average) }, points, how, note, drill);
    }

    /// <summary>Actual against a target per thing.</summary>
    public static ModuleChart Progress(string id, string title, string unit, string how, IEnumerable<(string Key, string Label, double Actual, double Target)> rows, string? drill = null, string? note = null) =>
        new(id, title, ChartTypes.Progress, unit, new[] { new ModuleSeries("actual", "Actual"), new ModuleSeries("target", "Target", SeriesRoles.Target) },
            rows.Where(r => r.Target > 0).Take(15).Select(r => new ModulePoint(r.Key, r.Label,
                new Dictionary<string, double?> { ["actual"] = Math.Round(r.Actual, 1), ["target"] = Math.Round(r.Target, 1) }, drill is null ? null : r.Key)).ToList(), how, note, drill);

    /// <summary>Rows × columns; a cell without records stays null.</summary>
    public static ModuleChart Heat(string id, string title, string unit, string how, IReadOnlyList<(string Key, string Label)> rows, IReadOnlyList<(string Key, string Label)> columns,
        Func<string, string, double?> cell, string? note = null, bool wide = true) =>
        new(id, title, ChartTypes.Heatmap, unit, columns.Select(c => new ModuleSeries(c.Key, c.Label)).ToList(),
            rows.Select(r => new ModulePoint(r.Key, r.Label, columns.ToDictionary(c => c.Key, c => cell(r.Key, c.Key)))).ToList(), how, note, null, wide);

    /// <summary>When things happen: weekday × hour of factory time.</summary>
    public ModuleChart WeekHours(string id, string title, string unit, string how, IEnumerable<(DayOfWeek Day, int Hour, double N)> rows, string? note = null)
    {
        var cells = rows.GroupBy(x => ((int)x.Day, x.Hour)).ToDictionary(g => g.Key, g => g.Sum(x => x.N));
        var hours = cells.Keys.Select(k => k.Hour).Distinct().OrderBy(h => h).Select(h => (h.ToString(), $"{h:00}:00")).ToList();
        return Heat(id, title, unit, how, cells.Count == 0 ? Array.Empty<(string, string)>() : Weekdays, hours,
            (d, h) => cells.TryGetValue((int.Parse(d), int.Parse(h)), out var v) ? v : 0, note);
    }

    /// <summary>Stacked categories per named thing (not over time).</summary>
    public static ModuleChart StackedBy(string id, string title, string unit, string how, IReadOnlyList<ModuleSeries> series,
        IEnumerable<(string Key, string Label, IReadOnlyDictionary<string, double?> Values)> rows, string? drill = null, string? note = null) =>
        new(id, title, ChartTypes.Stacked, unit, series, rows.Select(r => new ModulePoint(r.Key, r.Label, r.Values, drill is null ? null : r.Key)).ToList(), how, note, drill);

    /// <summary>Saturday first, the working week.</summary>
    public static readonly IReadOnlyList<(string Key, string Label)> Weekdays =
        new[] { DayOfWeek.Saturday, DayOfWeek.Sunday, DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday }
            .Select(d => (((int)d).ToString(), d.ToString()[..3])).ToArray();

    /// <summary>"UNDER_REVIEW" or "EndOfLine" as words.</summary>
    public static string Words(string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return "Not recorded";
        var s = code.Contains('_') || code.All(ch => !char.IsLower(ch)) ? code.Replace('_', ' ').ToLowerInvariant()
            : System.Text.RegularExpressions.Regex.Replace(code, "(?<=[a-z])(?=[A-Z])", " ").ToLowerInvariant();
        s = System.Text.RegularExpressions.Regex.Replace(s, @"\b(hr|qc|ai|rfid|lc|po|grn|aql|it|ok|erp|cctv)\b", m => m.Value.ToUpperInvariant());
        return char.ToUpperInvariant(s[0]) + s[1..];
    }

    public static IReadOnlyList<object?> Cells(params object?[] cells) => cells;

    /// <summary>One page of records worked out in memory (documents, registers).</summary>
    public static ModuleRecordsDto Page(string kind, string title, string[] columns, IReadOnlyList<ModuleRecord> all, int page, int size) =>
        new(kind, title, columns, all.Skip((page - 1) * size).Take(size).ToList(), page, size, all.Count);

    /// <summary>Says how many documents are not counted yet because nobody approved them.</summary>
    public static string? Waiting(IEnumerable<Doc> docs, string what)
    {
        var n = docs.Count(d => d.Live && !d.Approved);
        return n == 0 ? null : $"{n} {what} not approved yet and not counted.";
    }

    /// <summary>A median waiting time, in hours, or in minutes when both periods are under two hours. Negative spans (clock mistakes) are left out.</summary>
    public static ModuleKpi Duration(string id, string label, string how, IEnumerable<TimeSpan> spans, IEnumerable<TimeSpan>? before = null, string? note = null)
    {
        double? Median(IEnumerable<TimeSpan>? s) => s is null ? null : ModuleMath.Median(s.Where(x => x >= TimeSpan.Zero).Select(x => x.TotalMinutes));
        var (now, old) = (Median(spans), Median(before));
        var minutes = Math.Max(now ?? 0, old ?? 0) < 120;
        double? In(double? v) => v is { } x ? Math.Round(minutes ? x : x / 60, 1) : null;
        return ModuleKpi.Of(id, label, In(now), minutes ? "minutes" : "hours", how, In(old), ModuleKpi.Down, MetricKinds.Derived, note);
    }

    /// <summary>The median length in hours; negative spans (clock mistakes) are left out.</summary>
    public static double? Hours(IEnumerable<TimeSpan> spans) => ModuleMath.Median(spans.Where(s => s >= TimeSpan.Zero).Select(s => s.TotalHours));
}

/// <summary>What a module returns; the service adds the scope, period and filters.</summary>
internal sealed record ModuleResult(IReadOnlyList<ModuleKpi> Kpis, IReadOnlyList<ModuleChart> Charts, IReadOnlyList<ModuleTable>? Tables = null, ModuleForecast? Forecast = null,
    IReadOnlyList<string>? Limits = null);

/// <summary>One analytics area. Stateless: everything about a request is in its context.</summary>
internal interface IAnalyticsModule
{
    ModuleDefinition Definition { get; }
    Task<ModuleResult> BuildAsync(ModuleContext c);
    /// <summary>A page of the records behind the charts; null for a kind the module (or the caller) doesn't have.</summary>
    Task<ModuleRecordsDto?> RecordsAsync(ModuleContext c, string kind, int page, int size);
}
