namespace BunonBrain.Application.Analytics;

// The shape every module's analytics share: KPIs with the comparison period
// beside them, charts whose type fits the data, detail tables, an optional
// forecast, and what the figures can't tell. One response shape, so every
// module page, export and the system overview read the same thing.

/// <summary>The filters of a module page. Dates are factory-local days; the comparison period is derived from <see cref="Compare"/>.</summary>
public sealed record ModuleFilter(
    Guid? FactoryId = null,
    Guid? DepartmentId = null,
    string? LineId = null,
    Guid? StyleId = null,
    string? Buyer = null,
    DateOnly? From = null,
    DateOnly? To = null,
    string? Compare = null,
    DateOnly? CompareFrom = null,
    DateOnly? CompareTo = null,
    string? Grain = null,
    string? Source = null);

/// <summary>Which organisational filters a module understands.</summary>
public static class ModuleFilters
{
    public const string Department = "department";
    public const string Line = "line";
    public const string Style = "style";
    public const string Buyer = "buyer";
    public const string Source = "source";
}

/// <summary>One analytics area: what it answers, who may open it and which filters and record lists it has.</summary>
public sealed record ModuleDefinition(
    string Id,
    string Title,
    string Group,
    string Purpose,
    IReadOnlyList<string> Permissions,
    IReadOnlyList<string> Filters,
    IReadOnlyList<ModuleRecordKind> Records,
    string? Link);

/// <summary>A list of source records behind a module's charts, with the permission it needs besides the module's own.</summary>
public sealed record ModuleRecordKind(string Id, string Title, [property: System.Text.Json.Serialization.JsonIgnore] string? Permission = null);

/// <summary>What the filter bar of the module pages offers, within the caller's reach.</summary>
public sealed record ModuleFilterOptions(IReadOnlyList<ModuleOption> Factories, IReadOnlyList<ModuleOption> Departments, IReadOnlyList<ModuleOption> Lines, IReadOnlyList<ModuleOption> Styles, IReadOnlyList<string> Buyers);

public sealed record ModuleOption(string Id, string Label, Guid? FactoryId = null);

/// <summary>One figure with its comparison and how it was worked out.</summary>
/// <param name="Better">UP or DOWN: the direction that is good; null when neither is (a change is then shown without judgement).</param>
public sealed record ModuleKpi(
    string Id,
    string Label,
    double? Value,
    string Unit,
    double? Previous,
    double? ChangePct,
    string? Better,
    string Kind,
    string Availability,
    string How,
    string? Note,
    double? Numerator,
    double? Denominator)
{
    public const string Up = "UP";
    public const string Down = "DOWN";

    /// <summary>A measured or derived number. A null value reads "no data", never zero.</summary>
    public static ModuleKpi Of(string id, string label, double? value, string unit, string how, double? previous = null, string? better = null,
        string kind = MetricKinds.Measured, string? note = null) =>
        new(id, label, value, unit, previous, ModuleMath.ChangePct(value, previous), better, kind, value is null ? Analytics.Availability.NoData : Analytics.Availability.Ok,
            how, note, null, null);

    /// <summary>A percentage with its counts. Without a denominator it is "no data", not 0 %. Its change is in percentage points.</summary>
    public static ModuleKpi Ratio(string id, string label, double numerator, double denominator, string how, double? prevNumerator = null, double? prevDenominator = null,
        string? better = null, string? note = null)
    {
        var value = AnalyticsMath.Pct(numerator, denominator);
        var previous = prevNumerator is { } n && prevDenominator is { } d ? AnalyticsMath.Pct(n, d) : null;
        return new(id, label, value, "%", previous, value is { } v && previous is { } p ? Math.Round(v - p, 1) : null, better, MetricKinds.Derived,
            value is null ? Analytics.Availability.NoData : Analytics.Availability.Ok, how, note, numerator, denominator);
    }
}

