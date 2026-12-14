using BunonBrain.Application.ExcelAi.Catalog;

namespace BunonBrain.Application.Dtos.ExcelAi;

// Wire contracts for the data catalog: GET /api/excel-ai/catalog,
// GET /api/excel-ai/catalog/{source} and POST /api/excel-ai/catalog/query.
// Dates are factory-local yyyy-MM-dd; instants are UTC.

/// <summary>
/// A source the caller may query. <c>LastUpdated</c>: when its data (in the caller's scope) last changed;
/// null = no data yet. <c>DateColumn</c>: what the period applies to; null = the period selects movements.
/// </summary>
public sealed record ExcelAiSourceDto(
    string Id, string Title, string Description, string Grain, string Sensitivity, string Scope, DateTimeOffset? LastUpdated,
    string? DateColumn, int DefaultPastDays, int DefaultFutureDays, int MaxFutureDays, int MaxPeriodDays, int DefaultLimit, bool PersonLevel, bool UsesDataSource);

/// <summary>GET /api/excel-ai/catalog: only the sources the caller may query, after the factory's role switches (empty without excel_ai.query_internal).</summary>
public sealed record ExcelAiCatalogDto(Guid FactoryId, string FactoryName, string TimeZone, DateOnly Today, IReadOnlyList<ExcelAiSourceDto> Sources, DateTimeOffset CheckedAt);

public sealed record ExcelAiColumnDto(string Name, string Type, string Description, bool Measure, string? Unit, bool Personal);

public sealed record ExcelAiRatioDto(string Name, string Description, string Unit, IReadOnlyList<string> NotGroupableBy);

/// <summary>GET /api/excel-ai/catalog/{source}: allow-listed columns, ratios and fixed definitions. <c>MinGroup</c>: null = no small-group hiding.</summary>
public sealed record ExcelAiSourceDetailDto(
    ExcelAiSourceDto Source, IReadOnlyList<ExcelAiColumnDto> Columns, IReadOnlyList<ExcelAiRatioDto> Ratios, IReadOnlyList<string> Definitions, string? MinGroup);

/// <summary>
/// POST /api/excel-ai/catalog/query. <c>From</c>/<c>To</c> null = the source's default period.
/// <c>DataSource</c>: REAL (default) or SIMULATED, for sources that have both; ignored otherwise.
/// <c>SessionId</c>: the caller's own session to keep a snapshot in (XL-14); null = no snapshot.
/// </summary>
public sealed record ExcelAiQueryRequest(
    string Source,
    Guid? FactoryId = null,
    DateOnly? From = null,
    DateOnly? To = null,
    string? DataSource = null,
    IReadOnlyList<QueryMetric>? Metrics = null,
    IReadOnlyList<string>? GroupBy = null,
    IReadOnlyList<QueryFilter>? Filters = null,
    IReadOnlyList<QuerySort>? Sort = null,
    int? Limit = null,
    Guid? SessionId = null);

/// <summary>
/// A catalog query's answer. Rows follow <c>Columns</c>; <c>Totals</c> (null without grouping, or when hidden) cover every matched row.
/// <c>AsOf</c>: when the newest record behind the result was written (null = no data). <c>SourceCapped</c>: the read stopped early, the result is incomplete.
/// <c>QueryHash</c>: SHA-256 of the normalised request; the same request on the same data gives the same rows. <c>SnapshotId</c>: the stored snapshot, when a session was given.
/// </summary>
public sealed record ExcelAiQueryResultDto(
    string Source, Guid FactoryId, string FactoryName, string Scope, DateOnly From, DateOnly To, string TimeZone, string? DataSource,
    DateTimeOffset? AsOf, DateTimeOffset ReadAt,
    IReadOnlyList<QueryColumn> Columns, IReadOnlyList<object?[]> Rows, object?[]? Totals,
    int InputRows, int MatchedRows, int GroupCount, int HiddenGroups, bool Truncated, bool SourceCapped,
    IReadOnlyList<string> Definitions, IReadOnlyList<string> Notes, string QueryHash, Guid? SnapshotId);
