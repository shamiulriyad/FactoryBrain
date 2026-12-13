using System.Diagnostics;
using BunonBrain.Api.Middleware;
using BunonBrain.Application.Abstractions.Interfaces;
using BunonBrain.Application.Demo;
using BunonBrain.Application.Dtos.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace BunonBrain.Api.Controllers;

/// <summary>
/// Authentication endpoints (batch 52). Two flows are wired here:
/// <list type="number">
///   <item><b>Cookie-based refresh</b> for browser flows. The
///   <c>fb_refresh</c> cookie is HttpOnly, scoped to
///   <c>/api/auth</c>, and stores a 32-byte random token whose SHA-256
///   hash is what lives in the <c>users</c> row. Every successful
///   refresh rotates the hash, so an intercepted cookie is invalidated
///   the moment the legitimate caller rotates it.</item>
///   <item><b>Bearer access tokens</b> (returned in the JSON body only,
///   never as a cookie) for the SPA / CLI flows that need to call the
///   rest of the API. Lifetime is 15 minutes; when it expires the
///   client calls <c>POST /api/auth/refresh</c> to obtain a fresh one
///   using the <c>fb_refresh</c> cookie.</item>
/// </list>
/// The 4 actions below cover both directions. Login is the only one
/// rate-limited (5/min/IP) because it is the only one an unauthenticated
/// attacker can hit; refresh requires possession of the cookie, so a
/// brute-force on the cookie space is what the random 32 bytes defend
/// against, not a rate limit.
/// </summary>
[ApiController]
[Route("api/auth")]
public class AuthController : ControllerBase
{
    private readonly IAuthService _auth;
    private readonly IAccountService _accounts;
    private readonly ITokenService _tokens;
    private readonly IHostEnvironment _env;
    private readonly ILogger<AuthController> _log;
    private readonly DemoOptions _demoOptions;
    private readonly IDemoSessionService _demo;
    private readonly JudgeDemoOptions _judgeOptions;
    private readonly IJudgeDemoService _judge;

    public AuthController(
        IAuthService auth,
        IAccountService accounts,
        ITokenService tokens,
        IHostEnvironment env,
        ILogger<AuthController> log,
        DemoOptions demoOptions,
        IDemoSessionService demo,
        JudgeDemoOptions judgeOptions,
        IJudgeDemoService judge)
    {
        _auth = auth; _accounts = accounts; _tokens = tokens; _env = env; _log = log;
        _demoOptions = demoOptions; _demo = demo; _judgeOptions = judgeOptions; _judge = judge;
    }

    /// <summary>GET /api/auth/options — what the sign-in page may offer (no secrets).</summary>
    [HttpGet("options")]
    [AllowAnonymous]
    public IActionResult Options() => Ok(new AuthOptionsResponse(
        _accounts.SelfRegistrationEnabled, PasswordReset: true, BunonBrain.Application.Validation.PasswordRules.MinLength)
    {
        // The interactive demo is offered at /explore-demo (its own sign-in and database).
        Demo = _demoOptions.Enabled,
    });

