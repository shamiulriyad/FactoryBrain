using System.Text.Json;
using BunonBrain.Application.Attendance;
using BunonBrain.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BunonBrain.Infrastructure.Iot;

/// <summary>
/// Long-term machine telemetry. Raw messages are kept for the retention period; before they go, each day is
/// summed into <c>machine_telemetry_daily</c>, which is never cleaned up. Reads add the two, so a day that is
/// partly summarised still shows all of its messages.
/// </summary>
internal static class TelemetryHistory
{
    /// <summary>
    /// Summarise and remove up to <paramref name="batch"/> raw rows received before <paramref name="cutoff"/>, in one
    /// statement: either both happen or neither. Returns how many were removed.
    /// </summary>
    public static async Task<int> ArchiveAsync(BunonBrainDbContext db, DateTimeOffset cutoff, int batch, string zones, CancellationToken ct) =>
        (await db.Database.SqlQueryRaw<int>(ArchiveSql, cutoff, batch, zones, AttendanceRules.DefaultTimeZone).ToListAsync(ct))[0];

    /// <summary>Factory id → time zone as JSON, for the zones PostgreSQL knows (others fall back to the default).</summary>
    public static async Task<string> ZonesAsync(BunonBrainDbContext db, Guid? factoryId, CancellationToken ct)
    {
        var rows = await db.AttendancePolicies.AsNoTracking().Where(p => factoryId == null || p.FactoryId == factoryId)
            .Select(p => new { p.FactoryId, p.TimeZoneId }).ToListAsync(ct);
        var other = rows.Select(r => r.TimeZoneId).Where(z => z != AttendanceRules.DefaultTimeZone).Distinct().ToArray();
        var known = other.Length == 0 ? new List<string>()
            : await db.Database.SqlQuery<string>($"SELECT name AS \"Value\" FROM pg_timezone_names WHERE name = ANY({other})").ToListAsync(ct);
        return JsonSerializer.Serialize(rows.Where(r => known.Contains(r.TimeZoneId)).ToDictionary(r => r.FactoryId.ToString(), r => r.TimeZoneId));
    }

