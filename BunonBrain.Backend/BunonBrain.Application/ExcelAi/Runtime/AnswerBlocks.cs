using System.Text.Json.Serialization;
using BunonBrain.Application.ExcelAi.Catalog;

namespace BunonBrain.Application.ExcelAi.Runtime;

// The structured response contract (build prompt section 10). The assistant's
// answer is a list of typed blocks. The model writes words and points at tool
// results; tables, charts, sources and totals are filled in by the server from
// those results, so no figure in a table or chart can come from the model (XL-02).

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(SummaryBlock), BlockTypes.Summary)]
[JsonDerivedType(typeof(TableBlock), BlockTypes.Table)]
[JsonDerivedType(typeof(ChartBlock), BlockTypes.Chart)]
[JsonDerivedType(typeof(DecisionBlock), BlockTypes.Decision)]
[JsonDerivedType(typeof(WarningsBlock), BlockTypes.Warnings)]
[JsonDerivedType(typeof(ClarificationBlock), BlockTypes.Clarification)]
[JsonDerivedType(typeof(SourcesBlock), BlockTypes.Sources)]
[JsonDerivedType(typeof(ActionsBlock), BlockTypes.Actions)]
public abstract record AnswerBlock;

public static class BlockTypes
{
    public const string Summary = "summary";
    public const string Table = "table";
    public const string Chart = "chart";
    public const string Decision = "decision";
    public const string Warnings = "warnings";
    public const string Clarification = "clarification";
    public const string Sources = "sources";
    public const string Actions = "actions";

    /// <summary>Blocks the model may write (sources and actions come from the server).</summary>
    public static readonly IReadOnlyList<string> FromModel = new[] { Summary, Table, Chart, Decision, Warnings, Clarification };
}

/// <param name="Confidence"><c>high</c>, <c>medium</c> or <c>low</c>.</param>
/// <param name="DataQuality"><c>ok</c> or <c>warnings</c> (set by the server when any result used has a data-quality note).</param>
public sealed record SummaryBlock(string Text, string Confidence, string DataQuality) : AnswerBlock;

/// <param name="Role"><c>group</c>, <c>metric</c> or <c>column</c>.</param>
public sealed record TableColumn(string Key, string Label, string Type, string? Unit, string Role);

public sealed record BlockPeriod(DateOnly From, DateOnly To);

/// <summary>
/// A table copied from one tool result. <see cref="TotalRows"/>: rows of the result before any cut;
/// <see cref="Truncated"/>: fewer rows are shown than exist. <see cref="Totals"/> cover every matched row.
/// </summary>
public sealed record TableBlock(
    string Title, IReadOnlyList<TableColumn> Columns, IReadOnlyList<object?[]> Rows, object?[]? Totals,
    int TotalRows, bool Truncated, int HiddenGroups, IReadOnlyList<string> Notes, BlockPeriod? Period, string SourceLabel,
    IReadOnlyList<string> Provenance) : AnswerBlock;

public sealed record ChartSeries(string Key, string Label, string? Unit, IReadOnlyList<decimal?> Values);

/// <param name="Kind"><c>bar</c>, <c>line</c>, <c>stacked</c> or <c>pie</c>.</param>
public sealed record ChartBlock(
    string Kind, string Title, string XKey, string XLabel, IReadOnlyList<string> Categories, IReadOnlyList<ChartSeries> Series,
    IReadOnlyList<string> Provenance) : AnswerBlock;

/// <param name="NeedsApprovalFrom">Role ids of the people who would have to approve acting on it.</param>
public sealed record DecisionBlock(
    string Recommendation, IReadOnlyList<string> Rationale, IReadOnlyList<string> Alternatives, IReadOnlyList<string> Risks,
    IReadOnlyList<string> Assumptions, IReadOnlyList<string> NeedsApprovalFrom, IReadOnlyList<string> Provenance) : AnswerBlock;

