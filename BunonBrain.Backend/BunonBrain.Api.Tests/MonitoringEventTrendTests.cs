using BunonBrain.Application.Monitoring;
using BunonBrain.Infrastructure.Monitoring;
using BunonBrain.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BunonBrain.Api.Tests;

/// <summary>
/// The monitoring room's events-over-time chart: hourly buckets for short
/// ranges, Dhaka days for long ones, empty buckets kept as zeros, and a
/// grouped query that Postgres can run.
/// </summary>
public sealed class MonitoringEventTrendTests
{
    private static MonitoringRoomService.EventHourRow Row(string utc, string category, string source, int count) =>
        new(DateTimeOffset.Parse(utc), category, source, count);

    [Fact]
    public void Short_range_lists_every_hour_with_zeros_for_quiet_ones()
    {
        var from = DateTimeOffset.Parse("2026-12-22T05:20:00Z");
        var to = DateTimeOffset.Parse("2026-12-22T09:10:00Z");
        var trend = MonitoringRoomService.EventTrend(new[]
        {
            Row("2026-12-22T05:00:00Z", MonitoringCategories.Vision, MonitoringSourceTypes.Simulated, 3),
            Row("2026-12-22T05:00:00Z", MonitoringCategories.System, MonitoringSourceTypes.Real, 2),
            Row("2026-12-22T08:00:00Z", MonitoringCategories.Vision, MonitoringSourceTypes.Real, 7),
        }, from, to);

        Assert.Equal("HOUR", trend.Bucket);
        Assert.Equal(5, trend.Points.Count); // 05, 06, 07, 08, 09
        Assert.Equal(DateTimeOffset.Parse("2026-12-22T05:00:00Z"), trend.Points[0].Start);
        Assert.Equal((3, 2, 3, 2), (trend.Points[0].Vision, trend.Points[0].System, trend.Points[0].Simulated, trend.Points[0].Real));
        Assert.All(new[] { trend.Points[1], trend.Points[2], trend.Points[4] }, p => Assert.Equal(0, p.Vision + p.System));
        Assert.Equal(7, trend.Points[3].Vision);
        Assert.Equal(7, trend.Points[3].Real);
    }

    [Fact]
    public void Long_range_buckets_by_Dhaka_day()
    {
        var from = DateTimeOffset.Parse("2026-12-15T18:00:00Z"); // 16 Dec 00:00 Dhaka
        var to = DateTimeOffset.Parse("2026-12-22T09:00:00Z");
        var trend = MonitoringRoomService.EventTrend(new[]
        {
            // 17:59 UTC on the 18th is 23:59 Dhaka on the 18th; 18:00 UTC is already the 19th in Dhaka.
            Row("2026-12-18T17:00:00Z", MonitoringCategories.Vision, MonitoringSourceTypes.Simulated, 4),
            Row("2026-12-18T18:00:00Z", MonitoringCategories.Vision, MonitoringSourceTypes.Simulated, 6),
        }, from, to);

        Assert.Equal("DAY", trend.Bucket);
        Assert.Equal(7, trend.Points.Count); // 16 … 22 Dec (Dhaka)
        var day18 = trend.Points.Single(p => p.Start == DateTimeOffset.Parse("2026-12-17T18:00:00Z"));
        var day19 = trend.Points.Single(p => p.Start == DateTimeOffset.Parse("2026-12-18T18:00:00Z"));
        Assert.Equal(4, day18.Vision);
        Assert.Equal(6, day19.Vision);
        Assert.Equal(10, trend.Points.Sum(p => p.Simulated));
    }

    [Fact]
    public void Very_long_range_keeps_the_newest_buckets_only()
    {
        var trend = MonitoringRoomService.EventTrend(Array.Empty<MonitoringRoomService.EventHourRow>(),
            DateTimeOffset.Parse("2024-01-01T00:00:00Z"), DateTimeOffset.Parse("2026-12-22T00:00:00Z"));
        Assert.Equal(401, trend.Points.Count);
        Assert.Equal(DateTimeOffset.Parse("2026-12-21T18:00:00Z"), trend.Points[^1].Start);
    }

    [Fact]
    public void Hourly_grouping_translates_to_postgres_sql()
    {
        var opts = new DbContextOptionsBuilder<BunonBrainDbContext>().UseNpgsql("Host=localhost;Database=none", npg => npg.UseVector()).Options;
        using var db = new BunonBrainDbContext(opts);
        var sql = MonitoringRoomService.HourRows(db.MonitoringEvents.Where(e => e.OccurredAt >= DateTimeOffset.UnixEpoch)).ToQueryString();
        Assert.Contains("GROUP BY", sql);
        Assert.Contains("date_part('hour'", sql);
        Assert.Contains("count(*)", sql);
    }
}
