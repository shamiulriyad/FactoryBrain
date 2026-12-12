using BunonBrain.Api.Authorization;
using BunonBrain.Application.Access;
using BunonBrain.Application.Abstractions.Interfaces;
using BunonBrain.Application.Dtos.Agents;
using BunonBrain.Api.Middleware;
using BunonBrain.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BunonBrain.Api.Controllers;

/// <summary>
/// The agents, per company. A platform administrator sees every company's
/// agents; everyone else only their own company's. <c>factoryId</c> picks the
/// company; without it a person with one company works in that one.
/// </summary>
[ApiController]
[Route("api/agents")]
public class AgentsController : ControllerBase
{
    private readonly IAgentRunService _svc;
    public AgentsController(IAgentRunService svc) { _svc = svc; }

    [HttpGet]
    [RequirePermission(Permissions.KnowledgeView)]
    public async Task<IActionResult> List([FromQuery] Guid? factoryId, CancellationToken ct)
        => Ok(await _svc.RosterAsync(this.Caller(), factoryId, ct));

    /// <summary>How the agent works for one company: readings, the exact question, approval rule, RAG status and past runs. Nothing is run.</summary>
    [HttpGet("{agentId}/working")]
    [RequirePermission(Permissions.KnowledgeView)]
    public async Task<IActionResult> Working([FromRoute] string agentId, [FromQuery] Guid? factoryId, CancellationToken ct)
    {
        try
        {
            var view = await _svc.WorkingAsync(this.Caller(), agentId, factoryId, ct);
            return view is null ? NotFound(new { error = "agent_not_found", agentId }) : Ok(view);
        }
        catch (KeyNotFoundException ex) when (ex.Message == AgentRunService.FactoryNotFound)
        {
            return NotFound(new { error = AgentRunService.FactoryNotFound, factoryId });
        }
        catch (AgentFactoryRequiredException ex)
        {
            return BadRequest(new { error = "factory_required", message = ex.Message });
        }
    }

    [HttpPost("{agentId}/run")]
    [RequirePermission(Permissions.AgentsRun)]
    public async Task<IActionResult> Run([FromRoute] string agentId, [FromQuery] Guid? factoryId, CancellationToken ct)
    {
        try
        {
            return Ok(await _svc.RunAsync(this.Caller(), agentId, factoryId, ct));
        }
        catch (KeyNotFoundException ex) when (ex.Message == AgentRunService.FactoryNotFound)
        {
            return NotFound(new { error = AgentRunService.FactoryNotFound, factoryId = factoryId });
        }
        catch (KeyNotFoundException)
        {
            return NotFound(new { error = "agent_not_found", agentId });
        }
        catch (AgentFactoryRequiredException ex)
        {
            return BadRequest(new { error = "factory_required", message = ex.Message });
        }
        catch (AgentNoSourceException ex)
        {
            return Problem(statusCode: StatusCodes.Status422UnprocessableEntity, title: ex.Message, detail: ex.Answer);
        }
        catch (PyRagUnavailableException ex)
        {
            return Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "The RAG service is unavailable", detail: ex.Message);
        }
    }
}
