namespace BunonBrain.Application.Documents;

/// <summary>
/// The 4-point fabric inspection arithmetic of the fabric inspection document (after ASTM D5430, the same
/// formula as <see cref="Fabric.FabricQualityRules"/>): points per 100 square yards = points × 3600 ÷
/// (inspected yards × cuttable width in inches).
/// </summary>
public static class FabricInspection
{
    /// <summary>The usual acceptance limit when the buyer sets none.</summary>
    public const decimal DefaultLimit = 40m;
    /// <summary>The usual minimum share of a lot's rolls to inspect.</summary>
    public const decimal MinSamplePct = 10m;

    public static decimal Limit(decimal? limit) => limit is > 0 ? limit.Value : DefaultLimit;

    public static decimal? Per100(int points, decimal? yards, decimal? widthIn) =>
        yards is > 0 && widthIn is > 0 ? points * 3600m / (yards.Value * widthIn.Value) : null;
}