/// <summary>A warning: the model's own words (<see cref="Text"/>), or a server notice (<see cref="Code"/>, i18n <c>excelAi.notice.&lt;code&gt;</c>).</summary>
public sealed record WarningItem(string? Text, string? Code = null, IReadOnlyDictionary<string, string>? Params = null);

public sealed record WarningsBlock(IReadOnlyList<WarningItem> Items) : AnswerBlock;

public sealed record ClarificationBlock(string Question, IReadOnlyList<string> Options) : AnswerBlock;

/// <param name="QueryHash">Same request on the same data → same rows (see the catalog).</param>
public sealed record InternalSourceRef(string SourceId, string Title, DateTimeOffset? AsOf, DateOnly From, DateOnly To, string Scope, string? DataSource, string QueryHash);

public sealed record ExternalSourceRef(Guid DatasetId, string File, string Sheet);

public sealed record SourcesBlock(IReadOnlyList<InternalSourceRef> Internal, IReadOnlyList<ExternalSourceRef> External) : AnswerBlock;

/// <summary>An action under the answer (section 10). Only actions the person may take are enabled; the others say why not.</summary>
/// <param name="Id"><c>export</c>, <c>apply_draft</c>, <c>chart</c> or <c>simulate</c>.</param>
/// <param name="DisabledReason">i18n key, null when enabled.</param>
/// <param name="Target">The tool result the action works on (<c>t2</c>), when it has one.</param>
public sealed record ActionItem(string Id, bool Enabled, string? DisabledReason, string? Target);

public sealed record ActionsBlock(IReadOnlyList<ActionItem> Items) : AnswerBlock;

/// <summary>
/// A tool result the answer may cite (<see cref="Id"/> = <c>t1</c>, <c>t2</c>…). <see cref="Table"/> is the result as stored
/// in the run trace; tables and charts are filled from it, and every number the model writes must be found in one.
/// </summary>
public sealed record ToolEvidence(string Id, string Tool, ToolTable? Table, InternalSourceRef? Internal, ExternalSourceRef? External, IReadOnlyList<string> QualityNotes,
    IReadOnlyList<InternalSourceRef>? MoreInternal = null, IReadOnlyList<ExternalSourceRef>? MoreExternal = null)
{
    /// <summary>Every source the result read (a reconciliation reads two).</summary>
    public IEnumerable<InternalSourceRef> AllInternal => (Internal is null ? Enumerable.Empty<InternalSourceRef>() : new[] { Internal }).Concat(MoreInternal ?? Array.Empty<InternalSourceRef>());
    public IEnumerable<ExternalSourceRef> AllExternal => (External is null ? Enumerable.Empty<ExternalSourceRef>() : new[] { External }).Concat(MoreExternal ?? Array.Empty<ExternalSourceRef>());
}

/// <param name="Columns">As the query engine names them.</param>
/// <param name="TotalRows">Result rows before any cut (groups, or matched rows without grouping).</param>
/// <param name="Truncated">Fewer rows are kept than exist (the query's limit, or the trace's cap).</param>
public sealed record ToolTable(
    IReadOnlyList<QueryColumn> Columns, IReadOnlyList<object?[]> Rows, object?[]? Totals, int TotalRows, bool Truncated,
    int HiddenGroups, IReadOnlyList<string> Notes, BlockPeriod? Period, string SourceLabel);

/// <summary>A problem with the model's answer, fed back to it once (then the server answers "could not verify").</summary>
public sealed record BlockError(string Code, string Message);

/// <summary>What the assistant's message stores: the blocks, plus what produced them (shown in the answer's footer).</summary>
public sealed record AnswerContent(
    Guid RunId, string Language, IReadOnlyList<AnswerBlock> Blocks, bool AiGenerated, string? ModelProvider, string? ModelName,
    string PromptVersion, string? Ruleset, DateTimeOffset? DataAsOf, bool Verified);
