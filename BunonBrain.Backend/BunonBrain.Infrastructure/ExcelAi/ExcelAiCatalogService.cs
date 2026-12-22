using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BunonBrain.Application.Abstractions.Interfaces;
using BunonBrain.Application.Access;
using BunonBrain.Application.Dtos.Access;
using BunonBrain.Application.Dtos.ExcelAi;
using BunonBrain.Application.ExcelAi.Catalog;
using BunonBrain.Application.Iot;
using BunonBrain.Domain.Entities;
using BunonBrain.Infrastructure.ExcelAi.Catalog;
using BunonBrain.Infrastructure.Persistence;
using BunonBrain.Infrastructure.Planning;
using Microsoft.EntityFrameworkCore;

namespace BunonBrain.Infrastructure.ExcelAi;

/// <summary>
/// The Excel AI data catalog. Every call runs as the caller: their factory (404
/// outside it), the factory's Excel AI role switches, the source's own module
/// permissions and, for line-scoped people, their lines only. Queries are
/// validated against the catalog before any data is read; the model can't name
/// a table, a column or a scope the catalog doesn't list (XL-13).
/// </summary>
public sealed class ExcelAiCatalogService : IExcelAiCatalogService
{
    public const string SnapshotOrigin = "INTERNAL_SNAPSHOT";
    /// <summary>The oldest day a query may reach back to.</summary>
    public const int MaxHistoryDays = 3 * 366;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly BunonBrainDbContext _db;
    private readonly ReadLanes? _lanes;

    /// <param name="lanes">Optional: when given, the catalog asks each source for its last update side by side,
    /// each on its own context (the same queries, so the same answers).</param>
    public ExcelAiCatalogService(BunonBrainDbContext db, ReadLanes? lanes = null) { _db = db; _lanes = lanes; }

    // ── Catalog ─────────────────────────────────────────────────────────────

    public async Task<AccessResult<ExcelAiCatalogDto>> CatalogAsync(AccessContext caller, Guid? factoryId, CancellationToken ct)
    {
        var open = await ExcelAiAccess.OpenAsync(_db, caller, factoryId, ct);
        if (open.Error is not null) return open.Error.As<ExcelAiCatalogDto>();
        var factory = open.Factory!;
        var clock = await FactoryClock.LoadAsync(_db, factory.Id, ct);
        var now = DateTimeOffset.UtcNow;
        var list = DataCatalog.For(caller.Permissions, open.Permissions!).ToList();
        var today = clock.Today(now);
        Task<DateTimeOffset?> Fresh(BunonBrainDbContext db, CatalogSource s) =>
            SourceReaders.All[s.Id].FreshnessAsync(new SourceReadContext(db, caller, factory, today, today, clock, now, IotSourceTypes.Real), ct);
        var fresh = new DateTimeOffset?[list.Count];
        if (_lanes is null || list.Count < 2)
        {
            for (var i = 0; i < list.Count; i++) fresh[i] = await Fresh(_db, list[i]);
        }
        else
        {
            // The first source on the request's context, each other on a lane of its own.
            var tasks = list.Select((s, i) => i == 0 ? Fresh(_db, s) : _lanes.RunAsync(db => Fresh(db, s), ct)).ToList();
            await Task.WhenAll(tasks);
            for (var i = 0; i < list.Count; i++) fresh[i] = tasks[i].Result;
        }
        var sources = list.Select((s, i) => ToDto(s, fresh[i])).ToList();
        return AccessResult<ExcelAiCatalogDto>.Ok(new ExcelAiCatalogDto(factory.Id, factory.Name, clock.ZoneId, clock.Today(now), sources, now));
    }

