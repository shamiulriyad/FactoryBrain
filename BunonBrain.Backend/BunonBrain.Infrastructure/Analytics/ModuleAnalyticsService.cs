using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BunonBrain.Application.Abstractions.Interfaces;
using BunonBrain.Application.Access;
using BunonBrain.Application.Analytics;
using BunonBrain.Application.Demo;
using BunonBrain.Application.Dtos.Access;
using BunonBrain.Application.Dtos.Analytics;
using BunonBrain.Application.Production;
using BunonBrain.Infrastructure.Access;
using BunonBrain.Infrastructure.Merchandising;
using BunonBrain.Infrastructure.Persistence;
using BunonBrain.Infrastructure.Production;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;

namespace BunonBrain.Infrastructure.Analytics;

/// <summary>
/// The module analytics pages, their record lists and exports, and the system overview built from the modules'
/// headlines. Everything is calculated from the modules' own records by fixed rules; nothing here calls an AI.
/// Results are kept for a minute per caller (never shared between people), per database and per filter.
/// </summary>
public sealed class ModuleAnalyticsService : IModuleAnalytics
{
    private static readonly TimeSpan CacheFor = TimeSpan.FromSeconds(60);
    /// <summary>Modules of the overview worked out at once: leaves read lanes for everybody else.</summary>
    private const int SideBySide = 4;
    private const int HeadlineKpis = 3;
    public const int MaxPageSize = 100;

    private readonly BunonBrainDbContext _db;
    private readonly ReadLanes? _lanes;
    private readonly IMemoryCache? _cache;
    private readonly ILogger<ModuleAnalyticsService>? _log;
    private readonly IReadOnlyList<IAnalyticsModule> _modules;

    public ModuleAnalyticsService(BunonBrainDbContext db, ProductionOptions options, ReadLanes? lanes = null, IMemoryCache? cache = null, ILogger<ModuleAnalyticsService>? log = null)
    {
        _db = db; _lanes = lanes; _cache = cache; _log = log;
        _modules = new IAnalyticsModule[]
        {
            new RelationsModule(), new OutputModule(options), new PlanningModule(), new QualityModule(), new MaintenanceModule(),
            new MerchandisingModule(), new SupplyModule(), new FinanceModule(),
            new PeopleModule(options), new ComplianceModule(), new MedicalModule(),
            new DocumentsModule(), new MonitoringModule(), new AutomationModule(), new AuditModule(),
        };
    }

    private static bool CanOpen(AccessContext c, ModuleDefinition d) => d.Permissions.Any(c.Has);

    /// <summary>The definition with only the record lists the caller may open.</summary>
    private static ModuleDefinition For(AccessContext c, ModuleDefinition d) => d with { Records = d.Records.Where(r => r.Permission is null || c.Has(r.Permission)).ToList() };

    public IReadOnlyList<ModuleDefinition> Catalog(AccessContext caller) => _modules.Select(m => m.Definition).Where(d => CanOpen(caller, d)).Select(d => For(caller, d)).ToList();

    private IAnalyticsModule? Find(string id) => _modules.FirstOrDefault(m => string.Equals(m.Definition.Id, id?.Trim(), StringComparison.OrdinalIgnoreCase));

    private static AccessResult<T> Unknown<T>() => AccessResult<T>.NotFound("module_not_found", "There is no analytics module with this name.");
    private static AccessResult<T> Failed<T>(AccessResult<ModuleContext> c) => new(c.Outcome, default, c.Code, c.Message);

    // ─── Cache ─────────────────────────────────────────────────────────────

    /// <summary>One caller's key: the person, everything they may reach, the database (production or demo) and the request.</summary>
    private string Key(AccessContext c, string what, ModuleFilter f)
    {
        var db = _db.Database.GetDbConnection();
        var raw = JsonSerializer.Serialize(new
        {
            what, f, db.DataSource, db.Database, Demo = DemoRoute.IsDemo, c.UserId, c.ServiceName, Scope = (int)c.Scope,
            P = c.Permissions.OrderBy(x => x, StringComparer.Ordinal), F = c.FactoryIds.OrderBy(x => x), L = c.LineIds.OrderBy(x => x, StringComparer.Ordinal),
        });
        return "module-analytics:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw)));
    }

    private async Task<AccessResult<T>> CachedAsync<T>(string key, Func<Task<AccessResult<T>>> build, Func<T, bool>? keep = null) where T : class
    {
        if (_cache is not null && _cache.TryGetValue(key, out T? hit) && hit is not null) return AccessResult<T>.Ok(hit);
        var r = await build();
        if (r.Outcome == AccessOutcome.Ok && r.Value is { } v && (keep is null || keep(v))) _cache?.Set(key, v, CacheFor);
        return r;
    }

