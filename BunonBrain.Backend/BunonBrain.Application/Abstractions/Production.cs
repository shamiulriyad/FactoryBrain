using BunonBrain.Application.Access;
using BunonBrain.Application.Dtos.Access;
using BunonBrain.Application.Dtos.Planning;
using BunonBrain.Application.Dtos.Production;

namespace BunonBrain.Application.Abstractions.Interfaces;

public enum ProductionOutcome { Ok, Created, NotFound, Invalid, Conflict, Forbidden }

/// <summary>
/// Result of a production read or write. <see cref="Code"/> is a stable
/// machine code for conflicts and refusals (e.g. <c>version_conflict</c>,
/// <c>approval_pending</c>, <c>same_approver</c>); <see cref="Message"/> is
/// safe to show.
/// </summary>
public sealed record ProductionResult<T>(
    ProductionOutcome Outcome,
    T? Value = default,
    IReadOnlyDictionary<string, string[]>? Errors = null,
    string? Code = null,
    string? Message = null)
{
    public static ProductionResult<T> Ok(T value) => new(ProductionOutcome.Ok, value);
    public static ProductionResult<T> Created(T value) => new(ProductionOutcome.Created, value);
    public static ProductionResult<T> NotFound(string code) => new(ProductionOutcome.NotFound, Code: code);
    public static ProductionResult<T> Invalid(IReadOnlyDictionary<string, string[]> errors) => new(ProductionOutcome.Invalid, Errors: errors);
    public static ProductionResult<T> Invalid(string field, string message) =>
        new(ProductionOutcome.Invalid, Errors: new Dictionary<string, string[]> { [field] = new[] { message } });
    public static ProductionResult<T> Conflict(string code, string message) => new(ProductionOutcome.Conflict, Code: code, Message: message);
    public static ProductionResult<T> Forbidden(string code, string message) => new(ProductionOutcome.Forbidden, Code: code, Message: message);
}

/// <summary>Lines, shifts and styles (with their operation bulletins): plant configuration, Admin-managed.</summary>
public interface IProductionSetupService
{
    Task<ProductionConfigDto> ConfigAsync(AccessContext caller, CancellationToken ct);
    Task<IReadOnlyList<ProductionLineDto>> ListLinesAsync(AccessContext caller, bool includeInactive, Guid? factoryId, CancellationToken ct);
    Task<ProductionResult<ProductionLineDto>> CreateLineAsync(AccessContext caller, ProductionLineWrite body, string? traceId, CancellationToken ct);
    Task<ProductionResult<ProductionLineDto>> UpdateLineAsync(AccessContext caller, string id, ProductionLineWrite body, string? traceId, CancellationToken ct);
    Task<IReadOnlyList<ShiftDto>> ListShiftsAsync(bool includeInactive, CancellationToken ct);
    Task<ProductionResult<ShiftDto>> CreateShiftAsync(ShiftWrite body, AuditActor actor, string? traceId, CancellationToken ct);
    Task<ProductionResult<ShiftDto>> UpdateShiftAsync(string code, ShiftWrite body, AuditActor actor, string? traceId, CancellationToken ct);
    Task<IReadOnlyList<StyleDto>> ListStylesAsync(AccessContext caller, bool includeInactive, Guid? factoryId, CancellationToken ct);
    Task<StyleDto?> GetStyleAsync(AccessContext caller, Guid id, CancellationToken ct);
    Task<ProductionResult<StyleDto>> CreateStyleAsync(AccessContext caller, StyleWrite body, string? traceId, CancellationToken ct);
    Task<ProductionResult<StyleDto>> UpdateStyleAsync(AccessContext caller, Guid id, StyleWrite body, string? traceId, CancellationToken ct);
}

/// <param name="DueFrom">First delivery date.</param>
/// <param name="DueTo">Last delivery date.</param>
/// <param name="IncludeRisk">Compute each row's delivery risk (loaded for the whole page at once); off for pickers.</param>
public sealed record OrderQuery(string? Q, string? Status, Guid? StyleId, int Page, int PageSize, string? Sort, bool IncludeRisk = true, Guid? FactoryId = null, string? Priority = null,
    DateOnly? DueFrom = null, DateOnly? DueTo = null);

/// <summary>
/// Production orders. Orders belong to a factory: reads are limited to the
/// caller's factories (an order recorded before factories existed has none and
/// is visible to everyone who can read production), writes need the caller to
/// reach the order's factory.
/// </summary>
public interface IProductionOrderService
{
    Task<ProductionResult<Paged<OrderListItem>>> ListAsync(OrderQuery query, AccessContext caller, CancellationToken ct);
    Task<OrderDetail?> GetAsync(Guid id, AccessContext caller, CancellationToken ct);
    Task<ProductionResult<OrderDto>> CreateAsync(OrderWrite body, AccessContext caller, string? traceId, CancellationToken ct);
    Task<ProductionResult<OrderDto>> UpdateAsync(Guid id, OrderWrite body, AccessContext caller, string? traceId, CancellationToken ct);
    /// <summary>Moves the order along its lifecycle (draft → planned → in progress ⇄ on hold → completed; cancelled), with a reason where one is required.</summary>
    Task<ProductionResult<OrderDto>> ChangeStatusAsync(Guid id, OrderStatusRequest body, AccessContext caller, string? traceId, CancellationToken ct);
    Task<ProductionResult<OrderTransitionsDto>> TransitionsAsync(Guid id, AccessContext caller, CancellationToken ct);
}

public sealed record PlanQuery(string? Status, string? LineId, Guid? OrderId, DateOnly? From, DateOnly? To, int Page, int PageSize, Guid? FactoryId = null);