    public async Task<AccessResult<ExcelAiSourceDetailDto>> DescribeAsync(AccessContext caller, string sourceId, Guid? factoryId, CancellationToken ct)
    {
        var open = await ExcelAiAccess.OpenAsync(_db, caller, factoryId, ct);
        if (open.Error is not null) return open.Error.As<ExcelAiSourceDetailDto>();
        var (s, refusal) = Allowed(caller, open.Permissions!, sourceId);
        if (refusal is not null) return refusal.As<ExcelAiSourceDetailDto>();
        var clock = await FactoryClock.LoadAsync(_db, open.Factory!.Id, ct);
        var now = DateTimeOffset.UtcNow;
        var fresh = await SourceReaders.All[s!.Id].FreshnessAsync(Context(caller, open.Factory, clock, now, clock.Today(now), clock.Today(now), IotSourceTypes.Real), ct);
        return AccessResult<ExcelAiSourceDetailDto>.Ok(new ExcelAiSourceDetailDto(ToDto(s, fresh),
            s.VisibleColumns.Select(c => new ExcelAiColumnDto(c.Name, c.Type, c.Description, c.Measure, c.Unit, c.Personal)).ToList(),
            s.Ratios.Select(r => new ExcelAiRatioDto(r.Name, r.Description, r.Unit, r.InvalidGroupBy ?? Array.Empty<string>())).ToList(),
            s.Definitions, s.MinGroup is { } m ? $"Groups covering fewer than {m.Min} {m.What} are hidden." : null));
    }

    // ── Query ───────────────────────────────────────────────────────────────

    public async Task<AccessResult<ExcelAiQueryResultDto>> QueryAsync(AccessContext caller, ExcelAiQueryRequest request, string? traceId, CancellationToken ct)
    {
        if (request is null || string.IsNullOrWhiteSpace(request.Source)) return AccessResult<ExcelAiQueryResultDto>.Invalid("source_required", "Name the data source.");
        var open = await ExcelAiAccess.OpenAsync(_db, caller, request.FactoryId, ct);
        if (open.Error is not null) return open.Error.As<ExcelAiQueryResultDto>();
        var (s, refusal) = Allowed(caller, open.Permissions!, request.Source);
        if (refusal is not null) return refusal.As<ExcelAiQueryResultDto>();
        var source = s!;
        var factory = open.Factory!;

        // Data source: REAL or SIMULATED never mix (only for sources that have both).
        string dataSource = IotSourceTypes.Real;
        if (source.UsesDataSource && request.DataSource is not null)
        {
            var parsed = IotSourceTypes.Parse(request.DataSource);
            if (parsed is null) return AccessResult<ExcelAiQueryResultDto>.Invalid("data_source_invalid", "dataSource must be REAL or SIMULATED.");
            dataSource = parsed;
        }

        // Period in factory time, inside the source's limits.
        var clock = await FactoryClock.LoadAsync(_db, factory.Id, ct);
        var now = DateTimeOffset.UtcNow;
        var today = clock.Today(now);
        var to = request.To ?? today.AddDays(source.DefaultFutureDays);
        var from = request.From ?? (request.To is { } t ? t.AddDays(-(source.PastDays - 1)) : today.AddDays(-(source.PastDays - 1)));
        if (to < from) return AccessResult<ExcelAiQueryResultDto>.Invalid("invalid_period", "The end date can't be before the start date.");
        if (to > today.AddDays(source.FutureDays))
            return AccessResult<ExcelAiQueryResultDto>.Invalid("period_in_future",
                source.FutureDays == 0 ? $"{source.Id} has no data after today ({today:yyyy-MM-dd})." : $"{source.Id} reaches at most {source.FutureDays} days ahead ({today.AddDays(source.FutureDays):yyyy-MM-dd}).");
        if (to.DayNumber - from.DayNumber + 1 > source.MaxPeriodDays)
            return AccessResult<ExcelAiQueryResultDto>.Invalid("period_too_long", $"{source.Id} covers at most {source.MaxPeriodDays} days per query.");
        if (from < today.AddDays(-MaxHistoryDays)) return AccessResult<ExcelAiQueryResultDto>.Invalid("period_too_old", "Choose a period within the last three years.");

        // The query itself, against the catalog (no data read yet).
        var query = new InternalQuery(request.Metrics, request.GroupBy, request.Filters, request.Sort, request.Limit);
        var errors = QueryEngine.Validate(source, query);
        if (errors.Count > 0) return AccessResult<ExcelAiQueryResultDto>.Invalid(errors[0].Code, string.Join(" ", errors.Select(e => e.Message)));

        // The session to keep a snapshot in: the caller's own, active, in this factory.
        ExcelAiSession? session = null;
        if (request.SessionId is { } sid)
        {
            session = await _db.ExcelAiSessions.FirstOrDefaultAsync(x => x.Id == sid && x.Status == "ACTIVE" && x.FactoryId == factory.Id && x.UserId == caller.UserId, ct);
            if (session is null) return AccessResult<ExcelAiQueryResultDto>.NotFound("session_not_found", "Session not found.");
        }

        var ctx = Context(caller, factory, clock, now, from, to, dataSource);
        var read = await SourceReaders.All[source.Id].ReadAsync(ctx, ct);
        var table = QueryEngine.Run(source, read.Rows, query);
        var scope = caller.IsLineScoped ? $"{factory.Name} · your lines ({string.Join(", ", caller.LineIds.OrderBy(x => x, StringComparer.Ordinal))})" : factory.Name;
        var hash = Hash(new { source = source.Id, factoryId = factory.Id, from, to, dataSource = source.UsesDataSource ? dataSource : null, query });
        var notes = read.Notes.Concat(table.Notes).ToList();
        if (table.Truncated) notes.Add($"Showing {table.Rows.Count} of {table.GroupCount} rows: add filters, group further or raise the limit (max {DataCatalog.HardMaxRows}).");

        var result = new ExcelAiQueryResultDto(source.Id, factory.Id, factory.Name, scope, from, to, clock.ZoneId, source.UsesDataSource ? dataSource : null,
            read.AsOf, now, table.Columns, table.Rows, table.Totals, table.InputRows, table.MatchedRows, table.GroupCount, table.HiddenGroups, table.Truncated, read.Capped,
            source.Definitions, notes, hash, null);

        if (session is not null)
        {
            // XL-14: later steps (joins with uploaded sheets, charts, exports) reuse exactly these numbers.
            var snapshot = JsonSerializer.Serialize(new { query = request with { SessionId = null, FactoryId = factory.Id, From = from, To = to }, result }, Json);
            var bytes = Encoding.UTF8.GetBytes(snapshot);
            var dataset = new ExcelAiDataset
            {
                SessionId = session.Id, FactoryId = factory.Id, OwnerUserId = caller.UserId, Origin = SnapshotOrigin,
                FileName = Clip($"{source.Title} {from:yyyy-MM-dd}–{to:yyyy-MM-dd}", 255), FileHash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(),
                SizeBytes = bytes.LongLength, Status = "READY", SnapshotJson = snapshot, CreatedAt = now,
                ExpiresAt = now.AddDays(open.Settings!.Limits.RetentionDays),
            };
            _db.ExcelAiDatasets.Add(dataset);
            session.LastActiveAt = now;
            await _db.SaveChangesAsync(ct);
            result = result with { SnapshotId = dataset.Id };
        }
        return AccessResult<ExcelAiQueryResultDto>.Ok(result);
    }

