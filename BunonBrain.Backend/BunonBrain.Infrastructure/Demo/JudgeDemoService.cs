using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using BunonBrain.Application.Abstractions;
using BunonBrain.Application.Abstractions.Interfaces;
using BunonBrain.Application.Access;
using BunonBrain.Application.Demo;
using BunonBrain.Application.Dtos.Auth;
using BunonBrain.Infrastructure.Persistence;
using BunonBrain.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace BunonBrain.Infrastructure.Demo;

/// <summary>
/// Implements <see cref="IJudgeDemoService"/>. A judge picks a role and is
/// signed in as the judge-demo company's own account for it (the first active
/// one by email). The access token is that account's normal token plus the
/// judge claim, so every permission and scope check applies unchanged.
/// <para>
/// Reloads use a signed cookie (<see cref="JudgeCookie"/>) instead of the
/// account's refresh token, so any number of judges can share a role and the
/// company's own sign-ins are never touched. Each refresh checks again that the
/// account is still active, in that company only, and not a platform role.
/// </para>
/// </summary>
public sealed class JudgeDemoService : IJudgeDemoService
{
    private readonly BunonBrainDbContext _db;
    private readonly JudgeDemoOptions _opts;
    private readonly IAccessSnapshotLoader _access;
    private readonly ITokenService _tokens;
    private readonly JudgeCookie _cookie;

    public JudgeDemoService(BunonBrainDbContext db, JudgeDemoOptions opts, IAccessSnapshotLoader access,
        ITokenService tokens, IOptions<JwtOptions> jwt)
    {
        _db = db; _opts = opts; _access = access; _tokens = tokens;
        _cookie = new JudgeCookie(jwt.Value.SigningKeyBytes);
    }

    private async Task<(Guid Id, string Name, string Code)?> FactoryAsync(CancellationToken ct)
    {
        if (!_opts.Enabled) return null;
        var code = _opts.FactoryCode!;
        var f = await _db.Factories.AsNoTracking()
            .Where(x => x.Code == code && x.IsActive)
            .Select(x => new { x.Id, x.Name, x.Code })
            .FirstOrDefaultAsync(ct);
        return f is null ? null : (f.Id, f.Name, f.Code);
    }

