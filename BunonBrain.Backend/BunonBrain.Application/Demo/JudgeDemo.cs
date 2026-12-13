using BunonBrain.Application.Dtos.Auth;

namespace BunonBrain.Application.Demo;

/// <summary>
/// The judge demo (/explore-demo, "Explore Judge Demo"): competition judges open
/// one real company — the one named by <c>JUDGE_DEMO_FACTORY</c> (its code, e.g.
/// <c>NEXTGEN</c>) — in the production database, with no password. Choosing a
/// role signs the browser in as that company's own account for the role, so
/// every page, AI feature and change is the real thing and stays in step with
/// the company. Unlike the interactive demo (separate, daily-reset database)
/// nothing is copied or reset. Off when the variable is empty.
/// </summary>
public sealed class JudgeDemoOptions
{
    public string? FactoryCode { get; init; }
    /// <summary>How long a judge stays signed in without activity (each refresh extends it).</summary>
    public int SessionHours { get; init; } = DefaultSessionHours;

    public const int DefaultSessionHours = 12;
    public bool Enabled => !string.IsNullOrWhiteSpace(FactoryCode);

    public static JudgeDemoOptions FromEnvironment(Func<string, string?> env)
    {
        var hours = int.TryParse(env("JUDGE_DEMO_SESSION_HOURS"), out var h) && h is >= 1 and <= 72 ? h : DefaultSessionHours;
        var code = env("JUDGE_DEMO_FACTORY")?.Trim();
        return new JudgeDemoOptions { FactoryCode = string.IsNullOrEmpty(code) ? null : code, SessionHours = hours };
    }
}

/// <summary>GET /api/auth/judge: the company and the roles a judge can open (one account per role).</summary>
public sealed record JudgeDemoInfo(bool Enabled, string FactoryName, string FactoryCode, int SessionHours, IReadOnlyList<DemoRoleOption> Roles);

/// <summary>POST /api/auth/judge body: only a role id; the server picks the company's account for it.</summary>
public sealed record JudgeStartRequest(string? RoleId);

/// <summary>A judge sign-in: the normal access token and user view, plus the judge cookie that keeps it across reloads.</summary>
public sealed record JudgeSession(AuthResponse Auth, string Cookie, DateTimeOffset ExpiresAt);

public interface IJudgeDemoService
{
    /// <summary>Null when the judge demo is off or its company doesn't exist.</summary>
    Task<JudgeDemoInfo?> InfoAsync(CancellationToken ct);
    /// <summary>Signs in as the company's account for <paramref name="roleId"/>; null when there is none.</summary>
    Task<JudgeSession?> StartAsync(string roleId, CancellationToken ct);
    /// <summary>A new access token for a valid judge cookie (and a renewed cookie); null when it is invalid or expired.</summary>
    Task<JudgeSession?> RefreshAsync(string cookie, CancellationToken ct);
}
