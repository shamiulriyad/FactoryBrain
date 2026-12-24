using BunonBrain.Api.Authorization;
using BunonBrain.Application.Access;
using System.Diagnostics;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using BunonBrain.Api.Middleware;
using BunonBrain.Application.Abstractions.Interfaces;
using BunonBrain.Application.Dtos.Approvals;
using BunonBrain.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BunonBrain.Api.Controllers;

/// <summary>
/// Server-side approval queue.
/// <list type="bullet">
///   <item><c>GET /api/approvals?status=pending|approved|rejected|all</c> — <c>approvals.view</c>.</item>
///   <item><c>POST /api/approvals/{id}/approve</c>, <c>/reject</c> — <c>approvals.decide</c>; High-risk items also need <c>approvals.decide_high</c>.
///   Rejecting requires a reason. Each decision is written to the audit log.</item>
/// </list>
/// The reviewer's identity comes from the validated JWT, never from the request body.
/// </summary>
[ApiController]
[Route("api/approvals")]
public class ApprovalsController : ControllerBase
{
    private readonly IApprovalService _svc;
    public ApprovalsController(IApprovalService svc) { _svc = svc; }

    [HttpGet]
    [RequirePermission(Permissions.ApprovalsView)]
    public async Task<IActionResult> List([FromQuery] string? status, [FromQuery] int? limit, [FromQuery] int? page, [FromQuery] string? q, [FromQuery] string? risk,
        [FromQuery] string? agentId, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, [FromQuery] string? sort, CancellationToken ct)
    {
        if (!ApprovalService.TryParseStatus(status, out _))
            return ValidationProblem(new ValidationProblemDetails(new Dictionary<string, string[]>
            {
                ["status"] = new[] { "status must be one of: pending, approved, rejected, all" },
            }) { Status = StatusCodes.Status400BadRequest });
        return Ok(await _svc.ListAsync(this.Caller(), new BunonBrain.Application.Dtos.Approvals.ApprovalQuery(status ?? "pending", limit ?? 50, page ?? 1, q, risk, agentId, from, to, sort), ct));
    }

    [HttpPost("{id}/approve")]
    [RequirePermission(Permissions.ApprovalsDecide)]
    public Task<IActionResult> Approve([FromRoute] string id, [FromBody] ApprovalDecisionRequest? body, CancellationToken ct)
        => Decide(id, approve: true, body?.Reason, ct);

    [HttpPost("{id}/reject")]
    [RequirePermission(Permissions.ApprovalsDecide)]
    public Task<IActionResult> Reject([FromRoute] string id, [FromBody] ApprovalDecisionRequest? body, CancellationToken ct)
        => Decide(id, approve: false, body?.Reason, ct);

    private async Task<IActionResult> Decide(string id, bool approve, string? reason, CancellationToken ct)
    {
        var result = await _svc.DecideAsync(this.Caller(), id, approve, reason, Actor(User), TraceId(), ct);
        return result.Outcome switch
        {
            ApprovalDecisionOutcome.Ok => Ok(result.Approval),
            ApprovalDecisionOutcome.NotFound => NotFound(new { error = "approval_not_found", id }),
            ApprovalDecisionOutcome.AlreadyDecided => Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Approval already decided",
                detail: $"This approval is already '{result.Approval?.Status}'. Decisions are final."),
            ApprovalDecisionOutcome.ReasonRequired => ValidationProblem(new ValidationProblemDetails(new Dictionary<string, string[]>
            {
                ["reason"] = new[] { "A reason is required to reject an approval." },
            }) { Status = StatusCodes.Status400BadRequest }),
            ApprovalDecisionOutcome.RequiresAdmin => Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "Admin approval required",
                detail: "High-risk approvals can only be decided by a Factory Admin or Super Admin (approvals.decide_high)."),
            ApprovalDecisionOutcome.CreatorCannotDecide => Refused(StatusCodes.Status403Forbidden, "Proposer cannot approve", result),
            ApprovalDecisionOutcome.NotAllowed => Refused(StatusCodes.Status403Forbidden, "Approval needs another right", result),
            ApprovalDecisionOutcome.CannotApply => Refused(StatusCodes.Status409Conflict, "Could not apply", result),
            _ => StatusCode(StatusCodes.Status500InternalServerError),
        };
    }

    /// <summary>A refusal with its stable code (problem details extension <c>code</c>).</summary>
    private ObjectResult Refused(int status, string title, ApprovalDecisionResult result)
    {
        var problem = new ProblemDetails { Status = status, Title = title, Detail = result.Message };
        problem.Extensions["code"] = result.Code;
        return new ObjectResult(problem) { StatusCode = status };
    }

    internal static ApprovalActor Actor(ClaimsPrincipal user)
    {
        var sub = user.FindFirst(JwtRegisteredClaimNames.Sub)?.Value ?? user.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        var access = AccessContext.FromPrincipal(user);
        return new ApprovalActor(
            Guid.TryParse(sub, out var id) ? id : null,
            user.FindFirst(JwtRegisteredClaimNames.Email)?.Value ?? user.Identity?.Name ?? "unknown",
            access?.PrimaryRole ?? "unknown",
            access?.Has(Permissions.ApprovalsDecideHigh) == true);
    }

    private string TraceId() => Activity.Current?.Id ?? HttpContext.TraceIdentifier;
}