    /// <summary>For each role, the company's first eligible account (by email).</summary>
    private async Task<List<(RoleDefinition Role, Guid UserId, string Name, string Email)>> AccountsAsync(Guid factoryId, CancellationToken ct)
    {
        var rows = await (
            from uf in _db.UserFactories
            join u in _db.Users on uf.UserId equals u.Id
            join ur in _db.UserRoles on u.Id equals ur.UserId
            where uf.FactoryId == factoryId && u.IsActive
            select new { u.Id, u.Email, u.FullName, ur.RoleId })
            .AsNoTracking().ToListAsync(ct);

        // Only accounts that belong to this company alone, so a judge never reaches another one.
        var ids = rows.Select(r => r.Id).Distinct().ToList();
        var elsewhere = await _db.UserFactories.AsNoTracking()
            .Where(x => ids.Contains(x.UserId) && x.FactoryId != factoryId)
            .Select(x => x.UserId).Distinct().ToListAsync(ct);
        var platform = rows.Where(r => AccessCatalog.Role(r.RoleId)?.Scope == RoleScope.Platform).Select(r => r.Id).ToHashSet();

        var result = new List<(RoleDefinition, Guid, string, string)>();
        foreach (var role in AccessCatalog.AllRoles.Where(r => r.Scope != RoleScope.Platform).OrderByDescending(r => r.Rank))
        {
            var pick = rows
                .Where(r => r.RoleId == role.Id && !platform.Contains(r.Id) && !elsewhere.Contains(r.Id))
                .OrderBy(r => r.Email, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault();
            if (pick is not null) result.Add((role, pick.Id, pick.FullName ?? pick.Email, pick.Email));
        }
        return result;
    }

    public async Task<JudgeDemoInfo?> InfoAsync(CancellationToken ct)
    {
        if (await FactoryAsync(ct) is not { } f) return null;
        var roles = (await AccountsAsync(f.Id, ct))
            .Select(a => new DemoRoleOption(a.Role.Id, a.Role.Name, a.Role.Description, a.Role.Scope.ToString(), a.Name, a.Email, false))
            .ToList();
        return new JudgeDemoInfo(true, f.Name, f.Code, _opts.SessionHours, roles);
    }

    public async Task<JudgeSession?> StartAsync(string roleId, CancellationToken ct)
    {
        if (await FactoryAsync(ct) is not { } f) return null;
        var account = (await AccountsAsync(f.Id, ct)).FirstOrDefault(a => a.Role.Id == roleId);
        if (account.Role is null) return null;
        return await IssueAsync(account.UserId, f.Id, ct);
    }

    public async Task<JudgeSession?> RefreshAsync(string cookie, CancellationToken ct)
    {
        if (_cookie.Read(cookie, DateTimeOffset.UtcNow) is not { } userId) return null;
        if (await FactoryAsync(ct) is not { } f) return null;
        return await IssueAsync(userId, f.Id, ct);
    }

    private async Task<JudgeSession?> IssueAsync(Guid userId, Guid factoryId, CancellationToken ct)
    {
        var snapshot = await _access.LoadAsync(userId, ct);
        if (snapshot is null || snapshot.Scope == RoleScope.Platform) return null;
        if (snapshot.Factories.Count != 1 || snapshot.Factories[0].Id != factoryId) return null;
        var active = await _db.Users.AsNoTracking().AnyAsync(u => u.Id == userId && u.IsActive, ct);
        if (!active) return null;

        var token = _tokens.IssueJudgeAccessToken(snapshot, out var expiresIn);
        var expiresAt = DateTimeOffset.UtcNow.AddHours(_opts.SessionHours);
        var user = UserInfo.From(snapshot) with { MustChangePassword = false, JudgeDemo = true, JudgeDemoExpiresAt = expiresAt };
        return new JudgeSession(new AuthResponse(token, expiresIn, user), _cookie.Write(userId, expiresAt), expiresAt);
    }
}

/// <summary>
/// The judge cookie: <c>{userId:N}.{expiry unix seconds}.{signature}</c>, signed
/// with HMAC-SHA256 under a key derived from the JWT signing key. Holds no
/// secret; it only says which account the judge opened and until when.
/// </summary>
public sealed class JudgeCookie
{
    private readonly byte[] _key;

    public JudgeCookie(byte[] signingKey)
    {
        _key = HMACSHA256.HashData(signingKey, Encoding.UTF8.GetBytes("judge-demo:cookie-key"));
    }

    public string Write(Guid userId, DateTimeOffset expiresAt)
    {
        var payload = userId.ToString("N") + "." + expiresAt.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        return payload + "." + Sign(payload);
    }

    /// <summary>The account id, or null when the value is malformed, forged or expired.</summary>
    public Guid? Read(string? value, DateTimeOffset now)
    {
        if (string.IsNullOrEmpty(value) || value.Length > 200) return null;
        var parts = value.Split('.');
        if (parts.Length != 3) return null;
        var payload = parts[0] + "." + parts[1];
        var expected = Encoding.ASCII.GetBytes(Sign(payload));
        var given = Encoding.ASCII.GetBytes(parts[2]);
        if (!CryptographicOperations.FixedTimeEquals(expected, given)) return null;
        if (!Guid.TryParseExact(parts[0], "N", out var userId)) return null;
        if (!long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var exp)) return null;
        return DateTimeOffset.FromUnixTimeSeconds(exp) > now ? userId : null;
    }

    private string Sign(string payload) =>
        Convert.ToBase64String(HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes(payload)))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