    // ─── Pages ─────────────────────────────────────────────────────────────

    public Task<AccessResult<ModuleAnalyticsDto>> ModuleAsync(AccessContext caller, string module, ModuleFilter filter, CancellationToken ct)
    {
        if (Find(module) is not { } m) return Task.FromResult(Unknown<ModuleAnalyticsDto>());
        return CachedAsync(Key(caller, m.Definition.Id, filter), async () =>
        {
            var created = await ModuleContext.CreateAsync(_db, _lanes, caller, m.Definition, filter, false, ct);
            if (created.Outcome != AccessOutcome.Ok) return Failed<ModuleAnalyticsDto>(created);
            var c = created.Value!;
            var r = await m.BuildAsync(c);
            return AccessResult<ModuleAnalyticsDto>.Ok(new ModuleAnalyticsDto(For(caller, m.Definition), c.Base.ScopeLabel, Period(c.From, c.To), Previous(c), c.Compare, c.Grain, c.Base.Period.TimeZone, c.Base.Source, c.Filters, c.Now,
                r.Kpis, r.Charts, r.Tables ?? Array.Empty<ModuleTable>(), r.Forecast, c.Warnings.Distinct().ToList(), r.Limits ?? Array.Empty<string>()));
        });
    }

    private static ModulePeriod Period(DateOnly from, DateOnly to) => new(from, to, to.DayNumber - from.DayNumber + 1);
    private static ModulePeriod? Previous(ModuleContext c) => c.Prev is { } p ? Period(p.From, p.To) : null;

