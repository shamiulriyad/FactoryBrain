using BunonBrain.Application.ExcelAi.Skills;
using BunonBrain.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BunonBrain.Infrastructure.ExcelAi;

/// <summary>
/// The factory's analysis rules (excel_ai_rulesets named "analysis"): the newest ACTIVE version, else the defaults.
/// A version whose parameters no longer parse is not used (the defaults apply and say so in every result).
/// </summary>
internal static class ExcelAiRulesets
{
    public static async Task<SkillRuleset> ActiveAsync(BunonBrainDbContext db, Guid factoryId, CancellationToken ct)
    {
        var active = await db.ExcelAiRulesets.AsNoTracking()
            .Where(x => x.FactoryId == factoryId && x.Name == SkillRuleset.Name && x.Status == "ACTIVE").OrderByDescending(x => x.Version).FirstOrDefaultAsync(ct);
        return active is not null && SkillRuleset.FromJson(active.ParamsJson, active.Id, active.Version) is ({ } parsed, null) ? parsed : SkillRuleset.Default;
    }

    /// <summary>The version a run used (whatever its status now), so its results can be worked again the same way; the defaults when it used none.</summary>
    public static async Task<SkillRuleset> OfRunAsync(BunonBrainDbContext db, Guid factoryId, Guid? rulesetId, CancellationToken ct)
    {
        if (rulesetId is null) return SkillRuleset.Default;
        var r = await db.ExcelAiRulesets.AsNoTracking().FirstOrDefaultAsync(x => x.Id == rulesetId && x.FactoryId == factoryId, ct);
        return r is not null && SkillRuleset.FromJson(r.ParamsJson, r.Id, r.Version) is ({ } parsed, null) ? parsed : SkillRuleset.Default;
    }
}
