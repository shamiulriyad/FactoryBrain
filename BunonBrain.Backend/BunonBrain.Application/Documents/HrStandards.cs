namespace BunonBrain.Application.Documents;

/// <summary>Wage and age checks of the HR letters (garment sector, Bangladesh).</summary>
public static class HrStandards
{
    /// <summary>Lowest monthly gross wage of a garment worker (minimum wage gazette effective December 2023), in BDT. A warning, not a rule: a factory may pay more.</summary>
    public const decimal MinimumGross = 12_500m;
    /// <summary>House rent is at least half of the basic wage in the garment wage structure.</summary>
    public const decimal MinHouseRentShare = 0.5m;
    /// <summary>The longest usual probation, in months.</summary>
    public const int MaxProbationMonths = 6;
    /// <summary>Below this age a person can't be employed; below <see cref="AdultAge"/> they are an adolescent worker.</summary>
    public const int MinimumAge = 14;
    public const int AdultAge = 18;

    public static int AgeOn(DateOnly birth, DateOnly day) =>
        day.Year - birth.Year - (day < birth.AddYears(day.Year - birth.Year) ? 1 : 0);
}
