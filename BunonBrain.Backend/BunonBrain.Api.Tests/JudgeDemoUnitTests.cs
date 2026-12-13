using System.Security.Claims;
using BunonBrain.Api.Middleware;
using BunonBrain.Application.Access;
using BunonBrain.Application.Demo;
using BunonBrain.Infrastructure.Demo;
using BunonBrain.Infrastructure.Services;
using Microsoft.Extensions.Options;
using System.IdentityModel.Tokens.Jwt;

namespace BunonBrain.Api.Tests;

/// <summary>Judge demo: settings, the signed judge cookie, the judge token and the guard (no host, no database).</summary>
public sealed class JudgeDemoUnitTests
{
    private static readonly byte[] Key = System.Text.Encoding.UTF8.GetBytes("judge-demo-unit-test-signing-key-0123456789");

    private static Func<string, string?> Env(params (string Key, string? Value)[] values)
    {
        var map = values.ToDictionary(v => v.Key, v => v.Value);
        return k => map.TryGetValue(k, out var v) ? v : null;
    }

    [Fact]
    public void Off_unless_a_company_is_named()
    {
        Assert.False(JudgeDemoOptions.FromEnvironment(Env()).Enabled);
        Assert.False(JudgeDemoOptions.FromEnvironment(Env(("JUDGE_DEMO_FACTORY", "  "))).Enabled);
        var on = JudgeDemoOptions.FromEnvironment(Env(("JUDGE_DEMO_FACTORY", " NEXTGEN ")));
        Assert.True(on.Enabled);
        Assert.Equal("NEXTGEN", on.FactoryCode);
        Assert.Equal(JudgeDemoOptions.DefaultSessionHours, on.SessionHours);
    }

    [Theory]
    [InlineData("24", 24)]
    [InlineData("0", JudgeDemoOptions.DefaultSessionHours)]
    [InlineData("500", JudgeDemoOptions.DefaultSessionHours)]
    [InlineData("x", JudgeDemoOptions.DefaultSessionHours)]
    public void Session_hours_are_bounded(string raw, int expected) =>
        Assert.Equal(expected, JudgeDemoOptions.FromEnvironment(Env(("JUDGE_DEMO_FACTORY", "NEXTGEN"), ("JUDGE_DEMO_SESSION_HOURS", raw))).SessionHours);

    [Fact]
    public void Cookie_round_trips_until_it_expires()
    {
        var cookie = new JudgeCookie(Key);
        var id = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        var value = cookie.Write(id, now.AddHours(12));
        Assert.Equal(id, cookie.Read(value, now));
        Assert.Null(cookie.Read(value, now.AddHours(13)));
    }

    [Fact]
    public void Cookie_refuses_forged_or_foreign_values()
    {
        var cookie = new JudgeCookie(Key);
        var now = DateTimeOffset.UtcNow;
        var value = cookie.Write(Guid.NewGuid(), now.AddHours(1));
        var parts = value.Split('.');

        // Another account id or a later expiry with the old signature.
        Assert.Null(cookie.Read($"{Guid.NewGuid():N}.{parts[1]}.{parts[2]}", now));
        Assert.Null(cookie.Read($"{parts[0]}.{now.AddDays(30).ToUnixTimeSeconds()}.{parts[2]}", now));
        // Signed with another key.
        Assert.Null(new JudgeCookie(System.Text.Encoding.UTF8.GetBytes("some-other-signing-key-0123456789-abcdef")).Read(value, now));
        // Malformed.
        Assert.Null(cookie.Read("", now));
        Assert.Null(cookie.Read("a.b", now));
        Assert.Null(cookie.Read(value + ".x", now));
        Assert.Null(cookie.Read(new string('a', 500), now));
    }

    [Fact]
    public void Judge_token_carries_the_judge_claim_and_never_asks_for_a_password_change()
    {
        var tokens = new TokenService(Options.Create(new JwtOptions { SigningKeyBytes = Key }));
        var snapshot = new AccessSnapshot(Guid.NewGuid(), "judge@example.test", "Judge", new[] { SystemRoles.FactoryManager },
            Array.Empty<string>(), Array.Empty<FactoryRef>(), Array.Empty<string>(), "stamp", MustChangePassword: true);
        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(tokens.IssueJudgeAccessToken(snapshot, out _));
        Assert.Contains(jwt.Claims, c => c.Type == AccessClaims.JudgeDemo && c.Value == "1");
        Assert.DoesNotContain(jwt.Claims, c => c.Type == AccessClaims.MustChangePassword);

        var normal = new JwtSecurityTokenHandler().ReadJwtToken(tokens.IssueAccessToken(snapshot, out _));
        Assert.DoesNotContain(normal.Claims, c => c.Type == AccessClaims.JudgeDemo);
    }

    [Theory]
    [InlineData("POST", "/api/account/password", "judge_account_protected")]
    [InlineData("PUT", "/api/account/profile", "judge_account_protected")]
    [InlineData("PUT", "/api/users/7d8e9f00-0000-4000-8000-000000000001", "judge_account_protected")]
    [InlineData("POST", "/api/users/7d8e9f00-0000-4000-8000-000000000001/status", "judge_account_protected")]
    [InlineData("PUT", "/api/users/7d8e9f00-0000-4000-8000-000000000001/roles", "judge_account_protected")]
    [InlineData("PUT", "/api/users/7d8e9f00-0000-4000-8000-000000000001/scope", "judge_account_protected")]
    [InlineData("POST", "/api/users/7d8e9f00-0000-4000-8000-000000000001/reset-password", "judge_account_protected")]
    [InlineData("PUT", "/api/workers/abc/account", "judge_account_protected")]
    [InlineData("POST", "/api/factories/fdae7f35-a2f8-4025-9668-23394160b0f0/status", "judge_company_protected")]
    [InlineData("DELETE", "/api/factories/fdae7f35-a2f8-4025-9668-23394160b0f0", "judge_company_protected")]
    [InlineData("PUT", "/api/settings/ai", "judge_platform_locked")]
    public void Guard_refuses(string method, string path, string code) =>
        Assert.Equal(code, JudgeGuardMiddleware.Blocked(method, path)?.Code);

    [Theory]
    [InlineData("GET", "/api/account/me")]
    [InlineData("GET", "/api/users/7d8e9f00-0000-4000-8000-000000000001")]
    [InlineData("POST", "/api/ask")]
    [InlineData("POST", "/api/agents/ie-copilot/run")]
    [InlineData("POST", "/api/qc/inspections")]
    [InlineData("POST", "/api/vision/analyze")]
    [InlineData("DELETE", "/api/merchandising/orders/abc")]
    [InlineData("PUT", "/api/factories/fdae7f35-a2f8-4025-9668-23394160b0f0")]
    [InlineData("PUT", "/api/factories/fdae7f35-a2f8-4025-9668-23394160b0f0/lines/L1")]
    [InlineData("POST", "/api/users")]
    [InlineData("POST", "/api/auth/logout")]
    public void Guard_allows(string method, string path) => Assert.Null(JudgeGuardMiddleware.Blocked(method, path));
}