public static class ChartTypes
{
    /// <summary>Trend over time.</summary>
    public const string Line = "LINE";
    /// <summary>Running total over time.</summary>
    public const string Area = "AREA";
    /// <summary>One value per period.</summary>
    public const string Column = "COLUMN";
    /// <summary>Comparison between named things, longest first.</summary>
    public const string Bar = "BAR";
    /// <summary>Category breakdown per period or thing.</summary>
    public const string Stacked = "STACKED";
    /// <summary>Share of a whole.</summary>
    public const string Donut = "DONUT";
    /// <summary>Two dimensions: rows are points, columns are series.</summary>
    public const string Heatmap = "HEATMAP";
    /// <summary>Actual against a target per thing (series "actual" and "target").</summary>
    public const string Progress = "PROGRESS";
    /// <summary>Causes from the most to the least, with the cumulative share (series "value" and "cumulative").</summary>
    public const string Pareto = "PARETO";
    /// <summary>Two measures of the same day against each other (series "x" and "y").</summary>
    public const string Scatter = "SCATTER";
}

/// <summary>What a series is, so an estimate is never drawn like a measurement.</summary>
public static class SeriesRoles
{
    public const string Actual = "ACTUAL";
    public const string Target = "TARGET";
    public const string Previous = "PREVIOUS";
    public const string Average = "AVERAGE";
}

public sealed record ModuleSeries(string Key, string Label, string Role = SeriesRoles.Actual);

/// <param name="Drill">The value the chart's drill filter takes when this point is chosen; null when it can't be opened.</param>
public sealed record ModulePoint(string Key, string Label, IReadOnlyDictionary<string, double?> Values, string? Drill = null);

/// <param name="DrillFilter">The page filter a point sets (line, style, buyer, department), or "record:&lt;kind&gt;:&lt;field&gt;" to open the records.</param>
public sealed record ModuleChart(string Id, string Title, string Type, string Unit, IReadOnlyList<ModuleSeries> Series, IReadOnlyList<ModulePoint> Points, string How,
    string? Note = null, string? DrillFilter = null, bool Wide = false)
{
    /// <summary>True when there is something to draw.</summary>
    public bool HasData => Points.Any(p => p.Values.Values.Any(v => v is not null and not 0));
}

public sealed record ModuleTable(string Id, string Title, IReadOnlyList<string> Columns, IReadOnlyList<IReadOnlyList<object?>> Rows, string? Note = null);

/// <summary>A statistical estimate of the coming days: never AI, never mixed with the actuals.</summary>
/// <param name="Available">False when the history is too short or too irregular; <paramref name="Reason"/> says why.</param>
public sealed record ModuleForecast(string Title, string Unit, bool Available, string? Reason, string Method, int HistoryDays, double? BacktestErrorPct,
    IReadOnlyList<ForecastActual> History, IReadOnlyList<ForecastPoint> Points, string Limits);

public sealed record ForecastActual(DateOnly Date, double Value);

public sealed record ForecastPoint(DateOnly Date, double Estimate, double Low, double High);

public sealed record ModulePeriod(DateOnly From, DateOnly To, int Days);

public sealed record ModuleAnalyticsDto(
    ModuleDefinition Module,
    string Scope,
    ModulePeriod Period,
    ModulePeriod? Comparison,
    string Compare,
    string Grain,
    string TimeZone,
    string Source,
    IReadOnlyList<ReportFilter> Filters,
    DateTimeOffset GeneratedAt,
    IReadOnlyList<ModuleKpi> Kpis,
    IReadOnlyList<ModuleChart> Charts,
    IReadOnlyList<ModuleTable> Tables,
    ModuleForecast? Forecast,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<string> Limits);

/// <summary>One page of the records behind a chart.</summary>
public sealed record ModuleRecordsDto(string Kind, string Title, IReadOnlyList<string> Columns, IReadOnlyList<ModuleRecord> Items, int Page, int PageSize, int Total);

/// <param name="Link">The record's own page in its module, when it has one.</param>
public sealed record ModuleRecord(IReadOnlyList<object?> Cells, string? Link);

/// <summary>The headline of one module on the system-wide overview.</summary>
public sealed record ModuleHeadline(ModuleDefinition Module, IReadOnlyList<ModuleKpi> Kpis, ModuleChart? Trend, string? Error, IReadOnlyList<string>? Warnings = null);

