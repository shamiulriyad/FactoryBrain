using BunonBrain.Application.Abstractions.Interfaces;
using BunonBrain.Application.Access;
using BunonBrain.Application.Attendance;
using BunonBrain.Application.Dtos.Access;
using BunonBrain.Application.Medical;
using BunonBrain.Domain.Entities;
using BunonBrain.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace BunonBrain.Infrastructure.Medical;

/// <summary>
/// What every medical service shares: factory scope, worker lookups, reference
/// numbers, the medical access log, notifications to the right medical staff
/// and the factory's local date (Asia/Dhaka).
/// </summary>
public sealed class MedicalCore
{
    public BunonBrainDbContext Db { get; }
    public IMedicalPublisher Publisher { get; }
    public ILogger<MedicalCore> Log { get; }

    private readonly ReadLanes? _lanes;

    /// <param name="lanes">Optional: when given, <see cref="StartReads"/> runs a page's independent read-only
    /// parts side by side, each on its own context. The copies made for those parts (<see cref="On"/>) have
    /// no lanes, so a part holding a lane never waits for another.</param>
    public MedicalCore(BunonBrainDbContext db, IMedicalPublisher publisher, ILogger<MedicalCore> log, ReadLanes? lanes = null)
    {
        Db = db; Publisher = publisher; Log = log; _lanes = lanes;
    }

    /// <summary>A copy on another context, without lanes. For read-only parts.</summary>
    public MedicalCore On(BunonBrainDbContext db) => new(db, Publisher, Log);

    /// <summary>Starts the read-only parts of one answer (see <see cref="Reads"/>).</summary>
    public Reads StartReads(CancellationToken ct) => new(this, ct);

    /// <summary>
    /// Runs read-only parts of one answer: the first on the request's context, each later one on a lane of
    /// its own (with a copy of this core on that lane's context). Without lanes every part runs on the
    /// request's context, one at a time. The same queries run either way, so the answers are the same.
    /// A part is given the core to read with; services it needs are built on that core.
    /// </summary>
    public sealed class Reads
    {
        private readonly MedicalCore _m;
        private readonly CancellationToken _ct;
        private readonly SemaphoreSlim _here = new(1, 1);
        private bool _hereUsed;

        internal Reads(MedicalCore m, CancellationToken ct) { _m = m; _ct = ct; }

        public Task<T> Run<T>(Func<MedicalCore, Task<T>> work)
        {
            if (_m._lanes is null || !_hereUsed) { _hereUsed = true; return HereAsync(work); }
            return _m._lanes.RunAsync(db => work(_m.On(db)), _ct);
        }

        public Task Run(Func<MedicalCore, Task> work) => Run<bool>(async m => { await work(m); return true; });

        private async Task<T> HereAsync<T>(Func<MedicalCore, Task<T>> work)
        {
            await _here.WaitAsync(_ct);
            try { return await work(_m); }
            finally { _here.Release(); }
        }
    }

    // ── Clock ──────────────────────────────────────────────────────────────
    public static readonly TimeZoneInfo Zone = AttendanceRules.ResolveTimeZone("Asia/Dhaka") ?? TimeZoneInfo.Utc;