    /// <summary>A machine's telemetry per day, summarised and raw together, oldest first.</summary>
    public static Task<List<TelemetryDayRow>> DaysAsync(BunonBrainDbContext db, Guid machineId, Guid? deviceId, string source, DateOnly from, DateOnly to,
        string zones, CancellationToken ct)
    {
        // A day is at most 14 hours ahead of and 12 behind UTC: two days around the range let the raw rows use their index.
        var first = new DateTimeOffset(from.AddDays(-1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        var last = new DateTimeOffset(to.AddDays(2).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        return db.Database.SqlQueryRaw<TelemetryDayRow>(DaysSql, machineId, source, from, to, first, last, zones, AttendanceRules.DefaultTimeZone,
            deviceId ?? Guid.Empty).ToListAsync(ct);
    }

    private const string ArchiveSql = @"
        WITH gone AS (
            DELETE FROM machine_telemetry WHERE ""Id"" IN (
                SELECT ""Id"" FROM machine_telemetry WHERE ""ReceivedAt"" < {0} ORDER BY ""ReceivedAt"" LIMIT {1})
            RETURNING *, (""OccurredAt"" AT TIME ZONE coalesce({2}::jsonb ->> ""FactoryId""::text, {3}))::date AS local_day
        ), kept AS (
            INSERT INTO machine_telemetry_daily AS d (""FactoryId"", ""DeviceId"", ""MachineId"", ""Day"", ""SourceType"", ""Messages"", ""ErrorMessages"",
                ""PowerCount"", ""PowerSum"", ""PowerMin"", ""PowerMax"", ""CurrentCount"", ""CurrentSum"", ""CurrentMin"", ""CurrentMax"", ""TemperatureCount"", ""TemperatureSum"", ""TemperatureMin"", ""TemperatureMax"", ""VibrationCount"", ""VibrationSum"", ""VibrationMin"", ""VibrationMax"",
                ""FirstAt"", ""LastAt"", ""UpdatedAt"")
            SELECT ""FactoryId"", ""DeviceId"", ""MachineId"", local_day, ""SourceType"", count(*), count(""ErrorCode""),
                count(""PowerWatts""), sum(""PowerWatts""), min(""PowerWatts""), max(""PowerWatts""), count(""CurrentAmps""), sum(""CurrentAmps""), min(""CurrentAmps""), max(""CurrentAmps""), count(""TemperatureC""), sum(""TemperatureC""), min(""TemperatureC""), max(""TemperatureC""), count(""VibrationMmS""), sum(""VibrationMmS""), min(""VibrationMmS""), max(""VibrationMmS""),
                min(""OccurredAt""), max(""OccurredAt""), now()
            FROM gone GROUP BY ""FactoryId"", ""DeviceId"", ""MachineId"", local_day, ""SourceType""
            ON CONFLICT (""DeviceId"", ""MachineId"", ""Day"", ""SourceType"") DO UPDATE SET
                ""Messages"" = d.""Messages"" + excluded.""Messages"", ""ErrorMessages"" = d.""ErrorMessages"" + excluded.""ErrorMessages"",
                ""PowerCount"" = d.""PowerCount"" + excluded.""PowerCount"", ""PowerSum"" = CASE WHEN d.""PowerSum"" IS NULL THEN excluded.""PowerSum"" ELSE d.""PowerSum"" + coalesce(excluded.""PowerSum"", 0) END, ""PowerMin"" = least(d.""PowerMin"", excluded.""PowerMin""), ""PowerMax"" = greatest(d.""PowerMax"", excluded.""PowerMax""),
                ""CurrentCount"" = d.""CurrentCount"" + excluded.""CurrentCount"", ""CurrentSum"" = CASE WHEN d.""CurrentSum"" IS NULL THEN excluded.""CurrentSum"" ELSE d.""CurrentSum"" + coalesce(excluded.""CurrentSum"", 0) END, ""CurrentMin"" = least(d.""CurrentMin"", excluded.""CurrentMin""), ""CurrentMax"" = greatest(d.""CurrentMax"", excluded.""CurrentMax""),
                ""TemperatureCount"" = d.""TemperatureCount"" + excluded.""TemperatureCount"", ""TemperatureSum"" = CASE WHEN d.""TemperatureSum"" IS NULL THEN excluded.""TemperatureSum"" ELSE d.""TemperatureSum"" + coalesce(excluded.""TemperatureSum"", 0) END, ""TemperatureMin"" = least(d.""TemperatureMin"", excluded.""TemperatureMin""), ""TemperatureMax"" = greatest(d.""TemperatureMax"", excluded.""TemperatureMax""),
                ""VibrationCount"" = d.""VibrationCount"" + excluded.""VibrationCount"", ""VibrationSum"" = CASE WHEN d.""VibrationSum"" IS NULL THEN excluded.""VibrationSum"" ELSE d.""VibrationSum"" + coalesce(excluded.""VibrationSum"", 0) END, ""VibrationMin"" = least(d.""VibrationMin"", excluded.""VibrationMin""), ""VibrationMax"" = greatest(d.""VibrationMax"", excluded.""VibrationMax""),
                ""FirstAt"" = least(d.""FirstAt"", excluded.""FirstAt""), ""LastAt"" = greatest(d.""LastAt"", excluded.""LastAt""), ""UpdatedAt"" = now()
        )
        SELECT count(*)::int AS ""Value"" FROM gone";

    private const string DaysSql = @"
        SELECT ""Day"", bool_or(summarised) AS ""Summarised"", sum(""Messages"")::bigint AS ""Messages"", sum(""ErrorMessages"")::bigint AS ""ErrorMessages"",
            sum(""PowerCount"")::bigint AS ""PowerCount"", sum(""PowerSum"") AS ""PowerSum"", min(""PowerMin"") AS ""PowerMin"", max(""PowerMax"") AS ""PowerMax"", sum(""CurrentCount"")::bigint AS ""CurrentCount"", sum(""CurrentSum"") AS ""CurrentSum"", min(""CurrentMin"") AS ""CurrentMin"", max(""CurrentMax"") AS ""CurrentMax"", sum(""TemperatureCount"")::bigint AS ""TemperatureCount"", sum(""TemperatureSum"") AS ""TemperatureSum"", min(""TemperatureMin"") AS ""TemperatureMin"", max(""TemperatureMax"") AS ""TemperatureMax"", sum(""VibrationCount"")::bigint AS ""VibrationCount"", sum(""VibrationSum"") AS ""VibrationSum"", min(""VibrationMin"") AS ""VibrationMin"", max(""VibrationMax"") AS ""VibrationMax""
        FROM (
            SELECT ""Day"", true AS summarised, ""Messages"", ""ErrorMessages"", ""PowerCount"", ""PowerSum"", ""PowerMin"", ""PowerMax"", ""CurrentCount"", ""CurrentSum"", ""CurrentMin"", ""CurrentMax"", ""TemperatureCount"", ""TemperatureSum"", ""TemperatureMin"", ""TemperatureMax"", ""VibrationCount"", ""VibrationSum"", ""VibrationMin"", ""VibrationMax""
            FROM machine_telemetry_daily
            WHERE ""MachineId"" = {0} AND ""SourceType"" = {1} AND ""Day"" BETWEEN {2} AND {3} AND ({8} = '00000000-0000-0000-0000-000000000000'::uuid OR ""DeviceId"" = {8})
            UNION ALL
            SELECT local_day, false, count(*), count(""ErrorCode""), count(""PowerWatts"") AS ""PowerCount"", sum(""PowerWatts"") AS ""PowerSum"", min(""PowerWatts"") AS ""PowerMin"", max(""PowerWatts"") AS ""PowerMax"", count(""CurrentAmps"") AS ""CurrentCount"", sum(""CurrentAmps"") AS ""CurrentSum"", min(""CurrentAmps"") AS ""CurrentMin"", max(""CurrentAmps"") AS ""CurrentMax"", count(""TemperatureC"") AS ""TemperatureCount"", sum(""TemperatureC"") AS ""TemperatureSum"", min(""TemperatureC"") AS ""TemperatureMin"", max(""TemperatureC"") AS ""TemperatureMax"", count(""VibrationMmS"") AS ""VibrationCount"", sum(""VibrationMmS"") AS ""VibrationSum"", min(""VibrationMmS"") AS ""VibrationMin"", max(""VibrationMmS"") AS ""VibrationMax""
            FROM (SELECT *, (""OccurredAt"" AT TIME ZONE coalesce({6}::jsonb ->> ""FactoryId""::text, {7}))::date AS local_day FROM machine_telemetry
                  WHERE ""MachineId"" = {0} AND ""SourceType"" = {1} AND ""OccurredAt"" >= {4} AND ""OccurredAt"" < {5}
                    AND ({8} = '00000000-0000-0000-0000-000000000000'::uuid OR ""DeviceId"" = {8})) t
            WHERE local_day BETWEEN {2} AND {3}
            GROUP BY local_day
        ) x
        GROUP BY ""Day"" ORDER BY ""Day""";
}

internal sealed record TelemetryDayRow(DateOnly Day, bool Summarised, long Messages, long ErrorMessages,
    long PowerCount, double? PowerSum, double? PowerMin, double? PowerMax,
    long CurrentCount, double? CurrentSum, double? CurrentMin, double? CurrentMax,
    long TemperatureCount, double? TemperatureSum, double? TemperatureMin, double? TemperatureMax,
    long VibrationCount, double? VibrationSum, double? VibrationMin, double? VibrationMax);