public sealed record SystemAnalyticsDto(string Scope, ModulePeriod Period, ModulePeriod? Comparison, string Compare, string TimeZone, DateTimeOffset GeneratedAt,
    IReadOnlyList<ModuleHeadline> Modules);

/// <summary>What the module pages compare with.</summary>
public static class Comparisons
{
    public const string None = "NONE";
    /// <summary>The same number of days just before the period.</summary>
    public const string Previous = "PREVIOUS";
    /// <summary>The same dates one year earlier.</summary>
    public const string Year = "YEAR";
    public const string Custom = "CUSTOM";
    public static readonly IReadOnlyList<string> All = new[] { None, Previous, Year, Custom };

    public static string? Parse(string? v) => string.IsNullOrWhiteSpace(v) ? Previous : All.FirstOrDefault(x => string.Equals(x, v.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>The comparison days of a period, or null for none.</summary>
    public static (DateOnly From, DateOnly To)? Range(string compare, DateOnly from, DateOnly to, DateOnly? customFrom, DateOnly? customTo) => compare switch
    {
        Previous => (from.AddDays(-(to.DayNumber - from.DayNumber + 1)), from.AddDays(-1)),
        Year => (from.AddYears(-1), to.AddYears(-1)),
        Custom when customFrom is { } a && customTo is { } b => (a, b),
        _ => null,
    };
}

/// <summary>How days are grouped. Weeks start on Saturday, the working week used across the product.</summary>
public static class Grains
{
    public const string Day = "DAY";
    public const string Week = "WEEK";
    public const string Month = "MONTH";
    public const string Quarter = "QUARTER";
    public const string Year = "YEAR";
    public static readonly IReadOnlyList<string> All = new[] { Day, Week, Month, Quarter, Year };

    /// <summary>The named grain; empty picks one that keeps a chart readable; unknown is null.</summary>
    public static string? Parse(string? v, int days) => string.IsNullOrWhiteSpace(v)
        ? days <= 45 ? Day : days <= 183 ? Week : days <= 1100 ? Month : Quarter
        : All.FirstOrDefault(x => string.Equals(x, v.Trim(), StringComparison.OrdinalIgnoreCase));

    public static DateOnly Start(DateOnly d, string grain) => grain switch
    {
        Week => d.AddDays(-(((int)d.DayOfWeek + 1) % 7)),
        Month => new DateOnly(d.Year, d.Month, 1),
        Quarter => new DateOnly(d.Year, (d.Month - 1) / 3 * 3 + 1, 1),
        Year => new DateOnly(d.Year, 1, 1),
        _ => d,
    };

    public static DateOnly Next(DateOnly start, string grain) => grain switch
    {
        Week => start.AddDays(7),
        Month => start.AddMonths(1),
        Quarter => start.AddMonths(3),
        Year => start.AddYears(1),
        _ => start.AddDays(1),
    };

    public static string Label(DateOnly start, string grain)
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        return grain switch
        {
            Week => $"Week of {start.ToString("d MMM", inv)}",
            Month => start.ToString("MMM yyyy", inv),
            Quarter => $"Q{(start.Month - 1) / 3 + 1} {start.Year}",
            Year => start.Year.ToString(inv),
            _ => start.ToString("d MMM", inv),
        };
    }

    /// <summary>The start of every bucket a range touches, in order (so an empty period is shown as empty, not skipped).</summary>
    public static IReadOnlyList<DateOnly> Buckets(DateOnly from, DateOnly to, string grain)
    {
        var list = new List<DateOnly>();
        for (var b = Start(from, grain); b <= to; b = Next(b, grain)) list.Add(b);
        return list;
    }
}

/// <summary>The deterministic statistics behind the module pages (pure; unit-tested).</summary>
public static class ModuleMath
{
    /// <summary>Change from the comparison value in %, null when there is nothing to compare with.</summary>
    public static double? ChangePct(double? value, double? previous) =>
        value is { } v && previous is { } p && p != 0 ? Math.Round((v - p) / Math.Abs(p) * 100, 1) : null;

    public static double? Average(IReadOnlyCollection<double> v) => v.Count == 0 ? null : Math.Round(v.Average(), 2);

