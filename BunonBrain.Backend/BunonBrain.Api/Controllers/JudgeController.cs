using BunonBrain.Api.Middleware;
using BunonBrain.Application.Demo;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace BunonBrain.Api.Controllers;

/// <summary>
/// Judge demo sign-in ("Explore Judge Demo" at /explore-demo), on when
/// <c>JUDGE_DEMO_FACTORY</c> names a company; 404 otherwise.
/// <list type="number">
///   <item><c>GET /api/auth/judge</c> — the company and the roles a judge can open.</item>
///   <item><c>POST /api/auth/judge</c> — <c>{ "roleId": "FactoryManager" }</c>: signs in as the company's account for that role, no password.</item>
/// </list>
/// The judge cookie (<c>fb_judge</c>, path <c>/api/auth</c>) keeps the sign-in across
/// reloads through the normal <c>/api/auth/refresh</c>; <c>/api/auth/logout</c> clears it.
/// Lives under <c>/api/auth</c> so that cookie reaches refresh and logout.
/// </summary>
[ApiController]
[Route("api/auth/judge")]
public sealed class JudgeController : ControllerBase
{
    private readonly JudgeDemoOptions _opts;
    private readonly IJudgeDemoService _judge;
    private readonly IHostEnvironment _env;
    private readonly ILogger<JudgeController> _log;

    public JudgeController(JudgeDemoOptions opts, IJudgeDemoService judge, IHostEnvironment env, ILogger<JudgeController> log)
    {
        _opts = opts; _judge = judge; _env = env; _log = log;
    }

    /// <summary>GET /api/auth/judge — the company name and one role option per account.</summary>
    [HttpGet]
    [AllowAnonymous]
    public async Task<IActionResult> Info(CancellationToken ct)
    {
        Response.Headers["Cache-Control"] = "no-store";
        if (!_opts.Enabled) return NotEnabled();
        var info = await _judge.InfoAsync(ct);
        return info is null ? NotEnabled() : Ok(info);
    }

    /// <summary>POST /api/auth/judge — 200 with the access token and user; 404 when off; 400 for a role the company has no account for.</summary>
    [HttpPost]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitPolicies.JudgeDemo)]
    public async Task<IActionResult> Start([FromBody] JudgeStartRequest body, CancellationToken ct)
    {
        if (!_opts.Enabled) return NotEnabled();
        var roleId = body.RoleId?.Trim() ?? "";
        var session = roleId.Length is > 0 and <= 64 ? await _judge.StartAsync(roleId, ct) : null;
        if (session is null)
            return AccessResults.Problem(this, StatusCodes.Status400BadRequest, "Unknown role", "judge_role_unavailable",
                "That role is not available in the judge demo. Pick one from the list.");

        // A judge sign-in replaces any normal sign-in in this browser (the account's own refresh token is left alone).
        AuthCookieSettings.Clear(Response, _env);
        AuthCookieSettings.Stamp(Response, session.Cookie, _env, session.ExpiresAt, AuthCookieSettings.JudgeCookieName);
        _log.LogInformation("Judge demo sign-in as role {Role} (account {UserId})", roleId, session.Auth.User.Id);
        return Ok(session.Auth);
    }

    private IActionResult NotEnabled() =>
        AccessResults.Problem(this, StatusCodes.Status404NotFound, "Not found", "judge_demo_disabled", "There is no judge demo on this server.");
}