    /// <summary>
    /// POST /api/auth/register — self-service sign-up. The account starts with
    /// no roles and no factory (an administrator grants access in Users). On success
    /// the user is signed in, exactly like login. 403 when
    /// <c>ALLOW_SELF_REGISTRATION=false</c>; 409 when the email is taken.
    /// </summary>
    [HttpPost("register")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitPolicies.Account)]
    public async Task<IActionResult> Register([FromBody] RegisterRequest body, CancellationToken ct)
    {
        var result = await _accounts.RegisterAsync(body.Email, body.Password, TraceId(), ct);
        switch (result.Outcome)
        {
            case RegisterOutcome.Disabled:
                return Problem(statusCode: StatusCodes.Status403Forbidden, title: "Sign-up is disabled",
                    detail: "Accounts are created by an administrator.");
            case RegisterOutcome.EmailTaken:
                return Problem(statusCode: StatusCodes.Status409Conflict, title: "Email already registered",
                    detail: "An account with this email already exists. Sign in, or reset the password.");
        }
        var login = result.Login!;
        if (login.Kind != AuthOutcome.Success) return UnauthorizedProblem("Invalid email or password.");
        StampRefreshCookie(login.RefreshTokenRaw!);
        return StatusCode(StatusCodes.Status201Created, new AuthResponse(login.AccessToken!, login.ExpiresInSeconds, login.User!));
    }

    /// <summary>
    /// POST /api/auth/forgot-password — always 202 with the same body, whether
    /// or not the email has an account (no account discovery). When it does, a
    /// one-time link valid for 30 minutes is emailed in the background.
    /// </summary>
    [HttpPost("forgot-password")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitPolicies.Account)]
    public async Task<IActionResult> ForgotPassword([FromBody] ForgotPasswordRequest body, CancellationToken ct)
    {
        await _accounts.RequestPasswordResetAsync(body.Email, TraceId(), ct);
        Response.Headers["Cache-Control"] = "no-store";
        return Accepted(new { message = "If an account exists for that email, a reset link has been sent. It is valid for 30 minutes." });
    }

    /// <summary>
    /// POST /api/auth/reset-password — sets a new password with the token from
    /// the emailed link. The link works once; every other session of the user
    /// is signed out. 400 with one generic message for any bad/old/used link.
    /// </summary>
    [HttpPost("reset-password")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitPolicies.Account)]
    public async Task<IActionResult> ResetPassword([FromBody] ResetPasswordRequest body, CancellationToken ct)
    {
        var outcome = await _accounts.ResetPasswordAsync(body.Token, body.Password, TraceId(), ct);
        Response.Headers["Cache-Control"] = "no-store";
        return outcome == ResetOutcome.Reset
            ? Ok(new { message = "Your password has been changed. Sign in with the new password." })
            : Problem(statusCode: StatusCodes.Status400BadRequest, title: "Reset link invalid or expired",
                detail: "This reset link is invalid, has expired, or was already used. Ask for a new one.");
    }

    private string TraceId() => Activity.Current?.Id ?? HttpContext.TraceIdentifier;

    /// <summary>
    /// POST /api/auth/login. Body is validated by the global
    /// <see cref="FluentValidationFilter"/>; on success returns the
    /// access token + lifetime + the user view, and stamps a fresh
    /// <c>fb_refresh</c> cookie. Wrong password and unknown email both
    /// return 401 with byte-identical bodies.
    /// </summary>
    [HttpPost("login")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitPolicies.Login)]
    public async Task<IActionResult> Login([FromBody] LoginRequest body, CancellationToken ct)
    {
        var result = await _auth.LoginAsync(body.Email, body.Password, ct);
        if (result.Kind == AuthOutcome.Deactivated)
            return AccessResults.Problem(this, StatusCodes.Status403Forbidden, "Account deactivated", "account_deactivated",
                "This account is deactivated. Contact your administrator.");
        if (result.Kind != AuthOutcome.Success)
            return UnauthorizedProblem("Invalid email or password.");

        StampRefreshCookie(result.RefreshTokenRaw!);
        AuthCookieSettings.Clear(Response, _env, AuthCookieSettings.JudgeCookieName);
        return Ok(new AuthResponse(
            result.AccessToken!,
            result.ExpiresInSeconds,
            result.User!));
    }

    /// <summary>
    /// POST /api/auth/refresh. Reads the <c>fb_refresh</c> cookie,
    /// rotates the stored hash, stamps a new cookie, and returns a new
    /// access token. Any failure (missing / tampered / expired) returns
    /// 401 + clears the cookie.
    /// </summary>
    [HttpPost("refresh")]
    [AllowAnonymous]
    public async Task<IActionResult> Refresh(CancellationToken ct)
    {
        if (!Request.Cookies.TryGetValue(AuthCookieSettings.CookieName, out var presented)
            || string.IsNullOrWhiteSpace(presented))
        {
            ClearRefreshCookie();
            if (_judgeOptions.Enabled
                && Request.Cookies.TryGetValue(AuthCookieSettings.JudgeCookieName, out var judgeCookie)
                && !string.IsNullOrWhiteSpace(judgeCookie))
            {
                // Judge demo: the signed judge cookie, not an account's refresh token.
                var judge = await _judge.RefreshAsync(judgeCookie, ct);
                if (judge is null)
                {
                    AuthCookieSettings.Clear(Response, _env, AuthCookieSettings.JudgeCookieName);
                    return UnauthorizedProblem("Open the judge demo again.");
                }
                AuthCookieSettings.Stamp(Response, judge.Cookie, _env, judge.ExpiresAt, AuthCookieSettings.JudgeCookieName);
                return Ok(judge.Auth);
            }
            return UnauthorizedProblem("Missing refresh token.");
        }

        if (_demoOptions.Enabled && DemoRoute.IsDemo)
        {
            // Demo: the cookie belongs to a reviewer session, not to a user row.
            var demo = await _demo.RefreshAsync(presented, ct);
            if (demo.Outcome != DemoOutcome.Ok)
            {
                ClearRefreshCookie();
                return UnauthorizedProblem(demo.Message ?? "Sign in to the demo again.");
            }
            AuthCookieSettings.Stamp(Response, demo.RefreshTokenRaw!, _env, demo.Value!.User.DemoSessionExpiresAt ?? DateTimeOffset.UtcNow.AddHours(1));
            return Ok(demo.Value);
        }

        var result = await _auth.RefreshAsync(presented, ct);
        if (result.Kind != AuthOutcome.Success)
        {
            ClearRefreshCookie();
            return UnauthorizedProblem(result.Kind switch
            {
                AuthOutcome.Expired => "Refresh token expired.",
                AuthOutcome.Deactivated => "Account deactivated.",
                _ => "Invalid refresh token.",
            });
        }

        StampRefreshCookie(result.RefreshTokenRaw!);
        return Ok(new AuthResponse(
            result.AccessToken!,
            result.ExpiresInSeconds,
            result.User!));
    }

    /// <summary>
    /// POST /api/auth/logout. Clears the stored refresh hash (if the
    /// cookie matches a user) and deletes the cookie. Always 204 — even
    /// an unknown / missing cookie is a no-op so the caller never has
    /// to special-case it.
    /// </summary>
    [HttpPost("logout")]
    [AllowAnonymous]
    public async Task<IActionResult> Logout(CancellationToken ct)
    {
        if (Request.Cookies.TryGetValue(AuthCookieSettings.CookieName, out var presented)
            && !string.IsNullOrWhiteSpace(presented))
        {
            if (_demoOptions.Enabled && DemoRoute.IsDemo) await _demo.LogoutAsync(presented, ct);
            else await _auth.LogoutAsync(presented, ct);
        }
        ClearRefreshCookie();
        AuthCookieSettings.Clear(Response, _env, AuthCookieSettings.JudgeCookieName);
        return NoContent();
    }

    /// <summary>
    /// GET /api/auth/me. Returns the user view derived from the bearer
    /// access token's <c>sub</c> claim. Framework default 401 covers
    /// missing / tampered / expired tokens.
    /// </summary>
    [HttpGet("me")]
    [Authorize]
    public async Task<IActionResult> Me(CancellationToken ct)
    {
        var sub = User.FindFirst("sub")?.Value
                  ?? User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        if (sub is null || !Guid.TryParse(sub, out var userId))
            return UnauthorizedProblem("Token missing sub claim.");
        var info = await _auth.MeAsync(userId, ct);
        if (info is null)
            return UnauthorizedProblem("User no longer exists.");
        if (User.HasClaim(BunonBrain.Application.Access.AccessClaims.JudgeDemo, "1"))
            info = info with { MustChangePassword = false, JudgeDemo = true };
        return Ok(info);
    }

    // --- helpers ---------------------------------------------------------

    private void StampRefreshCookie(string raw)
    {
        var sameSite = AuthCookieSettings.ParseSameSite(
            Environment.GetEnvironmentVariable("AUTH_COOKIE_SAMESITE"));
        var opts = new CookieOptions
        {
            HttpOnly = true,
            Secure   = AuthCookieSettings.ShouldBeSecure(sameSite, _env),
            SameSite = sameSite,
            Path     = AuthCookieSettings.CookiePath,
            // 7 days matches AuthService.RefreshTokenLifetimeDays.
            Expires  = DateTimeOffset.UtcNow.AddDays(7),
        };
        Response.Cookies.Append(AuthCookieSettings.CookieName, raw, opts);
        Response.Headers["Cache-Control"] = "no-store";
    }

    private void ClearRefreshCookie()
    {
        var sameSite = AuthCookieSettings.ParseSameSite(
            Environment.GetEnvironmentVariable("AUTH_COOKIE_SAMESITE"));
        var opts = new CookieOptions
        {
            HttpOnly = true,
            Secure   = AuthCookieSettings.ShouldBeSecure(sameSite, _env),
            SameSite = sameSite,
            Path     = AuthCookieSettings.CookiePath,
            Expires  = DateTimeOffset.UnixEpoch,
            MaxAge   = null,
        };
        Response.Cookies.Delete(AuthCookieSettings.CookieName, opts);
        Response.Headers["Cache-Control"] = "no-store";
    }

    /// <summary>
    /// Canonical 401 envelope — RFC 7807 ProblemDetails, same shape as
    /// the rest of the API. Detail is deliberately generic so the
    /// response is byte-identical for unknown-email vs wrong-password.
    /// </summary>
    private IActionResult UnauthorizedProblem(string detail)
        => new ObjectResult(new ProblemDetails
        {
            Type   = "https://datatracker.ietf.org/doc/html/rfc7235#section-3.1",
            Title  = "Unauthorized",
            Status = StatusCodes.Status401Unauthorized,
            Detail = detail,
            Instance = HttpContext.Request.Path.HasValue
                ? HttpContext.Request.Path.Value! : string.Empty,
        })
        {
            StatusCode = StatusCodes.Status401Unauthorized,
            ContentTypes = { "application/problem+json" },
        };
}
