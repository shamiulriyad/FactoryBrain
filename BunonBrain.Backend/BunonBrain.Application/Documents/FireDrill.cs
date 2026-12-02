namespace BunonBrain.Application.Documents;

/// <summary>Fire drill thresholds: the evacuation target and the longest interval between drills.</summary>
public static class FireDrill
{
    /// <summary>Evacuation target in minutes when the drill record sets none.</summary>
    public const decimal DefaultTargetMinutes = 3m;
    /// <summary>The longest interval between two drills before it is flagged.</summary>
    public const int MaxIntervalMonths = 6;

    public static decimal Target(decimal? minutes) => minutes is > 0 ? minutes.Value : DefaultTargetMinutes;
}