    // ── Helpers ─────────────────────────────────────────────────────────────

    /// <summary>The source, if the caller may query it here (query_internal after role switches + the source's module permissions).</summary>
    private static (CatalogSource? Source, ExcelAiProblem? Error) Allowed(AccessContext caller, IReadOnlySet<string> excelAi, string sourceId)
    {
        if (!excelAi.Contains(Permissions.ExcelAiQueryInternal))
            return (null, new ExcelAiProblem(AccessOutcome.Forbidden, "permission_denied", "Your role can't read factory data in Excel AI."));
        var s = DataCatalog.Find(sourceId);
        if (s is null) return (null, new ExcelAiProblem(AccessOutcome.NotFound, "source_not_found", "No such data source."));
        if (!DataCatalog.Allowed(s, caller.Permissions))
            return (null, new ExcelAiProblem(AccessOutcome.Forbidden, "source_not_allowed", "Your role can't read this data source."));
        return (s, null);
    }

    private SourceReadContext Context(AccessContext caller, Factory factory, FactoryClock clock, DateTimeOffset now, DateOnly from, DateOnly to, string dataSource) =>
        new(_db, caller, factory, from, to, clock, now, dataSource);

    private static ExcelAiSourceDto ToDto(CatalogSource s, DateTimeOffset? lastUpdated) => new(s.Id, s.Title, s.Description, s.Grain, s.Sensitivity, s.Scope, lastUpdated,
        s.DateColumn, s.PastDays, s.DefaultFutureDays, s.FutureDays, s.MaxPeriodDays, s.DefaultLimit, s.PersonLevel, s.UsesDataSource);

    private static string Hash(object value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(value, Json)))).ToLowerInvariant();

    private static string Clip(string s, int max) => s.Length <= max ? s : s[..max];
}
