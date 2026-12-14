using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using BunonBrain.Application.Abstractions.Interfaces;
using BunonBrain.Application.Access;
using BunonBrain.Application.Dtos.Access;
using BunonBrain.Application.Dtos.ExcelAi;
using BunonBrain.Application.ExcelAi.Catalog;
using BunonBrain.Application.ExcelAi.Runtime;
using BunonBrain.Application.ExcelAi.Upload;
using BunonBrain.Domain.Entities;
using BunonBrain.Infrastructure.ExcelAi.Upload;
using BunonBrain.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BunonBrain.Infrastructure.ExcelAi.Runtime;

/// <summary>
/// Runs the assistant's tools as the person who asked (XL-03): internal data through the
/// catalog service (their factory, lines and module permissions; snapshots kept in the
/// session, XL-14), uploaded sheets of this session only, through the same query engine.
/// Every tool is read-only. Results are stored as <see cref="EvidenceCodec"/> JSON.
/// </summary>
internal sealed partial class ExcelAiToolbox
{
    public const string Redacted = "[redacted]";

    /// <param name="Status"><c>ok</c>, <c>error</c> (bad arguments or no data; the model may try again) or <c>denied</c> (not allowed).</param>
    public sealed record Outcome(string Status, JsonObject Stored, JsonObject RedactedArgs, string? Error, ExcelAiStepLabel Label);

    private readonly BunonBrainDbContext _db;
    private readonly IExcelAiCatalogService _catalog;
    private readonly IExcelAiFileStore _store;
    private readonly AccessContext _caller;
    private readonly ExcelAiSession _session;
    private readonly Dictionary<Guid, IReadOnlyList<ParsedSheet>> _parsed = new();

    public ExcelAiToolbox(BunonBrainDbContext db, IExcelAiCatalogService catalog, IExcelAiFileStore store, AccessContext caller, ExcelAiSession session)
    {
        _db = db; _catalog = catalog; _store = store; _caller = caller; _session = session;
    }

    /// <summary>Runs one tool call; <paramref name="id"/> (t1, t2…) is how later skills of the run refer to its result.</summary>
    /// <summary>Successful results of this run by tool and arguments: asking the same thing again reuses the first answer.</summary>
    private readonly Dictionary<string, Outcome> _cache = new(StringComparer.Ordinal);

    /// <summary>Times this run reused an earlier identical result.</summary>
    public int CacheHits { get; private set; }

    public async Task<Outcome> RunAsync(ToolCall call, string id, CancellationToken ct)
    {
        var key = call.Tool + "\u001f" + call.Args.ToJsonString();
        if (_cache.TryGetValue(key, out var cached))
        {
            CacheHits++;
            _results[id] = (call.Tool, cached.Stored);
            return cached;
        }
        var outcome = await DispatchAsync(call, ct);
        if (outcome.Status == "ok")
        {
            _results[id] = (call.Tool, outcome.Stored);
            _cache[key] = outcome;
        }
        return outcome;
    }

    private async Task<Outcome> DispatchAsync(ToolCall call, CancellationToken ct)
    {
        var label = new ExcelAiStepLabel(call.Tool, new Dictionary<string, string>());
        if (!AgentTools.Known(call.Tool))
            return Fail("error", call.Args, label, $"There is no tool '{call.Tool}'. Tools: {string.Join(", ", AgentTools.All.Select(t => t.Name))}.");
        if (SkillTools.Contains(call.Tool)) return await SkillAsync(call, label, ct);
        var (args, argError) = AgentProtocol.ReadArgs(call.Args);
        if (args is null) return Fail("error", call.Args, label, argError!);

        return call.Tool switch
        {
            AgentTools.ListDataSources => await ListSourcesAsync(call.Args, label, ct),
            AgentTools.DescribeSource => await DescribeSourceAsync(call.Args, args, label, ct),
            AgentTools.QueryInternal => await QueryInternalAsync(call.Args, args, label, ct),
            AgentTools.ListDatasets => await ListDatasetsAsync(call.Args, label, ct),
            AgentTools.DescribeDataset => await DescribeDatasetAsync(call.Args, args, label, ct),
            _ => await QueryDatasetAsync(call.Args, args, label, ct),
        };
    }

    // ── Internal data (the catalog) ─────────────────────────────────────────

