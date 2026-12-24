using BunonBrain.Application.Analytics;

namespace BunonBrain.Api.Tests;

/// <summary>The deterministic rules behind the module analytics: periods, grouping, averages, correlation and the statistical estimate.</summary>
public sealed class ModuleMathTests
{
    private static DateOnly D(int y, int m, int d) => new(y, m, d);

    [Fact]
    public void Comparison_ranges_have_the_same_length_and_never_overlap()
    {
        Assert.Equal((D(2026, 11, 1), D(2026, 11, 30)), Comparisons.Range(Comparisons.Previous, D(2026, 12, 1), D(2026, 12, 30), null, null));
        Assert.Equal((D(2025, 12, 1), D(2025, 12, 31)), Comparisons.Range(Comparisons.Year, D(2026, 12, 1), D(2026, 12, 31), null, null));
        Assert.Equal((D(2027, 2, 28), D(2027, 2, 28)), Comparisons.Range(Comparisons.Year, D(2028, 2, 29), D(2028, 2, 29), null, null)); // leap day
        Assert.Equal((D(2026, 1, 1), D(2026, 1, 5)), Comparisons.Range(Comparisons.Custom, D(2026, 12, 1), D(2026, 12, 31), D(2026, 1, 1), D(2026, 1, 5)));
        Assert.Null(Comparisons.Range(Comparisons.Custom, D(2026, 12, 1), D(2026, 12, 31), null, null));
        Assert.Null(Comparisons.Range(Comparisons.None, D(2026, 12, 1), D(2026, 12, 31), null, null));
        Assert.Equal(Comparisons.Previous, Comparisons.Parse(" "));
        Assert.Equal(Comparisons.Year, Comparisons.Parse("year"));
        Assert.Null(Comparisons.Parse("decade"));
    }

    [Fact]
    public void Grains_group_on_the_right_boundaries()
    {
        Assert.Equal(D(2026, 12, 19), Grains.Start(D(2026, 12, 19), Grains.Week)); // a Saturday starts its own week
        Assert.Equal(D(2026, 12, 19), Grains.Start(D(2026, 12, 25), Grains.Week)); // the Friday after belongs to it
        Assert.Equal(D(2026, 10, 1), Grains.Start(D(2026, 12, 31), Grains.Quarter));
        Assert.Equal("Q4 2026", Grains.Label(D(2026, 10, 1), Grains.Quarter));
        Assert.Equal(new[] { D(2026, 12, 1), D(2027, 1, 1), D(2027, 2, 1) }, Grains.Buckets(D(2026, 12, 31), D(2027, 2, 1), Grains.Month));
        Assert.Equal(new[] { D(2026, 1, 1), D(2027, 1, 1) }, Grains.Buckets(D(2026, 6, 1), D(2027, 6, 1), Grains.Year));
        Assert.Single(Grains.Buckets(D(2026, 12, 24), D(2026, 12, 24), Grains.Day));
        Assert.Equal((Grains.Day, Grains.Week, Grains.Month, Grains.Quarter), (Grains.Parse(null, 45), Grains.Parse(null, 46), Grains.Parse("", 366), Grains.Parse(null, 1500)));
        Assert.Null(Grains.Parse("hour", 10));
    }

    [Fact]
    public void Change_average_and_median_never_invent_a_value()
    {
        Assert.Equal(25, ModuleMath.ChangePct(125, 100));
        Assert.Equal(-50, ModuleMath.ChangePct(-3, -2));
        Assert.Null(ModuleMath.ChangePct(5, 0));
        Assert.Null(ModuleMath.ChangePct(5, null));
        Assert.Null(ModuleMath.ChangePct(null, 5));
        Assert.Null(ModuleMath.Average(Array.Empty<double>()));
        Assert.Null(ModuleMath.Median(Array.Empty<double>()));
        Assert.Equal(2.5, ModuleMath.Median(new double[] { 4, 1, 3, 2 }));
        Assert.Equal(3, ModuleMath.Median(new double[] { 9, 1, 3 }));
    }

    [Fact]
    public void A_moving_average_waits_for_a_full_window_and_skips_days_without_records()
    {
        var r = ModuleMath.MovingAverage(new double?[] { 1, null, 2, 3, 7 }, 3);
        Assert.Equal(new double?[] { null, null, null, 2, 4 }, r);
    }

