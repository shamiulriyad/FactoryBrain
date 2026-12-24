using BunonBrain.Application.Attendance;

namespace BunonBrain.Application.History;

/// <summary>
/// A range of local calendar days as half-open UTC bounds: from the start of the first day up to, not including,
/// the start of the day after the last one. A missing end leaves that side open, so a list without dates returns
/// its whole history.
/// </summary>
public readonly record struct HistoryWindow(DateTimeOffset? From, DateTimeOffset? Before)
{
    /// <summary>Days are read in <paramref name="timeZoneId"/> (default <see cref="AttendanceRules.DefaultTimeZone"/>).</summary>
    public static HistoryWindow Of(DateOnly? from, DateOnly? to, string? timeZoneId = null)
    {
        var zone = AttendanceRules.ResolveTimeZone(timeZoneId ?? AttendanceRules.DefaultTimeZone)
                   ?? AttendanceRules.ResolveTimeZone(AttendanceRules.DefaultTimeZone)!;
        return new HistoryWindow(
            from is { } f && f > Earliest ? AttendanceCalculator.ToUtc(f, TimeOnly.MinValue, zone) : null,
            to is { } t && t < Latest ? AttendanceCalculator.ToUtc(t.AddDays(1), TimeOnly.MinValue, zone) : null);
    }

    /// <summary>For columns kept as <see cref="DateTime"/> in UTC.</summary>
    public DateTime? FromUtc => From?.UtcDateTime;
    public DateTime? BeforeUtc => Before?.UtcDateTime;

    // Beyond these a bound can't exclude anything (and the conversion to UTC would leave the calendar).
    private static readonly DateOnly Earliest = new(1900, 1, 1);
    private static readonly DateOnly Latest = new(9000, 1, 1);
}