    private async Task<Outcome> ListSourcesAsync(JsonObject raw, ExcelAiStepLabel label, CancellationToken ct)
    {
        var r = await _catalog.CatalogAsync(_caller, _session.FactoryId, ct);
        if (r.Outcome != AccessOutcome.Ok) return Refused(r.Outcome, r.Code, r.Message, raw, label);
        var list = new JsonArray(r.Value!.Sources.Select(s => (JsonNode)new JsonObject
        {
            ["id"] = s.Id, ["title"] = s.Title, ["description"] = s.Description, ["grain"] = s.Grain,
            ["dateColumn"] = s.DateColumn, ["defaultPastDays"] = s.DefaultPastDays, ["defaultFutureDays"] = s.DefaultFutureDays,
            ["maxFutureDays"] = s.MaxFutureDays, ["maxPeriodDays"] = s.MaxPeriodDays, ["lastUpdated"] = s.LastUpdated?.ToString("o", CultureInfo.InvariantCulture),
            ["personLevel"] = s.PersonLevel, ["realOrSimulated"] = s.UsesDataSource,
        }).ToArray());
        return Ok(EvidenceCodec.Info(new JsonObject { ["today"] = r.Value.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), ["sources"] = list }), raw, label);
    }

    private async Task<Outcome> DescribeSourceAsync(JsonObject raw, ToolArgs a, ExcelAiStepLabel label, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(a.Source)) return Fail("error", raw, label, "Give \"source\": a source id from list_data_sources.");
        label = Label(label, ("source", a.Source));
        var r = await _catalog.DescribeAsync(_caller, a.Source.Trim(), _session.FactoryId, ct);
        if (r.Outcome != AccessOutcome.Ok) return Refused(r.Outcome, r.Code, r.Message, raw, label);
        var d = r.Value!;
        label = Label(label, ("source", d.Source.Title));
        var info = new JsonObject
        {
            ["id"] = d.Source.Id, ["title"] = d.Source.Title, ["grain"] = d.Source.Grain, ["scope"] = d.Source.Scope,
            ["columns"] = new JsonArray(d.Columns.Select(c => (JsonNode)new JsonObject
            {
                ["name"] = c.Name, ["type"] = c.Type, ["unit"] = c.Unit, ["measure"] = c.Measure, ["description"] = c.Description,
                ["personal"] = c.Personal ? true : null,
            }).ToArray()),
            ["ratios"] = new JsonArray(d.Ratios.Select(x => (JsonNode)new JsonObject
            {
                ["name"] = x.Name, ["description"] = x.Description, ["unit"] = x.Unit,
                ["notGroupableBy"] = new JsonArray(x.NotGroupableBy.Select(g => (JsonNode)JsonValue.Create(g)!).ToArray()),
            }).ToArray()),
            ["definitions"] = new JsonArray(d.Definitions.Select(x => (JsonNode)JsonValue.Create(x)!).ToArray()),
            ["smallGroupsHidden"] = d.MinGroup,
        };
        return Ok(EvidenceCodec.Info(info), raw, label);
    }

    private async Task<Outcome> QueryInternalAsync(JsonObject raw, ToolArgs a, ExcelAiStepLabel label, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(a.Source)) return Fail("error", raw, label, "Give \"source\": a source id from list_data_sources.");
        var source = DataCatalog.Find(a.Source.Trim());
        label = Label(label, ("source", source?.Title ?? a.Source));
        var redacted = Redact(raw, source?.Columns.Where(c => c.Personal).Select(c => c.Name));
        var r = await _catalog.QueryAsync(_caller, new ExcelAiQueryRequest(a.Source.Trim(), _session.FactoryId, a.From, a.To, a.DataSource,
            a.Metrics, a.GroupBy, a.Filters, a.Sort, a.Limit, _session.Id), null, ct);
        if (r.Outcome != AccessOutcome.Ok) return Refused(r.Outcome, r.Code, r.Message, redacted, label);
        var q = r.Value!;
        var period = new BlockPeriod(q.From, q.To);
        var table = new ToolTable(q.Columns, q.Rows, q.Totals, q.GroupCount, q.Truncated, q.HiddenGroups, q.Notes, period,
            $"{source!.Title} · {Iso(q.From)} – {Iso(q.To)}");
        var internalRef = new InternalSourceRef(q.Source, source.Title, q.AsOf, q.From, q.To, q.Scope, q.DataSource, q.QueryHash);
        var quality = new List<string>();
        if (q.SourceCapped) quality.Add("The source read stopped early; the result is incomplete.");
        if (q.AsOf is null) quality.Add("No data was found for this period.");
        var extra = new JsonObject
        {
            ["source"] = q.Source, ["scope"] = q.Scope, ["asOf"] = q.AsOf?.ToString("o", CultureInfo.InvariantCulture), ["timeZone"] = q.TimeZone,
            ["dataSource"] = q.DataSource, ["definitions"] = new JsonArray(q.Definitions.Select(x => (JsonNode)JsonValue.Create(x)!).ToArray()),
            ["snapshotId"] = q.SnapshotId?.ToString(),
        };
        return Ok(EvidenceCodec.Table(table, source.Columns.Where(c => c.Personal).Select(c => c.Name), internalRef, null, quality, extra), redacted, label);
    }

    // ── Uploaded sheets of this session ─────────────────────────────────────

    private async Task<List<ExcelAiDataset>> SessionFilesAsync(CancellationToken ct) =>
        await _db.ExcelAiDatasets.AsNoTracking()
            .Where(d => d.SessionId == _session.Id && d.Origin == ExcelAiUploadService.External && d.DeletedAt == null
                        && (d.Status == "READY" || d.Status == "MAPPING_NEEDED"))
            .OrderBy(d => d.CreatedAt).ToListAsync(ct);

    private async Task<Outcome> ListDatasetsAsync(JsonObject raw, ExcelAiStepLabel label, CancellationToken ct)
    {
        var files = new JsonArray();
        foreach (var d in await SessionFilesAsync(ct)) files.Add(DatasetSummary(d));
        return Ok(EvidenceCodec.Info(new JsonObject { ["files"] = files }), raw, label);
    }

    /// <summary>A file as listed to the model (also sent with every step, see the runtime).</summary>
    internal static JsonObject DatasetSummary(ExcelAiDataset d)
    {
        var profile = ExcelAiUploadService.ReadProfile(d);
        var mapping = ExcelAiUploadService.ReadMapping(d);
        var sheets = new JsonArray();
        foreach (var sp in profile?.Sheets ?? Array.Empty<SheetProfile>())
        {
            var m = mapping.Sheets.FirstOrDefault(x => x.Sheet == sp.Sheet);
            sheets.Add(new JsonObject
            {
                ["sheet"] = sp.Sheet, ["rows"] = sp.Rows, ["columnsConfirmed"] = m is not null,
                ["quality"] = m?.Quality.Status,
                ["columns"] = new JsonArray(sp.Columns.Select(c =>
                {
                    var concept = m is not null && m.Columns.TryGetValue(c.Name, out var k) ? k : null;
                    return (JsonNode)new JsonObject
                    {
                        ["header"] = c.Name, ["name"] = concept ?? c.Name, ["type"] = c.Type, ["unit"] = c.Unit, ["meaning"] = concept,
                        ["personal"] = DatasetSource.LooksPersonal(c.Name, c.Type, concept) ? true : null,
                    };
                }).ToArray()),
            });
        }
        return new JsonObject { ["dataset"] = d.Id.ToString(), ["file"] = d.FileName, ["status"] = d.Status, ["sheets"] = sheets };
    }

    private async Task<(ExcelAiDataset? Dataset, SheetProfile? Sheet, Outcome? Error)> FindSheetAsync(JsonObject raw, ToolArgs a, ExcelAiStepLabel label, CancellationToken ct)
    {
        if (!Guid.TryParse(a.Dataset, out var id)) return (null, null, Fail("error", raw, label, "Give \"dataset\": an id from list_datasets."));
        var d = (await SessionFilesAsync(ct)).FirstOrDefault(x => x.Id == id);
        // Only this session's files: an id from elsewhere is treated as unknown (no hint that it exists).
        if (d is null) return (null, null, Fail("denied", raw, label, "No such file in this analysis."));
        var profile = ExcelAiUploadService.ReadProfile(d);
        var sheet = a.Sheet is null ? profile?.Sheets.FirstOrDefault() : profile?.Sheets.FirstOrDefault(s => s.Sheet == a.Sheet);
        if (sheet is null)
            return (d, null, Fail("error", raw, Label(label, ("file", d.FileName)), $"{d.FileName} has no sheet '{a.Sheet}'. Sheets: {string.Join(", ", profile?.Sheets.Select(s => s.Sheet) ?? Array.Empty<string>())}."));
        return (d, sheet, null);
    }

    private async Task<Outcome> DescribeDatasetAsync(JsonObject raw, ToolArgs a, ExcelAiStepLabel label, CancellationToken ct)
    {
        var (d, sp, error) = await FindSheetAsync(raw, a, label, ct);
        if (error is not null) return error;
        label = Label(label, ("file", d!.FileName), ("sheet", sp!.Sheet));
        var mapping = ExcelAiUploadService.ReadMapping(d).Sheets.FirstOrDefault(x => x.Sheet == sp.Sheet);
        var columns = new JsonArray();
        var personalIdx = new List<bool>();
        foreach (var c in sp.Columns)
        {
            var concept = mapping is not null && mapping.Columns.TryGetValue(c.Name, out var k) ? k : null;
            var personal = DatasetSource.LooksPersonal(c.Name, c.Type, concept);
            personalIdx.Add(personal);
            columns.Add(new JsonObject
            {
                ["header"] = c.Name, ["letter"] = c.Letter, ["name"] = concept ?? c.Name, ["meaning"] = concept, ["type"] = c.Type, ["unit"] = c.Unit,
                ["filled"] = c.Filled, ["empty"] = c.Empty, ["emptyRate"] = c.EmptyRate, ["distinct"] = c.Distinct,
                ["min"] = personal ? null : c.Min, ["max"] = personal ? null : c.Max,
                ["personal"] = personal ? true : null,
                ["issues"] = new JsonArray(c.Issues.Select(i => (JsonNode)new JsonObject { ["code"] = i.Code, ["count"] = i.Count }).ToArray()),
            });
        }
        var info = new JsonObject
        {
            ["dataset"] = d.Id.ToString(), ["file"] = d.FileName, ["sheet"] = sp.Sheet, ["rows"] = sp.Rows, ["headerRow"] = sp.HeaderRow,
            ["columnsConfirmed"] = mapping is not null, ["columns"] = columns,
            ["notes"] = new JsonArray(sp.Notes.Select(n => (JsonNode)JsonValue.Create(n.Code)!).ToArray()),
            ["duplicateRows"] = sp.DuplicateRows?.Count,
        };
        if (mapping is not null)
            info["quality"] = new JsonObject
            {
                ["status"] = mapping.Quality.Status,
                ["columns"] = new JsonArray(mapping.Quality.Columns.Select(q => (JsonNode)new JsonObject
                {
                    ["name"] = q.Concept, ["status"] = q.Status, ["empty"] = q.Empty, ["invalid"] = q.Invalid, ["outOfRange"] = q.OutOfRange,
                    ["issues"] = new JsonArray(q.Issues.Select(i => (JsonNode)JsonValue.Create(i.Code)!).ToArray()),
                }).ToArray()),
                ["duplicateKeys"] = mapping.Quality.DuplicateKeys?.Count,
            };
        // A few sample rows, names and other person-identifying values hidden (D-4).
        var parsed = await ParsedAsync(d, ct);
        var sheet = parsed?.FirstOrDefault(s => s.Name == sp.Sheet);
        if (sheet is not null)
        {
            var mask = personalIdx.ToArray();
            info["sampleRows"] = new JsonArray(sheet.Rows.Take(5).Select(r => (JsonNode)AgentProtocol.Row(r, mask)).ToArray());
        }
        return Ok(EvidenceCodec.Info(info), raw, label);
    }

    private async Task<Outcome> QueryDatasetAsync(JsonObject raw, ToolArgs a, ExcelAiStepLabel label, CancellationToken ct)
    {
        var (d, sp, error) = await FindSheetAsync(raw, a, label, ct);
        if (error is not null) return error;
        label = Label(label, ("file", d!.FileName), ("sheet", sp!.Sheet));
        var mapping = ExcelAiUploadService.ReadMapping(d).Sheets.FirstOrDefault(x => x.Sheet == sp.Sheet);
        if (d.Status != "READY" || mapping is null)
            return Fail("error", raw, label, $"The person has not confirmed what the columns of {d.FileName} / {sp.Sheet} mean. Tell them to open the file's details and confirm the columns, then ask again.");
        var parsed = await ParsedAsync(d, ct);
        var sheet = parsed?.FirstOrDefault(s => s.Name == sp.Sheet);
        if (sheet is null) return Fail("error", raw, label, $"The data of {d.FileName} is no longer available; it must be uploaded again.");

        var source = DatasetSource.Build(d.Id, d.FileName, sheet, mapping);
        var redacted = Redact(raw, source.Columns.Where(c => c.Personal).Select(c => c.Name));
        var query = new InternalQuery(a.Metrics, a.GroupBy, a.Filters, a.Sort, a.Limit);
        var errors = QueryEngine.Validate(source, query);
        if (errors.Count > 0) return Fail("error", redacted, label, string.Join(" ", errors.Select(e => e.Message)) + $" Columns: {string.Join(", ", source.VisibleColumns.Select(c => c.Name))}.");

        // Columns the person was told are unusable stop the analysis until they decide (section 7, quality "blocking").
        var used = (a.GroupBy ?? Array.Empty<string>()).Concat((a.Metrics ?? Array.Empty<QueryMetric>()).Select(m => m.Column).OfType<string>())
            .Concat((a.Filters ?? Array.Empty<QueryFilter>()).Select(f => f.Column)).ToHashSet(StringComparer.Ordinal);
        var blocked = mapping.Quality.Columns.Where(q => q.Status == QualityStatus.Blocking && used.Contains(q.Concept)).ToList();
        if (blocked.Count > 0)
            return Fail("error", redacted, label, $"These columns of {d.FileName} failed the data-quality check: {string.Join(", ", blocked.Select(b => $"{b.Concept} ({string.Join(", ", b.Issues.Select(i => i.Code))})"))}. " +
                "Do not use them: tell the person what is wrong and ask them to fix the file or the mapping.");

        var t = QueryEngine.Run(source, sheet.Rows, query);
        var notes = t.Notes.ToList();
        if (t.Truncated) notes.Add($"Showing {t.Rows.Count} of {t.GroupCount} rows.");
        var table = new ToolTable(t.Columns, t.Rows, t.Totals, t.GroupCount, t.Truncated, t.HiddenGroups, notes, null, $"{d.FileName} · {sp.Sheet}");
        var quality = mapping.Quality.Columns.Where(q => q.Status == QualityStatus.Warning && used.Contains(q.Concept))
            .Select(q => $"{q.Concept}: {q.Empty} empty, {q.Invalid} not valid, {q.OutOfRange} out of range").ToList();
        if (mapping.Quality.DuplicateKeys is { Count: > 0 } dk) quality.Add($"{dk.Count} rows share the same key ({string.Join(" + ", mapping.Quality.KeyColumns)}).");
        var extra = new JsonObject
        {
            ["dataset"] = d.Id.ToString(), ["file"] = d.FileName, ["sheet"] = sp.Sheet,
            ["definitions"] = new JsonArray(source.Definitions.Select(x => (JsonNode)JsonValue.Create(x)!).ToArray()),
        };
        return Ok(EvidenceCodec.Table(table, source.Columns.Where(c => c.Personal).Select(c => c.Name), null,
            new ExternalSourceRef(d.Id, d.FileName, sp.Sheet), quality, extra), redacted, label);
    }

    private async Task<IReadOnlyList<ParsedSheet>?> ParsedAsync(ExcelAiDataset d, CancellationToken ct)
    {
        if (_parsed.TryGetValue(d.Id, out var cached)) return cached;
        if (d.DataKey is null) return null;
        var bytes = await _store.ReadAsync(d.DataKey, ParsedDataCodec.MaxDecodedBytes, ct);
        if (bytes is null) return null;
        var sheets = ParsedDataCodec.Decode(bytes);
        _parsed[d.Id] = sheets;
        return sheets;
    }

    // ── Helpers ─────────────────────────────────────────────────────────────

    /// <summary>Filter values on person-identifying columns are not kept in the trace (section 16).</summary>
    internal static JsonObject Redact(JsonObject args, IEnumerable<string>? personalColumns)
    {
        var copy = (JsonObject)args.DeepClone();
        var personal = personalColumns?.ToHashSet(StringComparer.Ordinal) ?? new HashSet<string>(StringComparer.Ordinal);
        if (personal.Count == 0 || copy["filters"] is not JsonArray filters) return copy;
        foreach (var f in filters.OfType<JsonObject>())
        {
            if (f["column"] is not JsonValue cv || !cv.TryGetValue<string>(out var col) || !personal.Contains(col)) continue;
            if (f.ContainsKey("value")) f["value"] = Redacted;
            if (f["values"] is JsonArray vs) f["values"] = new JsonArray(vs.Select(_ => (JsonNode)JsonValue.Create(Redacted)!).ToArray());
        }
        return copy;
    }

    private static ExcelAiStepLabel Label(ExcelAiStepLabel l, params (string Key, string Value)[] p)
    {
        var d = new Dictionary<string, string>(l.Params);
        foreach (var (k, v) in p) d[k] = v;
        return l with { Params = d };
    }

    private static Outcome Ok(JsonObject stored, JsonObject args, ExcelAiStepLabel label) => new("ok", stored, args, null, label);

    private static Outcome Fail(string status, JsonObject args, ExcelAiStepLabel label, string error) =>
        new(status, EvidenceCodec.Info(new JsonObject { ["error"] = error }), (JsonObject)args.DeepClone(), error, label);

    private static Outcome Refused(AccessOutcome outcome, string? code, string? message, JsonObject args, ExcelAiStepLabel label) =>
        Fail(outcome is AccessOutcome.Forbidden or AccessOutcome.NotFound ? "denied" : "error", args, label, $"{code}: {message}");

    private static string Iso(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
