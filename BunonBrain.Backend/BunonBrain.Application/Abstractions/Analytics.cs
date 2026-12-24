using BunonBrain.Application.Access;
using BunonBrain.Application.Analytics;
using BunonBrain.Application.Dtos.Access;
using BunonBrain.Application.Dtos.Analytics;

namespace BunonBrain.Application.Abstractions.Interfaces;

// Factory analytics: one service per page, each reading the existing
// modules' records within the caller's factory / line scope and permissions.

public interface IOverviewAnalytics
{
    Task<AccessResult<FactoryOverviewDto>> OverviewAsync(AccessContext caller, AnalyticsFilter filter, CancellationToken ct);
}

public interface IProductionAnalytics
{
    Task<AccessResult<ProductionAnalyticsDto>> ProductionAsync(AccessContext caller, AnalyticsFilter filter, CancellationToken ct);
}

public interface IMachineAnalytics
{
    Task<AccessResult<MachineAnalyticsDto>> MachinesAsync(AccessContext caller, AnalyticsFilter filter, CancellationToken ct);
}

public interface IWorkforceAnalytics
{
    Task<AccessResult<WorkforceAnalyticsDto>> WorkforceAsync(AccessContext caller, AnalyticsFilter filter, CancellationToken ct);
}

public interface IActivityAnalytics
{
    Task<AccessResult<ActivityInsightsDto>> ActivityAsync(AccessContext caller, AnalyticsFilter filter, CancellationToken ct);
}

public interface IOperationalInsights
{
    Task<AccessResult<OperationalInsightsDto>> InsightsAsync(AccessContext caller, AnalyticsFilter filter, CancellationToken ct);
}

public interface IAnalyticsReports
{
    IReadOnlyList<ReportTypeDto> Types(AccessContext caller);
    Task<AccessResult<ReportDocument>> GenerateAsync(AccessContext caller, string type, AnalyticsFilter filter, CancellationToken ct);
    /// <summary>CSV or PDF of a report; audited.</summary>
    Task<AccessResult<ReportFile>> ExportAsync(AccessContext caller, string type, string format, AnalyticsFilter filter, string? traceId, CancellationToken ct);
}

/// <summary>The module analytics pages: one shape for every module, each guarded by its module's own permissions and scope.</summary>
public interface IModuleAnalytics
{
    /// <summary>The modules the caller may open, in menu order.</summary>
    IReadOnlyList<ModuleDefinition> Catalog(AccessContext caller);
    Task<AccessResult<ModuleFilterOptions>> OptionsAsync(AccessContext caller, Guid? factoryId, CancellationToken ct);
    Task<AccessResult<ModuleAnalyticsDto>> ModuleAsync(AccessContext caller, string module, ModuleFilter filter, CancellationToken ct);
    Task<AccessResult<ModuleRecordsDto>> RecordsAsync(AccessContext caller, string module, string kind, ModuleFilter filter, int page, int pageSize, CancellationToken ct);
    /// <summary>The headline figures of every module the caller may open.</summary>
    Task<AccessResult<SystemAnalyticsDto>> SummaryAsync(AccessContext caller, ModuleFilter filter, CancellationToken ct);
    /// <summary>A module page as a CSV or PDF file (audited).</summary>
    Task<AccessResult<ReportFile>> ExportAsync(AccessContext caller, string module, string? format, ModuleFilter filter, string? traceId, CancellationToken ct);
}
