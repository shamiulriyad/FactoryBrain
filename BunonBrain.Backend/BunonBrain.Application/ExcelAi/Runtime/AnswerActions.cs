using BunonBrain.Application.Access;

namespace BunonBrain.Application.ExcelAi.Runtime;

/// <summary>
/// The actions block the server adds under an answer (section 10): what the person may do with it, from the
/// blocks shown, the tool results behind them and their permissions. The model never writes this block.
/// <list type="bullet">
/// <item><c>export</c>: the answer has a table; needs excel_ai.export.</item>
/// <item><c>apply_draft</c>: an allocation proposal on the factory's own lines; needs excel_ai.apply_draft and the Planning
/// module's own right to create allocations (XL-03). Numbers given in the question can't be applied.</item>
/// <item><c>chart</c>: the answer has a chart (open it full size).</item>
/// <item><c>simulate</c>: an allocation proposal; needs excel_ai.simulate.</item>
/// </list>
/// </summary>
public static class AnswerActions
{
    public const string Export = "export";
    public const string ApplyDraft = "apply_draft";
    public const string Chart = "chart";
    public const string Simulate = "simulate";

    /// <param name="excelPermissions">The caller's Excel AI permissions after the factory's role switches.</param>
    /// <param name="permissions">The caller's own permissions (the target module's rights).</param>
    public static ActionsBlock? For(IReadOnlyList<AnswerBlock> blocks, IEnumerable<ToolEvidence> evidence, IReadOnlySet<string> excelPermissions,
        IReadOnlySet<string> permissions, bool readOnly)
    {
        string? Reason(string p) => excelPermissions.Contains(p) ? null : readOnly ? "excelAi.reason.viewerReadOnly" : "excelAi.reason.noPermission";
        var items = new List<ActionItem>();

        var table = blocks.OfType<TableBlock>().FirstOrDefault();
        if (table is not null)
        {
            var why = Reason(Permissions.ExcelAiExport);
            items.Add(new ActionItem(Export, why is null, why, table.Provenance.FirstOrDefault()));
        }

        // The latest allocation proposal (a simulation's result is one too).
        var plan = evidence.Where(e => e.Table is not null && e.Tool is AgentTools.ProposeAllocation or AgentTools.Simulate)
            .OrderBy(e => Order(e.Id)).LastOrDefault();
        if (plan is not null)
        {
            var why = Reason(Permissions.ExcelAiApplyDraft)
                      ?? (permissions.Contains(Permissions.PlanningAllocationsManage) ? null : "excelAi.reason.noPlanningRight")
                      ?? (plan.Internal is null ? "excelAi.reason.givenNumbers" : null);
            items.Add(new ActionItem(ApplyDraft, why is null, why, plan.Id));
        }

        var chart = blocks.OfType<ChartBlock>().FirstOrDefault();
        if (chart is not null) items.Add(new ActionItem(Chart, true, null, chart.Provenance.FirstOrDefault()));

        if (plan is not null)
        {
            var why = Reason(Permissions.ExcelAiSimulate);
            items.Add(new ActionItem(Simulate, why is null, why, plan.Id));
        }
        return items.Count == 0 ? null : new ActionsBlock(items);
    }

    private static int Order(string id) => id.Length > 1 && int.TryParse(id.AsSpan(1), out var n) ? n : int.MaxValue;
}