    public static DateOnly LocalDate(DateTimeOffset t) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(t, Zone).DateTime);
    public static DateOnly Today => LocalDate(DateTimeOffset.UtcNow);

    /// <summary>Midnight of a local day as an instant.</summary>
    public static DateTimeOffset DayStart(DateOnly d)
    {
        var local = d.ToDateTime(TimeOnly.MinValue);
        return new DateTimeOffset(local, Zone.GetUtcOffset(local)).ToUniversalTime();
    }

    // ── Scope ──────────────────────────────────────────────────────────────

    /// <summary>Rows of the caller's factories (and of <paramref name="factoryId"/> when given).</summary>
    public static IQueryable<T> InScope<T>(IQueryable<T> q, AccessContext c, Guid? factoryId) where T : class
    {
        if (factoryId is { } f) q = q.Where(x => EF.Property<Guid>(x, "FactoryId") == f);
        if (c.IsPlatform) return q;
        var ids = c.FactoryIds.ToList();
        return q.Where(x => ids.Contains(EF.Property<Guid>(x, "FactoryId")));
    }

    public static bool FactoryOutOfScope(AccessContext c, Guid? factoryId) => factoryId is { } f && !c.CanAccessFactory(f);

    /// <summary>The factory a new record belongs to: the one given (if in scope and active) or the caller's only factory.</summary>
    public async Task<Guid?> TargetFactoryAsync(AccessContext c, Guid? requested, CancellationToken ct)
    {
        var id = requested ?? (!c.IsPlatform && c.FactoryIds.Count == 1 ? c.FactoryIds.First() : null);
        if (id is not { } f || !c.CanAccessFactory(f)) return null;
        return await Db.Factories.AnyAsync(x => x.Id == f && x.IsActive, ct) ? f : null;
    }

    /// <summary>The factory for a dashboard or report: the one given, else the caller's first factory.</summary>
    public async Task<Guid?> ViewFactoryAsync(AccessContext c, Guid? requested, CancellationToken ct)
    {
        if (requested is { } r) return c.CanAccessFactory(r) && await Db.Factories.AnyAsync(x => x.Id == r, ct) ? r : null;
        if (!c.IsPlatform && c.FactoryIds.Count > 0)
        {
            var ids = c.FactoryIds.ToList();
            return await Db.Factories.AsNoTracking().Where(f => ids.Contains(f.Id)).OrderBy(f => f.Code).Select(f => (Guid?)f.Id).FirstOrDefaultAsync(ct);
        }
        return await Db.Factories.AsNoTracking().Where(f => f.IsActive).OrderBy(f => f.Code).Select(f => (Guid?)f.Id).FirstOrDefaultAsync(ct);
    }

    public static AccessResult<T> NoFactory<T>() => AccessResult<T>.NotFound("factory_not_found", "No such factory in your scope. Choose your factory.");
    public static AccessResult<T> NotFound<T>(string what) => AccessResult<T>.NotFound("not_found", $"No such {what}.");
    public static AccessResult<T> Stale<T>() => AccessResult<T>.Conflict("version_conflict", "Someone else changed this record since you opened it. Reload and try again.");
    public static AccessResult<T> Denied<T>(string message) => AccessResult<T>.Forbidden("permission_denied", message);

    // ── Workers ────────────────────────────────────────────────────────────

    /// <summary>The worker, when they belong to one of the caller's factories.</summary>
    public async Task<WorkerProfile?> WorkerAsync(AccessContext c, Guid? workerId, CancellationToken ct)
    {
        if (workerId is not { } id) return null;
        var w = await Db.Workers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        return w is not null && c.CanAccessFactory(w.FactoryId) ? w : null;
    }

    /// <summary>The worker linked to the caller's own account (self-service).</summary>
    public Task<WorkerProfile?> SelfWorkerAsync(AccessContext c, CancellationToken ct) =>
        Db.Workers.AsNoTracking().FirstOrDefaultAsync(w => w.UserId == c.UserId, ct);

    public async Task<Dictionary<Guid, MedWorker>> WorkersAsync(IEnumerable<Guid?> ids, CancellationToken ct) =>
        await WorkersAsync(ids.Where(i => i is not null).Select(i => i!.Value), ct);

    public async Task<Dictionary<Guid, MedWorker>> WorkersAsync(IEnumerable<Guid> ids, CancellationToken ct)
    {
        var list = ids.Distinct().ToList();
        if (list.Count == 0) return new();
        var rows = await (from w in Db.Workers.AsNoTracking()
                          join d in Db.Departments.AsNoTracking() on w.DepartmentId equals d.Id into dj
                          from d in dj.DefaultIfEmpty()
                          where list.Contains(w.Id)
                          select new { w.Id, w.WorkerCode, w.FullName, Dept = d != null ? d.Name : null, w.LineId, w.Designation, w.Gender, w.DateOfBirth }).ToListAsync(ct);
        var today = Today;
        return rows.ToDictionary(r => r.Id, r => new MedWorker(r.Id, r.WorkerCode, r.FullName, r.Dept, r.LineId, r.Designation, r.Gender, Age(r.DateOfBirth, today)));
    }

    public async Task<MedWorker> WorkerDtoAsync(Guid id, CancellationToken ct) =>
        (await WorkersAsync(new[] { id }, ct)).GetValueOrDefault(id) ?? new MedWorker(id, "?", "Unknown worker", null, null, null, null, null);

    public static int? Age(DateOnly? dob, DateOnly today)
    {
        if (dob is not { } b) return null;
        var age = today.Year - b.Year;
        if (today < b.AddYears(age)) age--;
        return age is >= 0 and < 120 ? age : null;
    }

    // ── References ─────────────────────────────────────────────────────────
    public async Task<string> NextReferenceAsync(string prefix, CancellationToken ct)
    {
        var n = await Db.Database.SqlQueryRaw<long>($"SELECT nextval('{BunonBrainDbContext.MedicalReferenceSequence}') AS \"Value\"").SingleAsync(ct);
        return MedicalRules.Reference(prefix, n);
    }

    // ── Medical access log ─────────────────────────────────────────────────

    /// <summary>Adds an entry (saved with the change it describes). Detail must stay non-clinical.</summary>
    public void Audit(AccessContext? c, Guid factoryId, string action, string entityType, Guid entityId, Guid? workerId,
        string? from = null, string? to = null, string? detail = null, string? traceId = null)
    {
        Db.MedicalAuditLog.Add(new MedicalAuditLog
        {
            OccurredAt = DateTimeOffset.UtcNow, FactoryId = factoryId, ActorUserId = c?.UserId, ActorEmail = Clip(c?.Email ?? "system:medical", 256)!,
            ActorRole = Clip(c?.PrimaryRole ?? "System", 64)!, Action = action, EntityType = entityType, EntityId = entityId.ToString(), WorkerId = workerId,
            FromState = from, ToState = to, Detail = Clip(detail, 500), TraceId = Clip(traceId, 128),
        });
    }

    /// <summary>Records that a clinical record was opened (its own save).</summary>
    public async Task AuditReadAsync(AccessContext c, Guid factoryId, string action, string entityType, Guid entityId, Guid? workerId, string? detail, string? traceId, CancellationToken ct)
    {
        Audit(c, factoryId, action, entityType, entityId, workerId, detail: detail, traceId: traceId);
        await Db.SaveChangesAsync(ct);
    }

    // ── Notifications ──────────────────────────────────────────────────────

    /// <summary>Active users of the factory whose roles carry <paramref name="permission"/>.</summary>
    public async Task<List<Guid>> HoldersAsync(Guid factoryId, string permission, CancellationToken ct)
    {
        var roles = AccessCatalog.AllRoles.Where(r => r.Permissions.Contains(permission) && r.Scope != RoleScope.Platform).Select(r => r.Id).ToList();
        return await (from u in Db.Users.AsNoTracking()
                      join f in Db.UserFactories.AsNoTracking() on u.Id equals f.UserId
                      join r in Db.UserRoles.AsNoTracking() on u.Id equals r.UserId
                      where u.IsActive && f.FactoryId == factoryId && roles.Contains(r.RoleId)
                      select u.Id).Distinct().ToListAsync(ct);
    }

    /// <summary>Queues a notification (saved with the change). Text must stay non-clinical: notifications show on any screen.</summary>
    public void Notify(Guid userId, Guid factoryId, string kind, string title, string body, string link, string entityType, Guid entityId, string? dedupKey = null)
    {
        Db.UserNotifications.Add(new UserNotification
        {
            UserId = userId, FactoryId = factoryId, Kind = kind, Title = Clip(title, 200)!, Body = Clip(body, 1000)!, Link = link,
            EntityType = entityType, EntityId = entityId.ToString(), DedupKey = dedupKey is null ? null : Clip($"{dedupKey}:{userId:N}", 200),
        });
    }

    public async Task NotifyHoldersAsync(Guid factoryId, string permission, string kind, string title, string body, string link, string entityType, Guid entityId,
        Guid? except, CancellationToken ct, string? dedupKey = null)
    {
        var users = (await HoldersAsync(factoryId, permission, ct)).Where(u => u != except).ToList();
        if (dedupKey is not null && users.Count > 0)
        {
            // The dedup index is unique per user: skip people who already have this one (saved or queued).
            var keys = users.Select(u => Clip($"{dedupKey}:{u:N}", 200)!).ToList();
            var sent = await Db.UserNotifications.AsNoTracking().Where(n => keys.Contains(n.DedupKey!)).Select(n => n.UserId).ToListAsync(ct);
            sent.AddRange(Db.ChangeTracker.Entries<UserNotification>().Where(e => e.Entity.DedupKey != null && keys.Contains(e.Entity.DedupKey)).Select(e => e.Entity.UserId));
            users = users.Except(sent).ToList();
        }
        foreach (var u in users) Notify(u, factoryId, kind, title, body, link, entityType, entityId, dedupKey);
    }

    // ── Settings ───────────────────────────────────────────────────────────
    public async Task<MedicalSettings> SettingsOrDefaultAsync(Guid factoryId, CancellationToken ct) =>
        await Db.MedicalSettings.AsNoTracking().FirstOrDefaultAsync(s => s.FactoryId == factoryId, ct) ?? new MedicalSettings { FactoryId = factoryId };

    public async Task<MedFallback> FallbackAsync(Guid factoryId, CancellationToken ct)
    {
        var s = await SettingsOrDefaultAsync(factoryId, ct);
        Hospital? h = null;
        if (s.NearestHospitalId is { } hid) h = await Db.Hospitals.AsNoTracking().FirstOrDefaultAsync(x => x.Id == hid, ct);
        return new MedFallback(s.AmbulancePhone, s.MedicalCentrePhone, h?.Name, h?.EmergencyPhone ?? h?.Phone,
            s.EmergencyFallback ?? DefaultFallback);
    }

    public const string DefaultFallback =
        "1. Stay with the person and keep them safe; do not move them if a spinal injury is possible.\n" +
        "2. Call the medical centre (or send someone running) and tell the line supervisor.\n" +
        "3. If the person is unconscious, not breathing normally, badly burned or bleeding heavily, call the ambulance (999) at once.\n" +
        "4. Give first aid only if you are trained. Record the time, place and what happened on paper if the system is down.\n" +
        "৪. প্রয়োজনে অ্যাম্বুলেন্স (৯৯৯) ডাকুন এবং মেডিকেল সেন্টারে খবর দিন।";

    // ── Helpers ────────────────────────────────────────────────────────────
    public static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    public static string? Clip(string? s, int max) => s is null ? null : s.Length <= max ? s : s[..max];

    public static bool IsUnique(DbUpdateException ex) => ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };
    public static bool IsCheck(DbUpdateException ex) => ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.CheckViolation };

    public static (int Page, int Size) Paging(int page, int size) => (Math.Max(1, page), Math.Clamp(size, 1, 200));
}