    public static double? Median(IEnumerable<double> values)
    {
        var v = values.OrderBy(x => x).ToList();
        if (v.Count == 0) return null;
        var mid = v.Count / 2;
        return Math.Round(v.Count % 2 == 1 ? v[mid] : (v[mid - 1] + v[mid]) / 2, 2);
    }

    /// <summary>Mean of the last <paramref name="window"/> known values up to each point; null until the window is full.</summary>
    public static IReadOnlyList<double?> MovingAverage(IReadOnlyList<double?> values, int window)
    {
        var result = new double?[values.Count];
        var known = new Queue<double>();
        for (var i = 0; i < values.Count; i++)
        {
            if (values[i] is { } v)
            {
                known.Enqueue(v);
                if (known.Count > window) known.Dequeue();
            }
            result[i] = values[i] is not null && known.Count == window ? Math.Round(known.Average(), 1) : null;
        }
        return result;
    }

    /// <summary>Pearson correlation; null with fewer than <paramref name="min"/> pairs or when a measure never changes.</summary>
    public static double? Correlation(IReadOnlyList<(double X, double Y)> pairs, int min = 10)
    {
        if (pairs.Count < min) return null;
        double mx = pairs.Average(p => p.X), my = pairs.Average(p => p.Y);
        double sxy = 0, sxx = 0, syy = 0;
        foreach (var (x, y) in pairs) { sxy += (x - mx) * (y - my); sxx += (x - mx) * (x - mx); syy += (y - my) * (y - my); }
        return sxx < 1e-9 || syy < 1e-9 ? null : Math.Round(sxy / Math.Sqrt(sxx * syy), 2);
    }

    /// <summary>Plain words for a correlation: how strongly two measures moved together, never why.</summary>
    public static string Association(double? r) => r is not { } v ? "Not enough matching days"
        : Math.Abs(v) < 0.3 ? "No clear link" : $"{(Math.Abs(v) < 0.6 ? "Moderate" : "Strong")} link, {(v > 0 ? "moving together" : "moving opposite")}";
}

/// <summary>
/// A short statistical forecast from past working days. Two simple methods
/// (recent average and straight-line trend) are each tried on days already
/// known; the one with the smaller error is used, and that error is reported.
/// The band is ±1.28 residual standard deviations (about 80 % of days when the
/// errors are normal). Too little history gives no forecast at all.
/// </summary>
public static class ForecastRules
{
    public const int MinDays = 14;
    public const int Horizon = 7;
    /// <summary>Only recent history counts: older conditions (other styles, other staffing) say little about next week.</summary>
    public const int MaxHistory = 60;
    /// <summary>History that ended longer ago than this says nothing about the coming days.</summary>
    public const int MaxStaleDays = 14;
    private const int Window = 7;
    private const double Band = 1.2816;
    private const string Average = "Average of the last 7 working days";
    private const string Trend = "Straight-line trend (least squares)";
    public const string Limits = "A statistical estimate from past days only. It doesn't know about new orders, style changes, holidays not entered, or absences ahead.";

    public static ModuleForecast None(string title, string unit, string reason, IReadOnlyList<ForecastActual>? history = null) =>
        new(title, unit, false, reason, "", history?.Count ?? 0, null, history ?? Array.Empty<ForecastActual>(), Array.Empty<ForecastPoint>(), Limits);

