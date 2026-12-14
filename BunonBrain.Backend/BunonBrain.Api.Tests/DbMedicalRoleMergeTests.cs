using BunonBrain.Domain.Entities;
using BunonBrain.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using R = BunonBrain.Application.Access.SystemRoles;

namespace BunonBrain.Api.Tests;

/// <summary>
/// The eight medical roles became three. An account still holding a retired
/// role (as databases made before the merge do) is moved to its successor at
/// startup, the move is audited, its sessions end, and the retired role is gone.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class DbMedicalRoleMergeTests
{
    private readonly PostgresStack _stack;
    public DbMedicalRoleMergeTests(PostgresStack stack) { _stack = stack; }
    private DbApiFactory Api => _stack.Local;

    [DockerFact]
    public async Task Accounts_on_retired_medical_roles_move_to_the_merged_role_and_the_old_roles_are_removed()
    {
        var t = Guid.NewGuid().ToString("N")[..8];
        var welfare = Guid.NewGuid();
        var both = Guid.NewGuid();
        var factory = await Rag.WithDb(Api, db => Task.FromResult(TestAccess.MainFactory(db).Id));

        await Rag.WithDb(Api, async db =>
        {
            // A database from before the merge still has the old role rows.
            foreach (var id in new[] { "WelfareOfficer", "MedicalOfficer", "HealthSafetyOfficer" })
                if (!await db.Roles.AnyAsync(r => r.Id == id))
                    db.Roles.Add(new Role { Id = id, Name = id, Description = "retired", Scope = "Factory", Rank = 30 });
            await db.SaveChangesAsync();

            var a = new User { Id = welfare, Email = $"welfare-{t}@tests.local", PasswordHash = "x" };
            a.Roles.Add(new UserRole { UserId = welfare, RoleId = "WelfareOfficer" });
            a.Factories.Add(new UserFactoryAssignment { UserId = welfare, FactoryId = factory });
            // Two retired roles plus one that is kept: one Doctor, one Medical Admin, nothing doubled.
            var b = new User { Id = both, Email = $"both-{t}@tests.local", PasswordHash = "x" };
            b.Roles.Add(new UserRole { UserId = both, RoleId = "MedicalOfficer" });
            b.Roles.Add(new UserRole { UserId = both, RoleId = R.Doctor });
            b.Roles.Add(new UserRole { UserId = both, RoleId = "HealthSafetyOfficer" });
            b.Factories.Add(new UserFactoryAssignment { UserId = both, FactoryId = factory });
            db.Users.AddRange(a, b);
            await db.SaveChangesAsync();
            return 0;
        });
        var stampBefore = await Rag.WithDb(Api, db => db.Users.Where(u => u.Id == welfare).Select(u => u.SecurityStamp).SingleAsync());

        var moved = await Rag.WithDb(Api, db => AccessSeeder.RetireMergedRolesAsync(db, default));
        Assert.True(moved >= 2);

        var roles = await Rag.WithDb(Api, db => db.Set<UserRole>().Where(r => r.UserId == welfare || r.UserId == both)
            .Select(r => new { r.UserId, r.RoleId }).ToListAsync());
        Assert.Equal(new[] { R.MedicalAdmin }, roles.Where(r => r.UserId == welfare).Select(r => r.RoleId));
        Assert.Equal(new[] { R.Doctor, R.MedicalAdmin }, roles.Where(r => r.UserId == both).Select(r => r.RoleId).OrderBy(x => x == R.Doctor ? 0 : 1));

        Assert.False(await Rag.WithDb(Api, db => db.Roles.AnyAsync(r => R.Retired.Keys.Contains(r.Id))));
        Assert.NotEqual(stampBefore, await Rag.WithDb(Api, db => db.Users.Where(u => u.Id == welfare).Select(u => u.SecurityStamp).SingleAsync()));
        var audit = await Rag.WithDb(Api, db => db.AuditLog.AsNoTracking()
            .Where(e => e.Action == "user.role_migrated" && e.EntityId == both.ToString()).ToListAsync());
        var entry = Assert.Single(audit);
        Assert.Contains("MedicalOfficer → Doctor", entry.Reason);
        Assert.Contains("HealthSafetyOfficer → MedicalAdmin", entry.Reason);

        // A second run finds nothing to do.
        Assert.Equal(0, await Rag.WithDb(Api, db => AccessSeeder.RetireMergedRolesAsync(db, default)));
    }
}
