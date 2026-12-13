using System.Text.RegularExpressions;
using BunonBrain.Application.Access;
using Microsoft.AspNetCore.Mvc;

namespace BunonBrain.Api.Middleware;

/// <summary>
/// Judge demo requests only (tokens with the judge claim, issued by
/// <c>POST /api/auth/judge</c>): every feature works as for the company's own
/// staff, including AI, uploads, approvals and deletes, under the normal
/// permission checks. Refused are only the changes that would lock the next
/// judge out of the demo:
/// <list type="bullet">
///   <item>The signed-in account itself: profile, password (<c>/api/account/*</c>).</item>
///   <item>Other people's accounts: status, roles, scope, password reset, delete; a worker's account link.</item>
///   <item>Deactivating or deleting the company.</item>
///   <item>Platform settings (AI keys, website, knowledge index).</item>
/// </list>
/// Runs after authentication (it reads the validated token), before authorization.
/// </summary>
public sealed partial class JudgeGuardMiddleware
{
    private readonly RequestDelegate _next;

    public JudgeGuardMiddleware(RequestDelegate next) { _next = next; }

    public async Task InvokeAsync(HttpContext ctx)
    {
        if (ctx.User.HasClaim(AccessClaims.JudgeDemo, "1") && Blocked(ctx.Request.Method, ctx.Request.Path.Value ?? "") is { } why)
        {
            ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
            ctx.Response.ContentType = "application/problem+json";
            ctx.Response.Headers["Cache-Control"] = "no-store";
            var pd = new ProblemDetails
            {
                Status = StatusCodes.Status403Forbidden,
                Title = "Not available in the judge demo",
                Detail = why.Message,
                Type = "https://datatracker.ietf.org/doc/html/rfc9110#section-15.5.4",
                Instance = ctx.Request.Path,
            };
            pd.Extensions["code"] = why.Code;
            await ctx.Response.WriteAsJsonAsync(pd, (System.Text.Json.JsonSerializerOptions?)null, "application/problem+json", ctx.RequestAborted);
            return;
        }
        await _next(ctx);
    }

    public sealed record Refusal(string Code, string Message);

    private static readonly Refusal Account = new("judge_account_protected",
        "The judge demo accounts are shared by every judge, so their sign-in details, roles and status can't be changed here.");
    private static readonly Refusal Company = new("judge_company_protected", "The demo company can't be deactivated or deleted.");
    private static readonly Refusal Platform = new("judge_platform_locked", "Platform settings are not part of the judge demo.");

    [GeneratedRegex(@"^/api/users/[0-9a-f-]{36}(/(status|roles|scope|reset-password))?/?$")]
    private static partial Regex UserWrite();

    [GeneratedRegex(@"^/api/workers/[^/]+/account/?$")]
    private static partial Regex WorkerAccount();

    [GeneratedRegex(@"^/api/factories/[^/]+(/status)?/?$")]
    private static partial Regex FactoryWrite();

    /// <summary>Why a judge's request is refused, or null when it may proceed.</summary>
    public static Refusal? Blocked(string method, string path)
    {
        if (!path.StartsWith("/api/", StringComparison.OrdinalIgnoreCase)) return null;
        if (HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || HttpMethods.IsOptions(method)) return null;
        var p = path.ToLowerInvariant();

        if (p.StartsWith("/api/account/") || p == "/api/account") return Account;
        if (UserWrite().IsMatch(p) || WorkerAccount().IsMatch(p)) return Account;
        if (FactoryWrite().IsMatch(p) && (HttpMethods.IsDelete(method) || p.TrimEnd('/').EndsWith("/status"))) return Company;
        if (p.StartsWith("/api/settings/") || p.StartsWith("/api/site-settings/") || p.StartsWith("/api/rag/")) return Platform;
        return null;
    }
}