    /// <param name="days">Totals of the days that have records (a day without records is not a zero).</param>
    /// <param name="today">The running day: left out of the history because it is incomplete.</param>
    public static ModuleForecast Build(string title, string unit, IEnumerable<ForecastActual> days, DateOnly today, IReadOnlySet<DateOnly>? holidays = null)
    {
        var history = days.Where(d => d.Date < today).OrderBy(d => d.Date).TakeLast(MaxHistory).ToList();
        if (history.Count < MinDays)
            return None(title, unit, $"Needs at least {MinDays} finished days with records; there are {history.Count}.", history);
        var stale = today.DayNumber - history[^1].Date.DayNumber;
        if (stale > MaxStaleDays)
            return None(title, unit, $"The last record is from {history[^1].Date:yyyy-MM-dd}, {stale} days ago: too old to estimate the coming days.", history);

        var v = history.Select(h => h.Value).ToList();
        var test = Math.Max(4, v.Count / 4);
        var (avgErr, trendErr) = (Backtest(v, test, AverageOf), Backtest(v, test, TrendOf));
        var useTrend = trendErr.Mae < avgErr.Mae;
        Func<IReadOnlyList<double>, double> predict = useTrend ? TrendOf : AverageOf;
        var chosen = useTrend ? trendErr : avgErr;

        // Weekdays never worked in the history (the weekly day off) and known holidays get no estimate.
        var worked = history.Select(h => h.Date.DayOfWeek).ToHashSet();
        var points = new List<ForecastPoint>();
        var step = 0;
        for (var d = today; points.Count < Horizon && d < today.AddDays(28); d = d.AddDays(1))
        {
            if (!worked.Contains(d.DayOfWeek) || holidays?.Contains(d) == true) continue;
            step++;
            var estimate = Math.Max(0, useTrend ? TrendAt(v, v.Count - 1 + step) : predict(v));
            points.Add(new ForecastPoint(d, Math.Round(estimate, 0), Math.Round(Math.Max(0, estimate - Band * chosen.Sd), 0), Math.Round(estimate + Band * chosen.Sd, 0)));
        }
        return new ModuleForecast(title, unit, true, null, useTrend ? Trend : Average, history.Count, chosen.Mape, history, points, Limits);
    }

    /// <summary>
    /// The day the remaining pieces are done at the pace of the last 7 recorded days, without Fridays unless
    /// they were worked lately. Null when nothing was recorded lately (<see cref="MaxStaleDays"/>), fewer than 3 days are known, or it would take over two years.
    /// </summary>
    public static DateOnly? Completion(double remaining, IEnumerable<ForecastActual> days, DateOnly today)
    {
        var recent = days.Where(d => d.Date < today && d.Value > 0).OrderBy(d => d.Date).TakeLast(Window).ToList();
        if (remaining <= 0 || recent.Count < 3 || today.DayNumber - recent[^1].Date.DayNumber > MaxStaleDays) return null;
        var pace = recent.Average(d => d.Value);
        // Friday is the weekly day off, unless it was worked lately.
        var friday = recent.Any(d => d.Date.DayOfWeek == DayOfWeek.Friday);
        for (var d = today; d < today.AddDays(730); d = d.AddDays(1))
        {
            if (d.DayOfWeek == DayOfWeek.Friday && !friday) continue;
            remaining -= pace;
            if (remaining <= 0) return d;
        }
        return null;
    }

    private static double AverageOf(IReadOnlyList<double> v) => v.TakeLast(Window).Average();

    private static double TrendOf(IReadOnlyList<double> v) => TrendAt(v, v.Count);

    /// <summary>The least-squares line through the values, read at position <paramref name="at"/>.</summary>
    public static double TrendAt(IReadOnlyList<double> v, int at)
    {
        double mx = (v.Count - 1) / 2.0, my = v.Average(), sxy = 0, sxx = 0;
        for (var i = 0; i < v.Count; i++) { sxy += (i - mx) * (v[i] - my); sxx += (i - mx) * (i - mx); }
        return my + (sxx == 0 ? 0 : sxy / sxx) * (at - mx);
    }

    /// <summary>One-step-ahead errors over the last <paramref name="test"/> days, each predicted only from the days before it.</summary>
    private static (double Mae, double Sd, double? Mape) Backtest(IReadOnlyList<double> v, int test, Func<IReadOnlyList<double>, double> predict)
    {
        var errors = new List<double>();
        var pct = new List<double>();
        for (var i = v.Count - test; i < v.Count; i++)
        {
            var e = v[i] - predict(v.Take(i).ToList());
            errors.Add(e);
            if (v[i] != 0) pct.Add(Math.Abs(e / v[i]) * 100);
        }
        return (errors.Average(Math.Abs), Math.Sqrt(errors.Average(e => e * e)), pct.Count == 0 ? null : Math.Round(pct.Average(), 1));
    }
}