    public async Task<AccessResult<ModuleRecordsDto>> RecordsAsync(AccessContext caller, string module, string kind, ModuleFilter filter, int page, int pageSize, CancellationToken ct)
    {
        if (Find(module) is not { } m) return Unknown<ModuleRecordsDto>();
        var created = await ModuleContext.CreateAsync(_db, _lanes, caller, m.Definition, filter, false, ct);
        if (created.Outcome != AccessOutcome.Ok) return Failed<ModuleRecordsDto>(created);
        var k = m.Definition.Records.FirstOrDefault(r => string.Equals(r.Id, kind?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (k is null) return AccessResult<ModuleRecordsDto>.NotFound("records_not_found", "This module has no such list of records.");
        if (k.Permission is not null && !caller.Has(k.Permission)) return AccessResult<ModuleRecordsDto>.Forbidden("records_access_required", $"{k.Title} needs {k.Permission}.");
        page = Math.Clamp(page, 1, 100_000);
        var records = await m.RecordsAsync(created.Value!, k.Id, page, Math.Clamp(pageSize, 1, MaxPageSize));
        return records is null ? AccessResult<ModuleRecordsDto>.Forbidden("records_access_required", $"Your role can't open {k.Title.ToLowerInvariant()}.") : AccessResult<ModuleRecordsDto>.Ok(records);
    }

    public Task<AccessResult<SystemAnalyticsDto>> SummaryAsync(AccessContext caller, ModuleFilter filter, CancellationToken ct)
    {
        // Only the factory and the days apply to every module.
        filter = new ModuleFilter(filter.FactoryId, From: filter.From, To: filter.To, Compare: filter.Compare, CompareFrom: filter.CompareFrom, CompareTo: filter.CompareTo, Grain: filter.Grain);
        var modules = _modules.Where(m => CanOpen(caller, m.Definition)).ToList();
        if (modules.Count == 0) return Task.FromResult(AccessResult<SystemAnalyticsDto>.Forbidden("analytics_access_required", "Your role doesn't include any analytics data."));
        return CachedAsync(Key(caller, "summary", filter), async () =>
        {
            // Checked once here, so a wrong date is one clear answer and not the same error on every module.
            var first = await ModuleContext.CreateAsync(_db, _lanes, caller, modules[0].Definition, filter, true, ct);
            if (first.Outcome != AccessOutcome.Ok) return Failed<SystemAnalyticsDto>(first);
            var c = first.Value!;
            var gate = new SemaphoreSlim(_lanes is null ? 1 : SideBySide);
            var headlines = await Task.WhenAll(modules.Select(async m =>
            {
                await gate.WaitAsync(ct);
                try
                {
                    // Each module on a lane of its own; its parts take further lanes only when some are free.
                    return _lanes is null ? await HeadlineAsync(_db, caller, m, filter, ct) : await _lanes.RunAsync(db => HeadlineAsync(db, caller, m, filter, ct), ct);
                }
                finally { gate.Release(); }
            }));
            return AccessResult<SystemAnalyticsDto>.Ok(new SystemAnalyticsDto(c.Base.ScopeLabel, Period(c.From, c.To), Previous(c), c.Compare, c.Base.Period.TimeZone, c.Now, headlines));
        }, v => v.Modules.All(m => m.Error is null)); // a module that failed is read again next time, not kept as failed
    }

    private async Task<ModuleHeadline> HeadlineAsync(BunonBrainDbContext db, AccessContext caller, IAnalyticsModule m, ModuleFilter filter, CancellationToken ct)
    {
        var d = For(caller, m.Definition);
        try
        {
            var created = await ModuleContext.CreateAsync(db, _lanes, caller, m.Definition, filter, true, ct);
            if (created.Outcome != AccessOutcome.Ok) return new ModuleHeadline(d, Array.Empty<ModuleKpi>(), null, created.Message);
            var c = created.Value!;
            var r = await m.BuildAsync(c);
            // Figures that have data first, in the module's own order.
            return new ModuleHeadline(d, r.Kpis.OrderBy(k => k.Value is null).Take(HeadlineKpis).ToList(), r.Charts.FirstOrDefault(), null, c.Warnings.Distinct().ToList());
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // One module that can't be read must not take the whole overview down.
            _log?.LogError(ex, "Analytics headline of {Module} failed", m.Definition.Id);
            return new ModuleHeadline(d, Array.Empty<ModuleKpi>(), null, "These figures couldn't be loaded. Reload the page to try again.");
        }
    }

    // ─── Filter options ────────────────────────────────────────────────────

    public async Task<AccessResult<ModuleFilterOptions>> OptionsAsync(AccessContext caller, Guid? factoryId, CancellationToken ct)
    {
        if (factoryId is { } chosen && !caller.CanAccessFactory(chosen)) return AccessResult<ModuleFilterOptions>.Forbidden("factory_out_of_scope", "You can only see analytics of your own factories.");
        var mine = caller.FactoryIds.ToList();
        var r = ReadLanes.Start(_lanes, _db, ct);
        var factoriesT = r.Run(db => db.Factories.AsNoTracking().Where(f => f.IsActive && (caller.IsPlatform || mine.Contains(f.Id))).OrderBy(f => f.Code).Select(f => new ModuleOption(f.Id.ToString(), f.Code + " · " + f.Name, f.Id)).ToListAsync(ct));
        var departmentsT = r.Run(async db => !caller.HasAny(Permissions.WorkersView, Permissions.AttendanceView) ? new() : await db.Departments.AsNoTracking()
            .Where(d => d.IsActive && (caller.IsPlatform || mine.Contains(d.FactoryId)) && (factoryId == null || d.FactoryId == factoryId)).OrderBy(d => d.Name).Select(d => new ModuleOption(d.Id.ToString(), d.Name, d.FactoryId)).ToListAsync(ct));
        var linesT = r.Run(db => ProductionScope.Lines(db, caller, factoryId).OrderBy(l => l.Name).Select(l => new ModuleOption(l.Id, l.Name, l.FactoryId)).ToListAsync(ct));
        var orders = caller.HasAny(Permissions.ProductionView, Permissions.PlanningView);
        var stylesT = r.Run(async db => !orders ? new() : await ProductionScope.Styles(db, caller, factoryId).OrderBy(s => s.Code).Select(s => new ModuleOption(s.Id.ToString(), s.Code + " · " + s.Name, s.FactoryId)).ToListAsync(ct));
        var buyersT = r.Run(async db =>
        {
            var names = new List<string>();
            if (orders)
                names.AddRange(await db.ProductionOrders.AsNoTracking().Where(o => o.Buyer != null && (caller.IsPlatform || (o.FactoryId != null && mine.Contains(o.FactoryId.Value))) && (factoryId == null || o.FactoryId == factoryId)).Select(o => o.Buyer!).Distinct().ToListAsync(ct));
            if (caller.Has(Permissions.MerchandisingView)) names.AddRange(await MerchSupport.Visible(db, caller, factoryId).Select(o => o.Buyer).Distinct().ToListAsync(ct));
            return names.Where(n => n.Trim() != "").Distinct(StringComparer.Ordinal).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        });
        await Task.WhenAll(factoriesT, departmentsT, linesT, stylesT, buyersT);
        return AccessResult<ModuleFilterOptions>.Ok(new ModuleFilterOptions(factoriesT.Result, departmentsT.Result, linesT.Result, stylesT.Result, buyersT.Result));
    }

    // ─── Export ────────────────────────────────────────────────────────────

    public async Task<AccessResult<ReportFile>> ExportAsync(AccessContext caller, string module, string? format, ModuleFilter filter, string? traceId, CancellationToken ct)
    {
        var fmt = string.IsNullOrWhiteSpace(format) ? "csv" : format.Trim().ToLowerInvariant();
        if (fmt is not ("csv" or "pdf")) return AccessResult<ReportFile>.Invalid("format_invalid", "Format: csv or pdf.");
        var r = await ModuleAsync(caller, module, filter, ct);
        if (r.Outcome != AccessOutcome.Ok) return new AccessResult<ReportFile>(r.Outcome, null, r.Code, r.Message);
        var doc = Report(r.Value!, caller.Email);
        var file = fmt == "csv"
            ? new ReportFile(ReportCsv.FileName(doc, "csv"), "text/csv; charset=utf-8", Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(ReportCsv.Write(doc))).ToArray())
            : new ReportFile(ReportCsv.FileName(doc, "pdf"), "application/pdf", PdfReportWriter.Write(doc));
        var filters = doc.Filters.Count == 0 ? "no filters" : string.Join(", ", doc.Filters.Select(f => $"{f.Name}={f.Value}"));
        _db.AuditLog.Add(AccessAudit.Entry(caller.Actor, "analytics.report_exported", "analytics_report", doc.Type, null, doc.Source,
            $"{doc.Title} exported as {fmt.ToUpperInvariant()}: {doc.Scope}, {doc.From:yyyy-MM-dd}..{doc.To:yyyy-MM-dd}, {doc.Source}, {filters}", traceId, filter.FactoryId));
        await _db.SaveChangesAsync(ct);
        return AccessResult<ReportFile>.Ok(file);
    }

    /// <summary>A module page as a report: its figures, the numbers behind every chart, its tables and the estimate, each named for what it is.</summary>
    internal static ReportDocument Report(ModuleAnalyticsDto d, string by)
    {
        static IReadOnlyList<object?> Row(params object?[] v) => v;
        var sections = new List<ReportSection>
        {
            new("Figures", d.Kpis.Select(k => new Kpi(k.Id, k.Label, k.Value, k.Unit, k.Numerator, k.Denominator, k.Kind, k.Availability, k.Note)).ToList(),
                d.Comparison is { } p ? new[] { new ReportTable($"Compared with {p.From:yyyy-MM-dd} to {p.To:yyyy-MM-dd}", new[] { "Figure", "Period", "Comparison", "Change", "Change in" },
                    d.Kpis.Where(k => k.Previous is not null).Select(k => Row(k.Label, k.Value, k.Previous, k.ChangePct, k.Unit == "%" ? "points" : "%")).ToList()) } : Array.Empty<ReportTable>()),
            new("Charts", Array.Empty<Kpi>(), d.Charts.Where(c => c.HasData).Select(c => new ReportTable($"{c.Title} ({c.Unit})", new[] { "" }.Concat(c.Series.Select(s => s.Label)).ToList(),
                c.Points.Select(x => (IReadOnlyList<object?>)new object?[] { x.Label }.Concat(c.Series.Select(s => (object?)x.Values.GetValueOrDefault(s.Key))).ToList()).ToList(), c.Note is null ? c.How : $"{c.How} {c.Note}")).ToList()),
        };
        if (d.Tables.Any(t => t.Rows.Count > 0)) sections.Add(new("Details", Array.Empty<Kpi>(), d.Tables.Where(t => t.Rows.Count > 0).Select(t => new ReportTable(t.Title, t.Columns, t.Rows, t.Note)).ToList()));
        if (d.Forecast is { } f)
            sections.Add(new($"Statistical estimate: {f.Title}", Array.Empty<Kpi>(), f.Available
                ? new[] { new ReportTable($"Estimated {f.Unit} (not recorded values)", new[] { "Date", "Estimate", "Low", "High" }, f.Points.Select(x => Row(x.Date, x.Estimate, x.Low, x.High)).ToList(),
                    $"{f.Method} over {f.HistoryDays} days; average error on known days {(f.BacktestErrorPct is { } e ? $"{e} %" : "unknown")}. {f.Limits}") }
                : Array.Empty<ReportTable>(), f.Reason));
        var window = $"{d.Period.From:yyyy-MM-dd} to {d.Period.To:yyyy-MM-dd}";
        return new ReportDocument($"module-{d.Module.Id}", $"{d.Module.Title} analytics", d.GeneratedAt, by, d.Scope, d.Period.From, d.Period.To, d.TimeZone, d.Source, d.Filters, sections, d.Warnings.Concat(d.Limits).ToList(),
            d.Kpis.Select(k => new MetricDefinition(k.Id, k.Label, k.Kind, k.Unit, new[] { d.Module.Title }, k.How, window, "Records in your scope and filters", "",
                k.Denominator is null ? null : "See the formula", "Shown as no data, never as zero")).ToList());
    }
}