/// <summary>
/// Production plans. Drafts are edited freely (audited); making a plan live,
/// and changing a live plan, go through the existing approval queue and then
/// an explicit activate / apply step by an authorised user.
/// </summary>
public interface IProductionPlanService
{
    Task<ProductionResult<Paged<PlanListItem>>> ListAsync(AccessContext caller, PlanQuery query, CancellationToken ct);
    Task<PlanDetail?> GetAsync(AccessContext caller, Guid id, CancellationToken ct);
    Task<ProductionResult<PlanDetail>> CreateAsync(AccessContext caller, PlanWrite body, string? traceId, CancellationToken ct);
    /// <summary>Edits a draft directly, or records a pending change (with an approval request) on an active plan.</summary>
    Task<ProductionResult<PlanActionResponse>> UpdateAsync(AccessContext caller, Guid id, PlanWrite body, string? traceId, CancellationToken ct);
    Task<ProductionResult<PlanActionResponse>> SubmitAsync(AccessContext caller, Guid id, PlanTransitionRequest body, string? traceId, CancellationToken ct);
    /// <summary>Acts on the activation approval's decision: approved → Active; rejected → back to Draft.</summary>
    Task<ProductionResult<PlanActionResponse>> ActivateAsync(AccessContext caller, Guid id, PlanTransitionRequest body, string? traceId, CancellationToken ct);
    /// <summary>Acts on a pending change's approval: approved → applied; rejected → closed.</summary>
    Task<ProductionResult<PlanActionResponse>> ResolveChangeAsync(AccessContext caller, Guid id, Guid changeId, string? traceId, CancellationToken ct);
    /// <summary>Takes a submitted plan back to draft (its approval stays in the queue but no longer affects the plan).</summary>
    Task<ProductionResult<PlanActionResponse>> WithdrawAsync(AccessContext caller, Guid id, PlanTransitionRequest body, string? traceId, CancellationToken ct);
    /// <summary>Withdraws a pending change to a live plan (closed as superseded; the live plan is unchanged).</summary>
    Task<ProductionResult<PlanActionResponse>> WithdrawChangeAsync(AccessContext caller, Guid id, Guid changeId, string? traceId, CancellationToken ct);
    Task<ProductionResult<PlanActionResponse>> CompleteAsync(AccessContext caller, Guid id, PlanTransitionRequest body, string? traceId, CancellationToken ct);
    Task<ProductionResult<PlanActionResponse>> CancelAsync(AccessContext caller, Guid id, PlanTransitionRequest body, string? traceId, CancellationToken ct);
}

public sealed record OutputQuery(
    DateOnly? From, DateOnly? To, string? LineId, Guid? OrderId, string? Shift, string? Stage, string? Source,
    bool IncludeSuperseded, int Page, int PageSize, string? Sort, Guid? FactoryId = null);

public interface IProductionOutputService
{
    Task<ProductionResult<Paged<OutputEventDto>>> ListAsync(AccessContext caller, OutputQuery query, CancellationToken ct);
    Task<ProductionResult<OutputEventDto>> RecordAsync(AccessContext caller, OutputWrite body, string? traceId, CancellationToken ct);
    Task<ProductionResult<OutputEventDto>> CorrectAsync(AccessContext caller, Guid id, OutputCorrection body, string? traceId, CancellationToken ct);
    Task<ProductionResult<OutputImportResult>> ImportAsync(AccessContext caller, OutputImportRequest body, string? traceId, CancellationToken ct);
}

public sealed record SummaryQuery(DateOnly? From, DateOnly? To, string? LineId, Guid? OrderId, string? Shift, Guid? FactoryId = null);

public interface IProductionAnalysisService
{
    Task<ProductionResult<ProductionSummary>> SummaryAsync(AccessContext caller, SummaryQuery query, CancellationToken ct);
    Task<ProductionResult<LineDetail>> LineDetailAsync(AccessContext caller, string lineId, DateOnly? date, string? shift, CancellationToken ct);
    Task<ProductionResult<RiskAssessmentDto>> OrderRiskAsync(AccessContext caller, Guid orderId, CancellationToken ct);

    Task<IReadOnlyList<ObservationDto>> ListObservationsAsync(AccessContext caller, string? lineId, Guid? styleId, int limit, CancellationToken ct);
    Task<ProductionResult<ObservationDto>> RecordObservationAsync(AccessContext caller, ObservationWrite body, string? traceId, CancellationToken ct);
    Task<ProductionResult<LayoutDto?>> CurrentLayoutAsync(AccessContext caller, string lineId, Guid styleId, CancellationToken ct);
    Task<ProductionResult<LayoutDto>> RecordLayoutAsync(AccessContext caller, LayoutWrite body, string? traceId, CancellationToken ct);

    Task<ProductionResult<BalanceAnalysisResponse>> AnalyzeBalanceAsync(AccessContext caller, BalanceRequest body, string? traceId, CancellationToken ct);
    Task<ProductionResult<Paged<BalanceProposalListItem>>> ListProposalsAsync(AccessContext caller, string? lineId, Guid? styleId, string? status, DateOnly? from, DateOnly? to, int page, int pageSize, CancellationToken ct);
    Task<BalanceProposalDetail?> GetProposalAsync(AccessContext caller, Guid id, CancellationToken ct);
    Task<ProductionResult<ProposalActionResponse>> SubmitProposalAsync(AccessContext caller, Guid id, PlanTransitionRequest body, string? traceId, CancellationToken ct);
    /// <summary>Acts on the proposal's approval: approved → becomes the current layout; rejected → closed.</summary>
    Task<ProductionResult<ProposalActionResponse>> ApplyProposalAsync(AccessContext caller, Guid id, string? traceId, CancellationToken ct);
}