    [Fact]
    public void Correlation_needs_enough_varying_pairs()
    {
        var up = Enumerable.Range(1, 12).Select(i => ((double)i, i * 2.0)).ToList();
        Assert.Equal(1, ModuleMath.Correlation(up));
        Assert.Equal(-1, ModuleMath.Correlation(up.Select(p => (p.Item1, -p.Item2)).ToList()));
        Assert.Null(ModuleMath.Correlation(up.Take(9).ToList()));
        Assert.Null(ModuleMath.Correlation(up.Select(p => (p.Item1, 5.0)).ToList()));
        Assert.Equal("Not enough matching days", ModuleMath.Association(null));
        Assert.Equal("No clear link", ModuleMath.Association(-0.2));
        Assert.Equal("Strong link, moving opposite", ModuleMath.Association(-0.8));
    }

    private static readonly DateOnly Today = D(2026, 12, 24); // a Thursday

    /// <summary>Finished working days (no Fridays) up to yesterday, oldest first.</summary>
    private static List<ForecastActual> History(int days, Func<int, double> value, int endedDaysAgo = 1)
    {
        var dates = new List<DateOnly>();
        for (var d = Today.AddDays(-endedDaysAgo); dates.Count < days; d = d.AddDays(-1)) if (d.DayOfWeek != DayOfWeek.Friday) dates.Add(d);
        dates.Reverse();
        return dates.Select((d, i) => new ForecastActual(d, value(i))).ToList();
    }

    [Fact]
    public void No_estimate_without_enough_recent_history()
    {
        var few = ForecastRules.Build("t", "pieces", History(13, _ => 100), Today);
        Assert.False(few.Available);
        Assert.Contains("there are 13", few.Reason);
        Assert.Empty(few.Points);
        var old = ForecastRules.Build("t", "pieces", History(30, _ => 100, endedDaysAgo: 15), Today);
        Assert.False(old.Available);
        Assert.Contains("too old", old.Reason);
        Assert.False(ForecastRules.Build("t", "pieces", Array.Empty<ForecastActual>(), Today).Available);
    }

    [Fact]
    public void An_estimate_starts_today_skips_days_off_and_leaves_the_running_day_out()
    {
        var history = History(20, _ => 100);
        history.Add(new ForecastActual(Today, 3)); // the running day is incomplete
        var f = ForecastRules.Build("t", "pieces", history, Today, new HashSet<DateOnly> { D(2026, 12, 26) });
        Assert.True(f.Available);
        Assert.Equal(20, f.HistoryDays);
        Assert.Equal(ForecastRules.Horizon, f.Points.Count);
        Assert.Equal(Today, f.Points[0].Date);
        Assert.DoesNotContain(f.Points, p => p.Date.DayOfWeek == DayOfWeek.Friday || p.Date == D(2026, 12, 26));
        Assert.All(f.Points, p => Assert.Equal((100d, 100d, 100d), (p.Estimate, p.Low, p.High)));
        Assert.Equal(0, f.BacktestErrorPct);
    }

    [Fact]
    public void A_steady_rise_uses_the_trend_and_an_estimate_never_goes_below_zero()
    {
        var up = ForecastRules.Build("t", "pieces", History(20, i => 100 + 10 * i), Today);
        Assert.StartsWith("Straight-line", up.Method);
        Assert.Equal(300, up.Points[0].Estimate); // the 21st value of 100, 110, …
        var down = ForecastRules.Build("t", "pieces", History(20, i => 100 - 5 * i), Today);
        Assert.All(down.Points, p => Assert.True(p.Estimate >= 0 && p.Low >= 0));
    }

    [Fact]
    public void Completion_follows_the_recent_pace_and_the_weekly_day_off()
    {
        var pace = History(10, _ => 100);
        Assert.Equal(Today, ForecastRules.Completion(100, pace, Today));
        Assert.Equal(D(2026, 12, 26), ForecastRules.Completion(200, pace, Today)); // Friday 25 is off
        Assert.Null(ForecastRules.Completion(0, pace, Today));
        Assert.Null(ForecastRules.Completion(100, pace.Take(2), Today));
        Assert.Null(ForecastRules.Completion(100, History(10, _ => 100, endedDaysAgo: 15), Today));
        Assert.Null(ForecastRules.Completion(1_000_000, pace, Today)); // more than two years
    }
}
