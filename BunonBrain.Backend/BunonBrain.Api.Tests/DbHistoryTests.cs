using System.Net;
using System.Text.Json;
using BunonBrain.Application.Analytics;
using BunonBrain.Application.History;
using BunonBrain.Domain.Entities;
using BunonBrain.Domain.Enums;
using BunonBrain.Infrastructure.Iot;
using BunonBrain.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using R = BunonBrain.Application.Access.SystemRoles;

namespace BunonBrain.Api.Tests;

/// <summary>
/// Old records stay stored and can be found again: date ranges, paging and
/// search on the history lists, telemetry kept as daily summaries, and the
/// same factory isolation and permissions as before. Runs against real
/// PostgreSQL (a disposable local container).
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class DbHistoryTests
{
    private readonly PostgresStack _stack;
    public DbHistoryTests(PostgresStack stack) { _stack = stack; }
    private DbApiFactory Api => _stack.Local;

    /// <summary>Midday in Dhaka on a past date, far from any day boundary.</summary>
    private static readonly DateTimeOffset Old = new(2025, 3, 10, 6, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Recent = new(2026, 2, 20, 6, 0, 0, TimeSpan.Zero);
    private const string OldDay = "from=2025-03-10&to=2025-03-10";
    private const string RecentDay = "from=2026-02-20&to=2026-02-20";

    private static string Tag() => Guid.NewGuid().ToString("N")[..8];

    private static async Task<JsonElement> Get(HttpClient client, string path, HttpStatusCode expected = HttpStatusCode.OK)
    {
        using var res = await client.GetAsync(path);
        var text = await res.Content.ReadAsStringAsync();
        Assert.True(res.StatusCode == expected, $"{path}: expected {(int)expected}, got {(int)res.StatusCode}: {text}");
        return text.StartsWith('{') || text.StartsWith('[') ? JsonDocument.Parse(text).RootElement.Clone() : default;
    }

    private static List<string> Ids(JsonElement body, string key = "id") =>
        (body.ValueKind == JsonValueKind.Array ? body : body.GetProperty("items")).EnumerateArray().Select(x => x.GetProperty(key).ToString()).ToList();

    private Task Seed(Func<BunonBrainDbContext, Task> work) => Rag.WithDb(Api, async db => { await work(db); await db.SaveChangesAsync(); return 0; });

    /// <summary>The old day returns only the old record, the recent day only the recent one, no dates both; nobody else's factory sees either.</summary>
    private static async Task InBothRanges(HttpClient mine, HttpClient? theirs, string path, string oldId, string recentId, string key = "id")
    {
        var sep = path.Contains('?') ? '&' : '?';
        Assert.Equal(new[] { oldId }, Ids(await Get(mine, $"{path}{sep}{OldDay}"), key));
        Assert.Equal(new[] { recentId }, Ids(await Get(mine, $"{path}{sep}{RecentDay}"), key));
        Assert.Equal(new[] { recentId, oldId }, Ids(await Get(mine, path), key));
        Assert.Equal(new[] { oldId }, Ids(await Get(mine, $"{path}{sep}to=2025-12-31"), key));
        Assert.Equal(new[] { recentId }, Ids(await Get(mine, $"{path}{sep}from=2025-12-31"), key));
        if (theirs is not null) Assert.Empty(Ids(await Get(theirs, $"{path}{sep}{OldDay}"), key));
    }

    // ─── Ranges ────────────────────────────────────────────────────────────

    [Fact]
    public void A_range_covers_whole_local_days_and_missing_ends_stay_open()
    {
        var day = new DateOnly(2026, 1, 1);
        var one = HistoryWindow.Of(day, day);
        Assert.Equal(new DateTimeOffset(2025, 12, 31, 18, 0, 0, TimeSpan.Zero), one.From); // Dhaka is UTC+6
        Assert.Equal(new DateTimeOffset(2026, 1, 1, 18, 0, 0, TimeSpan.Zero), one.Before);
        Assert.Equal(DateTimeKind.Utc, one.FromUtc!.Value.Kind);
        Assert.Equal(new HistoryWindow(null, null), HistoryWindow.Of(null, null));
        Assert.Null(HistoryWindow.Of(day, null).Before);
        // Dates at the ends of the calendar are no bound, not an error.
        Assert.Equal(new HistoryWindow(null, null), HistoryWindow.Of(DateOnly.MinValue, DateOnly.MaxValue));
    }

    [Fact]
    public void A_whole_leap_year_fits_an_analytics_period()
    {
        var p = AnalyticsPeriod.Resolve(new DateOnly(2024, 1, 1), new DateOnly(2024, 12, 31), TimeZoneInfo.Utc, new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        Assert.Equal((366, false), (p.Days, p.Truncated));
    }

    // ─── Ask ───────────────────────────────────────────────────────────────

    [DockerFact]
    public async Task Every_ask_chat_is_kept_and_can_be_searched_by_text_and_date()
    {
        var person = TestAccess.DbUser(Api, Roles.Viewer);
        using var other = Rag.Client(Api, Roles.Viewer);
        var start = new DateTimeOffset(2025, 1, 1, 6, 0, 0, TimeSpan.Zero);
        await Seed(db =>
        {
            for (var i = 0; i < 120; i++)
            {
                var at = start.AddDays(i);
                db.AskConversations.Add(new AskConversation
                {
                    UserId = person.Id, Title = $"Old chat {i}", CreatedAt = at, UpdatedAt = at,
                    Messages = { new AskMessage { Question = $"Old chat {i}", Answer = i == 7 ? "Grease the 50% spindle" : "Answer", Mode = "local", CreatedAt = at } },
                });
            }
            return Task.CompletedTask;
        });

        // Asking used to delete everything past the newest 100.
        using (var asked = await person.Client.PostAsync("/api/ask", Rag.Json(new { query = "history test: a new question" })))
            Assert.Equal(HttpStatusCode.OK, asked.StatusCode);
        Assert.Equal(121, await Rag.WithDb(Api, db => db.AskConversations.CountAsync(c => c.UserId == person.Id)));

        var seen = new List<string>();
        for (var page = Ids(await Get(person.Client, "/api/ask/conversations?limit=50")); page.Count > 0;
             page = Ids(await Get(person.Client, $"/api/ask/conversations?limit=50&before={seen[^1]}")))
            seen.AddRange(page);
        Assert.Equal((121, 121), (seen.Count, seen.Distinct().Count()));

        var found = await Get(person.Client, "/api/ask/conversations?q=" + Uri.EscapeDataString("50% spindle"));
        Assert.Equal("Old chat 7", Assert.Single(found.EnumerateArray()).GetProperty("title").GetString());
        var week = await Get(person.Client, "/api/ask/conversations?from=2025-01-01&to=2025-01-07");
        Assert.Equal(7, week.GetArrayLength());
        Assert.Equal(1, (await Get(person.Client, "/api/ask/conversations?to=2025-01-01")).GetArrayLength());

        Assert.Empty(Ids(await Get(other, "/api/ask/conversations?q=spindle")));
        Assert.Empty(Ids(await Get(other, $"/api/ask/conversations?before={seen[0]}")));
    }

    // ─── Machine telemetry ─────────────────────────────────────────────────

    [DockerFact]
    public async Task Expired_telemetry_becomes_a_daily_summary_that_is_still_readable()
    {
        var (factory, line) = await TestAccess.NewFactory(Api, "H");
        var (elsewhere, _) = await TestAccess.NewFactory(Api, "H");
        var (machine, device) = (Guid.NewGuid(), Guid.NewGuid());
        var t = Tag();
        await Seed(async db =>
        {
            db.Machines.Add(new Machine { Id = machine, FactoryId = factory, Code = $"M-{t}", MachineType = "Overlock" });
            await db.SaveChangesAsync();
            db.Devices.Add(new Device { Id = device, FactoryId = factory, Code = $"S-{t}", Name = "Sensor", Category = "MachineSensor", MachineId = machine, LineId = line, CreatedByEmail = "t@tests.local" });
        });

        // Received long before every other test's rows, so only these are past the cutoff.
        MachineTelemetry Row(DateTimeOffset at, double? watts, Guid? m, string? error = null, int receivedYear = 2001) => new()
        {
            FactoryId = factory, DeviceId = device, MachineId = m, PowerWatts = watts, ErrorCode = error, SourceType = "REAL", Transport = "HTTP",
            MessageId = $"m-{Guid.NewGuid():N}", OccurredAt = at, ReceivedAt = new DateTimeOffset(receivedYear, 1, 1, 0, 0, 0, TimeSpan.Zero),
        };
        Task<int> Archive() => Rag.WithDb(Api, async db => await TelemetryHistory.ArchiveAsync(db, new DateTimeOffset(2002, 1, 1, 0, 0, 0, TimeSpan.Zero), 5000,
            await TelemetryHistory.ZonesAsync(db, null, default), default));

        // 17:59 UTC is still the 10th in Dhaka, 18:01 UTC is already the 11th.
        var lateEvening = new DateTimeOffset(2025, 3, 10, 17, 59, 0, TimeSpan.Zero);
        await Seed(db =>
        {
            db.MachineTelemetry.AddRange(Row(Old, 100, machine), Row(lateEvening, 300, machine, "E1"), Row(lateEvening.AddMinutes(2), null, machine),
                Row(Old, 50, null), Row(Old, 70, null));
            return Task.CompletedTask;
        });
        Assert.Equal(5, await Archive());
        // A late batch for the same day adds to its summary; a message still in the raw table is counted on top.
        await Seed(db => { db.MachineTelemetry.AddRange(Row(Old, 500, machine), Row(Old, 20, null)); return Task.CompletedTask; });
        Assert.Equal(2, await Archive());
        Assert.Equal(0, await Archive());
        await Seed(db => { db.MachineTelemetry.Add(Row(Old, 700, machine, receivedYear: 2025)); return Task.CompletedTask; });

        var kept = await Rag.WithDb(Api, db => db.MachineTelemetryDays.AsNoTracking().Where(d => d.DeviceId == device).ToListAsync());
        var unassigned = Assert.Single(kept, d => d.MachineId == null);
        Assert.Equal((3L, 140d), (unassigned.Messages, unassigned.PowerSum));

        using var admin = await TestAccess.ClientIn(Api, R.FactoryAdmin, factory);
        var body = await Get(admin, $"/api/iot/machines/{machine}/telemetry/daily?from=2025-03-09&to=2025-03-12");
        var days = body.GetProperty("days").EnumerateArray().ToList();
        Assert.Equal(new[] { "2025-03-10", "2025-03-11" }, days.Select(d => d.GetProperty("day").GetString()));
        var power = days[0].GetProperty("powerWatts");
        Assert.True(days[0].GetProperty("summarised").GetBoolean());
        Assert.Equal((4L, 1L), (days[0].GetProperty("messages").GetInt64(), days[0].GetProperty("errorMessages").GetInt64()));
        Assert.Equal((400d, 100d, 700d, 4L), (power.GetProperty("average").GetDouble(), power.GetProperty("min").GetDouble(),
            power.GetProperty("max").GetDouble(), power.GetProperty("readings").GetInt64()));
        Assert.False(days[1].TryGetProperty("powerWatts", out var none) && none.ValueKind != JsonValueKind.Null);

        await Get(admin, $"/api/iot/machines/{machine}/telemetry/daily?from=2024-01-01&to=2025-03-12", HttpStatusCode.BadRequest);
        using var outsider = await TestAccess.ClientIn(Api, R.FactoryAdmin, elsewhere);
        await Get(outsider, $"/api/iot/machines/{machine}/telemetry/daily", HttpStatusCode.NotFound);
        using var worker = await TestAccess.ClientIn(Api, R.Worker, factory);
        await Get(worker, $"/api/iot/machines/{machine}/telemetry/daily", HttpStatusCode.Forbidden);
    }

    // ─── Approvals, insights, QC flags, audit ──────────────────────────────

    [DockerFact]
    public async Task Approvals_and_insights_are_filtered_and_paged_over_their_whole_history()
    {
        var (factory, _) = await TestAccess.NewFactory(Api, "H");
        var (elsewhere, _) = await TestAccess.NewFactory(Api, "H");
        var t = Tag();
        await Seed(db =>
        {
            for (var i = 0; i < 12; i++)
            {
                var at = (i == 0 ? Old : Recent.AddMinutes(i)).UtcDateTime;
                var risk = i == 0 ? RiskTier.High : RiskTier.Low;
                db.Insights.Add(new Insight
                {
                    Id = $"ins-{t}-{i:00}", FactoryId = factory, AgentId = "maintenance-agent", AgentLabel = "Maintenance", Title = $"Bearing {t} {i:00}", TitleBn = "x",
                    Finding = "f", FindingBn = "f", CreatedAt = at, UpdatedAt = at, Stage = Stage.Approved,
                    Recommendation = new InsightRecommendation { Title = "r", TitleBn = "r", Action = "a", ActionBn = "a", RiskTier = risk, TargetStage = Stage.PendingApproval },
                });
                db.Approvals.Add(new ApprovalRequest { Id = $"apr-{t}-{i:00}", FactoryId = factory, InsightId = $"ins-{t}-{i:00}", Title = $"Bearing {t} {i:00}", TitleBn = "x", RiskTier = risk, Stage = Stage.Approved, CreatedAt = at });
            }
            return Task.CompletedTask;
        });
        using var manager = await TestAccess.ClientIn(Api, R.FactoryManager, factory);
        using var outsider = await TestAccess.ClientIn(Api, R.FactoryManager, elsewhere);

        foreach (var (path, prefix) in new[] { ("/api/approvals?status=all&", "apr"), ("/api/insights?", "ins") })
        {
            Assert.Equal(new[] { $"{prefix}-{t}-00" }, Ids(await Get(manager, path + OldDay)));
            Assert.Equal(new[] { $"{prefix}-{t}-00" }, Ids(await Get(manager, path + "risk=high")));
            Assert.Equal(new[] { $"{prefix}-{t}-07" }, Ids(await Get(manager, path + $"q={t}%2007")));
            var first = await Get(manager, path + "limit=5&page=1");
            Assert.Equal(12, first.GetProperty("total").GetInt32());
            var all = Ids(first).Concat(Ids(await Get(manager, path + "limit=5&page=2"))).Concat(Ids(await Get(manager, path + "limit=5&page=3"))).ToList();
            Assert.Equal((12, 12), (all.Count, all.Distinct().Count()));
            Assert.Equal($"{prefix}-{t}-00", all[^1]);
            Assert.Empty(Ids(await Get(outsider, path + $"q={t}")));
        }
        // An approval can be opened from its insight, however old it is.
        Assert.Equal(new[] { $"apr-{t}-00" }, Ids(await Get(manager, $"/api/approvals?status=all&q=ins-{t}-00")));
        // The default is still the pending queue.
        Assert.Empty(Ids(await Get(manager, "/api/approvals")));
    }

    [DockerFact]
    public async Task A_qc_flag_from_an_earlier_day_is_not_overwritten()
    {
        var (factory, _) = await TestAccess.NewFactory(Api, "H");
        using var manager = await TestAccess.ClientIn(Api, R.QcOfficer, factory);
        async Task<string> Flag(double rate)
        {
            using var res = await manager.PostAsync("/api/qc/flag", Rag.Json(new { operation = "sewing", lineId = "line-3", defectRatePct = rate }));
            var text = await res.Content.ReadAsStringAsync();
            Assert.True(res.IsSuccessStatusCode, text);
            return JsonDocument.Parse(text).RootElement.GetProperty("insightId").GetString()!;
        }
        Task<List<Insight>> Flags() => Rag.WithDb(Api, db => db.Insights.AsNoTracking().Where(i => i.FactoryId == factory).OrderBy(i => i.CreatedAt).ToListAsync());

        // A flag as it was stored on an earlier day.
        var old = $"qc-flag-{factory:N}-20250310-sewing-line-3";
        await Seed(db =>
        {
            db.Insights.Add(new Insight
            {
                Id = old, FactoryId = factory, AgentId = "qc-flag", AgentLabel = "QC Flag", Title = "Old flag", TitleBn = "x", Finding = "old rate", FindingBn = "x",
                Stage = Stage.Approved, CreatedAt = Old.UtcDateTime, UpdatedAt = Old.UtcDateTime,
                Recommendation = new InsightRecommendation { Title = "r", TitleBn = "r", Action = "a", ActionBn = "a", RiskTier = RiskTier.Low, TargetStage = Stage.Suggested },
            });
            return Task.CompletedTask;
        });

        var today = await Flag(2);
        Assert.NotEqual(old, today);
        var created = (await Flags())[1].CreatedAt;
        Assert.Equal(today, await Flag(7));

        var flags = await Flags();
        Assert.Equal(2, flags.Count);
        Assert.Equal(("old rate", Stage.Approved), (flags[0].Finding, flags[0].Stage));
        Assert.Contains("7.00%", flags[1].Finding);
        Assert.Equal(RiskTier.High, flags[1].Recommendation.RiskTier);
        Assert.Equal(created, flags[1].CreatedAt);
    }

    [DockerFact]
    public async Task The_audit_log_is_searched_by_date_and_text_inside_the_readers_factories()
    {
        var (factory, _) = await TestAccess.NewFactory(Api, "H");
        var (elsewhere, _) = await TestAccess.NewFactory(Api, "H");
        var t = Tag();
        await Seed(db =>
        {
            db.AuditLog.Add(new AuditLogEntry { OccurredAt = Old.UtcDateTime, ActorEmail = $"old-{t}@tests.local", ActorRole = "FactoryAdmin", Action = "test.old", EntityType = "test", EntityId = $"old-{t}", FactoryId = factory });
            db.AuditLog.Add(new AuditLogEntry { OccurredAt = Recent.UtcDateTime, ActorEmail = $"new-{t}@tests.local", ActorRole = "FactoryAdmin", Action = "test.new", EntityType = "test", EntityId = $"new-{t}", FactoryId = factory });
            return Task.CompletedTask;
        });
        using var admin = await TestAccess.ClientIn(Api, R.FactoryAdmin, factory);
        using var outsider = await TestAccess.ClientIn(Api, R.FactoryAdmin, elsewhere);
        await InBothRanges(admin, outsider, "/api/audit?entityType=test", $"old-{t}", $"new-{t}", "entityId");
        Assert.Equal(new[] { $"old-{t}" }, Ids(await Get(admin, $"/api/audit?q=old-{t}"), "entityId"));
        Assert.Empty(Ids(await Get(outsider, $"/api/audit?q={t}"), "entityId"));
    }

    // ─── Factory records ───────────────────────────────────────────────────

    [DockerFact]
    public async Task Factory_records_of_an_earlier_period_are_found_by_date()
    {
        var (factory, line) = await TestAccess.NewFactory(Api, "H");
        var (elsewhere, _) = await TestAccess.NewFactory(Api, "H");
        var t = Tag();
        var (box, device, worker) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var (oldId, newId) = (Guid.NewGuid(), Guid.NewGuid());
        await Seed(async db =>
        {
            db.InboxMailboxes.Add(new InboxMailbox { Id = box, FactoryId = factory, Name = "Orders", Host = "imap.tests.local", Username = $"u-{t}", CreatedByEmail = "t@tests.local", IsActive = false });
            db.Devices.Add(new Device { Id = device, FactoryId = factory, Code = $"R-{t}", Name = "Reader", Category = "RfidReader", CreatedByEmail = "t@tests.local" });
            db.Workers.Add(new WorkerProfile { Id = worker, WorkerNumber = await TestWorkers.NextNumberAsync(db), FactoryId = factory, WorkerCode = $"W-{t}", FullName = "Synthetic worker", LineId = line });
            await db.SaveChangesAsync();
            foreach (var (id, at, uid) in new[] { (oldId, Old, 1L), (newId, Recent, 2L) })
            {
                db.InboxMessages.Add(new InboxMessage { Id = id, FactoryId = factory, MailboxId = box, UidValidity = 1, Uid = uid, Subject = $"Order {uid}", ReceivedAt = at });
                db.ProductionExceptions.Add(new ProductionException { Id = id, FactoryId = factory, Type = "BEHIND_PLAN", DedupeKey = $"{t}-{uid}", LineId = line, Title = "Behind plan", Reason = "r", SuggestedInvestigation = "s",
                    Status = uid == 1 ? "RESOLVED" : "OPEN", DetectedAt = at, LastDetectedAt = at });
                db.AttendanceCorrections.Add(new AttendanceCorrection { Id = id, FactoryId = factory, WorkerId = worker, ProposedCheckIn = at, Reason = "Reader was offline", RequestedByEmail = "t@tests.local", RequestedAt = at });
                db.ProductionCorrections.Add(new ProductionCorrection { Id = id, FactoryId = factory, LineId = line, ProductionDate = DateOnly.FromDateTime(at.UtcDateTime), PiecesDelta = 5, Reason = "Recount", SourceType = "REAL", CreatedByEmail = "t@tests.local" });
                db.RfidReadEvents.Add(new RfidReadEvent { FactoryId = factory, DeviceId = device, CardHash = $"{t}{uid}", CardSuffix = $"000{uid}", Source = "Api", OccurredAt = at, ReceivedAt = at, IdempotencyKey = $"{t}-{uid}", Outcome = "REJECTED", OutcomeCode = "unknown_card", RecordedByEmail = "t@tests.local" });
            }
        });

        using var admin = await TestAccess.ClientIn(Api, R.FactoryAdmin, factory);
        using var outsider = await TestAccess.ClientIn(Api, R.FactoryAdmin, elsewhere);
        foreach (var path in new[] { "/api/inbox/messages", "/api/planning/exceptions", "/api/attendance/corrections", "/api/iot/production/corrections" })
            await InBothRanges(admin, outsider, path, oldId.ToString(), newId.ToString());
        var reads = await Rag.WithDb(Api, db => db.RfidReadEvents.Where(r => r.DeviceId == device).OrderBy(r => r.OccurredAt).Select(r => r.Id).ToListAsync());
        await InBothRanges(admin, outsider, "/api/identity/reads", reads[0].ToString(), reads[1].ToString());
        // The daily working list leaves resolved exceptions out.
        Assert.Equal(new[] { newId.ToString() }, Ids(await Get(admin, "/api/planning/exceptions?status=ACTIVE")));
    }

    [DockerFact]
    public async Task Notifications_and_inquiries_load_past_the_newest_page()
    {
        var person = TestAccess.DbUser(Api, R.FactoryManager);
        var other = TestAccess.DbUser(Api, R.FactoryManager);
        var t = Tag();
        await Seed(db =>
        {
            for (var i = 0; i < 25; i++)
                db.UserNotifications.Add(new UserNotification { UserId = person.Id, Kind = "TEST", Title = $"n{i}", Body = "b", CreatedAt = Old.AddHours(i) });
            db.Inquiries.Add(new Inquiry { Kind = "contact", Name = $"Old {t}", Email = "old@tests.local", Message = "m", CreatedAt = Old.UtcDateTime });
            db.Inquiries.Add(new Inquiry { Kind = "contact", Name = $"New {t}", Email = "new@tests.local", Message = "m", CreatedAt = Recent.UtcDateTime });
            return Task.CompletedTask;
        });

        var first = Ids(await Get(person.Client, "/api/notifications?limit=20"));
        var rest = Ids(await Get(person.Client, $"/api/notifications?limit=20&before={first[^1]}"));
        Assert.Equal((20, 5, 25), (first.Count, rest.Count, first.Concat(rest).Distinct().Count()));
        Assert.Empty(Ids(await Get(other.Client, $"/api/notifications?limit=20&before={first[^1]}")));

        using var admin = Rag.Client(Api, Roles.Admin);
        var names = await Get(admin, $"/api/inquiries?q={t}&{OldDay}");
        Assert.Equal(new[] { $"Old {t}" }, Ids(names, "name"));
        var second = await Get(admin, $"/api/inquiries?q={t}&limit=1&page=2");
        Assert.Equal((2, $"Old {t}"), (second.GetProperty("total").GetInt32(), Ids(second, "name").Single()));
        await Get(person.Client, "/api/inquiries", HttpStatusCode.Forbidden);
    }

    [DockerFact]
    public async Task Medical_history_is_found_by_date_and_stays_private()
    {
        var (factory, line) = await TestAccess.NewFactory(Api, "H");
        var (elsewhere, _) = await TestAccess.NewFactory(Api, "H");
        var t = Tag();
        var worker = Guid.NewGuid();
        var (oldId, newId) = (Guid.NewGuid(), Guid.NewGuid());
        await Seed(async db =>
        {
            db.Workers.Add(new WorkerProfile { Id = worker, WorkerNumber = await TestWorkers.NextNumberAsync(db), FactoryId = factory, WorkerCode = $"W-{t}", FullName = "Synthetic worker", LineId = line });
            await db.SaveChangesAsync();
            foreach (var (id, at) in new[] { (oldId, Old), (newId, Recent) })
                db.Prescriptions.Add(new Prescription { Id = id, Reference = $"RX-{id:N}"[..16], FactoryId = factory, WorkerId = worker, CreatedByEmail = "doc@tests.local", CreatedAt = at, UpdatedAt = at });
        });

        using var doctor = await TestAccess.ClientIn(Api, R.Doctor, factory);
        using var outsider = await TestAccess.ClientIn(Api, R.Doctor, elsewhere);
        await InBothRanges(doctor, outsider, "/api/medical/prescriptions", oldId.ToString(), newId.ToString());

        foreach (var role in new[] { R.FactoryManager, R.HrOfficer, R.Worker })
        {
            using var client = await TestAccess.ClientIn(Api, role, factory);
            await Get(client, $"/api/medical/prescriptions?{OldDay}", HttpStatusCode.Forbidden);
        }
    }

    /// <summary>Each day returns only its own record, whatever the list's order is.</summary>
    private static async Task PicksByDay(HttpClient client, string path, string oldId, string recentId, string key = "id", string fromKey = "from", string toKey = "to")
    {
        var sep = path.Contains('?') ? '&' : '?';
        Assert.Equal(new[] { oldId }, Ids(await Get(client, $"{path}{sep}{fromKey}=2025-03-10&{toKey}=2025-03-10"), key));
        Assert.Equal(new[] { recentId }, Ids(await Get(client, $"{path}{sep}{fromKey}=2026-02-20&{toKey}=2026-02-20"), key));
        Assert.Empty(Ids(await Get(client, $"{path}{sep}{fromKey}=2025-06-01&{toKey}=2025-06-30"), key));
    }

    [DockerFact]
    public async Task Every_medical_list_picks_records_by_date()
    {
        var (factory, line) = await TestAccess.NewFactory(Api, "H");
        var t = Tag();
        var (worker, hospital) = (Guid.NewGuid(), Guid.NewGuid());
        var (oldId, newId) = (Guid.NewGuid(), Guid.NewGuid());
        await Seed(async db =>
        {
            db.Workers.Add(new WorkerProfile { Id = worker, WorkerNumber = await TestWorkers.NextNumberAsync(db), FactoryId = factory, WorkerCode = $"W-{t}", FullName = "Synthetic worker", LineId = line });
            db.Set<Hospital>().Add(new Hospital { Id = hospital, FactoryId = factory, Name = $"Hospital {t}" });
            await db.SaveChangesAsync();
            foreach (var (id, at) in new[] { (oldId, Old), (newId, Recent) })
            {
                var r = $"{id:N}"[..10];
                db.Set<EmergencyIncident>().Add(new EmergencyIncident { Id = id, Reference = $"EM-{r}", FactoryId = factory, WorkerId = worker, Location = "Line", EmergencyType = "FAINTING", ReportedByEmail = "t@tests.local", ReportedAt = at, UpdatedAt = at });
                db.Set<HospitalReferral>().Add(new HospitalReferral { Id = id, Reference = $"RF-{r}", FactoryId = factory, WorkerId = worker, HospitalId = hospital, Reason = "r", ReferredByEmail = "t@tests.local", CreatedAt = at, UpdatedAt = at });
                db.Set<HealthcareComplaint>().Add(new HealthcareComplaint { Id = id, Reference = $"CP-{r}", FactoryId = factory, Kind = "FEEDBACK", Subject = "s", Description = "d", CreatedAt = at, UpdatedAt = at });
                db.Set<OccupationalHealthIncident>().Add(new OccupationalHealthIncident { Id = id, Reference = $"OC-{r}", FactoryId = factory, Kind = "NEAR_MISS", Description = "d", ReportedByEmail = "t@tests.local", OccurredAt = at, CreatedAt = at, UpdatedAt = at });
                db.MedicalFollowUps.Add(new MedicalFollowUp { Id = id, FactoryId = factory, WorkerId = worker, DueDate = DateOnly.FromDateTime(at.UtcDateTime), Reason = "r", CreatedByEmail = "t@tests.local", CreatedAt = at, UpdatedAt = at });
                db.MedicalDocuments.Add(new MedicalDocument { Id = id, Reference = $"MD-{r}", FactoryId = factory, Kind = "MONTHLY_REPORT", Title = "d", CreatedByEmail = "t@tests.local", CreatedAt = at, UpdatedAt = at });
                db.MedicalAuditLog.Add(new MedicalAuditLog { FactoryId = factory, OccurredAt = at, ActorEmail = "t@tests.local", ActorRole = "Doctor", Action = $"test.{t}", EntityType = "test", EntityId = id.ToString() });
            }
        });

        using var doctor = await TestAccess.ClientIn(Api, R.Doctor, factory);
        using var admin = await TestAccess.ClientIn(Api, R.MedicalAdmin, factory);
        foreach (var path in new[] { "emergencies", "referrals", "complaints", "occupational", "follow-ups", "documents", "audit" })
        {
            var query = path == "audit" ? $"/api/medical/audit?action=test.{t}" : $"/api/medical/{path}";
            // Not every list is open to both roles, but each is open to one of them.
            using var probe = await doctor.GetAsync(query);
            Assert.True(probe.StatusCode is HttpStatusCode.OK or HttpStatusCode.Forbidden, $"{path}: {(int)probe.StatusCode}");
            await PicksByDay(probe.StatusCode == HttpStatusCode.OK ? doctor : admin, query, oldId.ToString(), newId.ToString(), path == "audit" ? "entityId" : "id");
        }
        Assert.Empty(Ids(await Get(admin, $"/api/medical/pharmacy/transactions?{OldDay}")));
    }

    [DockerFact]
    public async Task Orders_are_found_by_delivery_date_and_their_documents_by_upload_date()
    {
        var (factory, _) = await TestAccess.NewFactory(Api, "H");
        var (elsewhere, _) = await TestAccess.NewFactory(Api, "H");
        var t = Tag();
        var (oldId, newId, order) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        await Seed(async db =>
        {
            var style = new ProductionStyle { Id = Guid.NewGuid(), FactoryId = factory, Code = $"ST-{t}", Name = "Tee", ApprovedSmv = 12 };
            db.ProductionStyles.Add(style);
            db.Set<MerchOrder>().Add(new MerchOrder { Id = order, FactoryId = factory, Reference = $"MO-{t}", Buyer = "Buyer", BuyerKey = "buyer", BuyerOrderNumber = $"B-{t}", CreatedByEmail = "t@tests.local" });
            await db.SaveChangesAsync();
            foreach (var (id, at) in new[] { (oldId, Old), (newId, Recent) })
            {
                db.ProductionOrders.Add(new ProductionOrder { Id = id, OrderNumber = $"PO-{id:N}"[..16], StyleId = style.Id, Quantity = 100, DueDate = DateOnly.FromDateTime(at.UtcDateTime), FactoryId = factory, CreatedByEmail = "t@tests.local" });
                db.Set<MerchDocument>().Add(new MerchDocument { Id = id, OrderId = order, Type = MerchDocumentType.Other, Title = $"D {at:yyyy}", VersionCount = 1, CreatedAt = at.UtcDateTime, UpdatedAt = at.UtcDateTime, CreatedByEmail = "t@tests.local" });
                await db.SaveChangesAsync();
                db.Set<MerchDocumentVersion>().Add(new MerchDocumentVersion { DocumentId = id, OrderId = order, VersionNumber = 1, StorageKey = $"k/{id:N}", Format = "txt", ContentType = "text/plain", SizeBytes = 1,
                    Sha256 = $"{id:N}{id:N}", UploadedByEmail = "t@tests.local", CreatedAt = at.UtcDateTime, UpdatedAt = at.UtcDateTime });
                await db.SaveChangesAsync();
            }
        });
        using var manager = await TestAccess.ClientIn(Api, R.FactoryAdmin, factory);
        using var outsider = await TestAccess.ClientIn(Api, R.FactoryAdmin, elsewhere);
        await PicksByDay(manager, "/api/production/orders", oldId.ToString(), newId.ToString(), fromKey: "dueFrom", toKey: "dueTo");
        Assert.Empty(Ids(await Get(outsider, "/api/production/orders?dueFrom=2025-03-10&dueTo=2025-03-10")));
        await PicksByDay(manager, "/api/merchandising/documents", oldId.ToString(), newId.ToString());
        Assert.Empty(Ids(await Get(outsider, $"/api/merchandising/documents?{OldDay}")));
    }

    [DockerFact]
    public async Task A_year_of_reports_can_be_read_in_one_request()
    {
        var (factory, _) = await TestAccess.NewFactory(Api, "H");
        using var admin = await TestAccess.ClientIn(Api, R.FactoryAdmin, factory);
        var body = await Get(admin, $"/api/analytics/production?factoryId={factory}&from=2025-01-01&to=2025-12-31");
        Assert.DoesNotContain("was shortened", body.GetRawText());
        await Get(admin, $"/api/analytics/machines?factoryId={factory}&from=2025-01-01&to=2025-12-31");
        await Get(admin, $"/api/analytics/workforce?factoryId={factory}&from=2025-01-01&to=2025-12-31");
    }

    // ─── The other lists of each role ──────────────────────────────────────

    /// <summary>A signed-in person of a new factory, and their user id.</summary>
    private async Task<(HttpClient Client, Guid Id)> Person(string role, Guid factory)
    {
        var client = await TestAccess.ClientIn(Api, role, factory);
        return (client, await Rag.WithDb(Api, db => db.Users.Where(u => u.Factories.Any(f => f.FactoryId == factory) && u.Roles.Any(r => r.RoleId == role)).Select(u => u.Id).SingleAsync()));
    }

    [DockerFact]
    public async Task Floor_alerts_device_history_and_a_persons_activity_are_found_by_date()
    {
        var (factory, line) = await TestAccess.NewFactory(Api, "H");
        var (elsewhere, _) = await TestAccess.NewFactory(Api, "H");
        var t = Tag();
        var device = Guid.NewGuid();
        var (oldId, newId) = (Guid.NewGuid(), Guid.NewGuid());
        var (manager, user) = await Person(R.FactoryManager, factory);
        manager.Dispose();
        await Seed(async db =>
        {
            db.Devices.Add(new Device { Id = device, FactoryId = factory, Code = $"D-{t}", Name = "Sensor", Category = "MachineSensor", LineId = line, CreatedByEmail = "t@tests.local" });
            await db.SaveChangesAsync();
            foreach (var (id, at) in new[] { (oldId, Old), (newId, Recent) })
            {
                db.FloorAlerts.Add(new FloorAlert { Id = $"alert-{id:N}", FactoryId = factory, BodyEn = "Line stopped", BodyBn = "x", Severity = FloorAlertSeverity.Warn, CreatedAt = at.UtcDateTime });
                db.DeviceHeartbeats.Add(new DeviceHeartbeat { DeviceId = device, FactoryId = factory, OccurredAt = at, Source = "Device", RecordedByEmail = "t@tests.local", FirmwareVersion = at.Year.ToString() });
                db.DeviceEvents.Add(new DeviceEvent { DeviceId = device, FactoryId = factory, EventType = "Error", Source = "Device", OccurredAt = at, RecordedByEmail = "t@tests.local", Code = at.Year.ToString() });
            }
            db.AuditLog.Add(new AuditLogEntry { OccurredAt = Old.UtcDateTime, ActorUserId = user, ActorEmail = "t@tests.local", ActorRole = "FactoryManager", Action = "test.old", EntityType = "test", EntityId = t, FactoryId = factory });
            await db.SaveChangesAsync();
            db.AuditLog.Add(new AuditLogEntry { OccurredAt = Recent.UtcDateTime, ActorUserId = user, ActorEmail = "t@tests.local", ActorRole = "FactoryManager", Action = "test.new", EntityType = "test", EntityId = t, FactoryId = factory });
        });
        using var admin = await TestAccess.ClientIn(Api, R.FactoryAdmin, factory);
        using var outsider = await TestAccess.ClientIn(Api, R.FactoryAdmin, elsewhere);

        async Task<List<string>> Alerts(HttpClient who, string query) => Ids((await Get(who, "/api/floor-alerts" + query)).GetProperty("alerts"));
        Assert.Equal(new[] { $"alert-{oldId:N}" }, await Alerts(admin, "?" + OldDay));
        Assert.Equal(new[] { $"alert-{newId:N}" }, await Alerts(admin, "?" + RecentDay));
        Assert.Equal(new[] { $"alert-{newId:N}", $"alert-{oldId:N}" }, await Alerts(admin, ""));
        Assert.Empty(await Alerts(outsider, "?" + OldDay));

        // The whole old day in Dhaka, as the page asks for it.
        const string oldMoments = "from=2025-03-09T18:00:00.000Z&to=2025-03-10T17:59:59.999Z";
        Assert.Equal(new[] { "2025" }, Ids(await Get(admin, $"/api/devices/{device}/heartbeats?{oldMoments}"), "firmwareVersion"));
        Assert.Equal(new[] { "2025" }, Ids(await Get(admin, $"/api/devices/{device}/events?{oldMoments}"), "code"));
        Assert.Equal(2, Ids(await Get(admin, $"/api/devices/{device}/heartbeats")).Count);
        // A time written with a local offset is accepted too.
        Assert.Equal(2, Ids(await Get(admin, $"/api/devices/{device}/heartbeats?from=2025-03-10T00:00:00%2B06:00")).Count);
        Assert.Equal(2, Ids(await Get(admin, $"/api/devices/events?deviceId={device}&from=2025-03-10T00:00:00%2B06:00")).Count);
        await Get(outsider, $"/api/devices/{device}/heartbeats?{oldMoments}", HttpStatusCode.NotFound);

        var activity = $"/api/users/{user}/activity";
        Assert.Equal(new[] { "test.old" }, Ids(await Get(admin, $"{activity}?{OldDay}"), "action"));
        var both = await Get(admin, $"{activity}?to=2026-02-20");
        Assert.Equal(new[] { "test.new", "test.old" }, Ids(both, "action"));
        Assert.Equal(new[] { "test.old" }, Ids(await Get(admin, $"{activity}?to=2026-02-20&before={Ids(both)[0]}"), "action"));
        await Get(outsider, $"{activity}?{OldDay}", HttpStatusCode.NotFound);
    }

    [DockerFact]
    public async Task Assignments_targets_proposals_and_overtime_of_an_earlier_period_are_found()
    {
        var (factory, line) = await TestAccess.NewFactory(Api, "H");
        var (elsewhere, _) = await TestAccess.NewFactory(Api, "H");
        var t = Tag();
        var (dept, station, worker, style) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var (oldId, newId, confirmed, key) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        await Seed(async db =>
        {
            db.Departments.Add(new Department { Id = dept, FactoryId = factory, Code = $"D{t[..4]}", Name = $"Dept {t}" });
            db.ProductionStyles.Add(new ProductionStyle { Id = style, FactoryId = factory, Code = $"ST-{t}", Name = "Tee", ApprovedSmv = 12 });
            db.Workers.Add(new WorkerProfile { Id = worker, WorkerNumber = await TestWorkers.NextNumberAsync(db), FactoryId = factory, WorkerCode = $"W-{t}", FullName = "Synthetic worker", LineId = line });
            await db.SaveChangesAsync();
            db.Workstations.Add(new Workstation { Id = station, FactoryId = factory, DepartmentId = dept, LineId = line, Code = $"T-{t[..3]}", Capacity = 2, Position = 1 });
            await db.SaveChangesAsync();
            // Ten days in March 2025; then from 20 February 2026 with no end.
            db.Assignments.Add(new WorkstationAssignment { Id = oldId, WorkerId = worker, FactoryId = factory, DepartmentId = dept, LineId = line, WorkstationId = station, StartAt = Old.AddDays(-5), EndAt = Old.AddDays(5), Status = "Ended", AssignedByEmail = "t@tests.local" });
            db.Assignments.Add(new WorkstationAssignment { Id = newId, WorkerId = worker, FactoryId = factory, DepartmentId = dept, LineId = line, WorkstationId = station, StartAt = Recent, AssignedByEmail = "t@tests.local" });
            db.ProductionTargets.Add(new ProductionTarget { Id = oldId, TargetKey = key, Revision = 1, IsSuperseded = true, Level = "LINE", Period = "DAILY", FactoryId = factory, LineId = line, Quantity = 100, EffectiveFrom = new(2025, 3, 1), EffectiveTo = new(2025, 12, 31), ApprovalStatus = "NOT_REQUIRED", CreatedByEmail = "t@tests.local" });
            db.ProductionTargets.Add(new ProductionTarget { Id = newId, TargetKey = key, Revision = 2, Level = "LINE", Period = "DAILY", FactoryId = factory, LineId = line, Quantity = 200, EffectiveFrom = new(2026, 1, 1), ApprovalStatus = "NOT_REQUIRED", CreatedByEmail = "t@tests.local" });
            foreach (var (id, at) in new[] { (oldId, Old), (newId, Recent) })
                db.BalanceProposals.Add(new LineBalanceProposal { Id = id, Reference = $"BP-{id:N}"[..14], LineId = line, StyleId = style, Workstations = 5, InputHash = "h", ResultJson = "{}", CreatedAt = at.UtcDateTime, CreatedByEmail = "t@tests.local" });
            foreach (var (id, at, payable) in new[] { (oldId, Old, (int?)null), (newId, Recent, null), (confirmed, Recent.AddDays(1), 60) })
                db.OvertimeRequests.Add(new OvertimeRequest { Id = id, FactoryId = factory, WorkerId = worker, LineId = line, WorkDate = DateOnly.FromDateTime(at.UtcDateTime), PlannedStart = at, PlannedEnd = at.AddHours(1), RequestedMinutes = 60, Reason = "Order", Status = "Completed", PayableMinutes = payable, RequestedByEmail = "t@tests.local" });
        });
        using var admin = await TestAccess.ClientIn(Api, R.FactoryAdmin, factory);
        using var outsider = await TestAccess.ClientIn(Api, R.FactoryAdmin, elsewhere);
        var (o, n) = (oldId.ToString(), newId.ToString());
        foreach (var path in new[] { $"/api/workstations/{station}/assignments", $"/api/workers/{worker}/assignments" })
        {
            await PicksByDay(admin, path, o, n);
            Assert.Equal(new[] { n }, Ids(await Get(admin, $"{path}?from=2026-03-01&to=2026-03-01"))); // still open then
            Assert.Equal(new[] { n, o }, Ids(await Get(admin, path)));
            await Get(outsider, $"{path}?{OldDay}", HttpStatusCode.NotFound);
        }
        // A target replaced since is still the one that counted in its own period.
        var targets = $"/api/planning/targets?factoryId={factory}";
        Assert.Equal(new[] { o }, Ids(await Get(admin, $"{targets}&{OldDay}")));
        Assert.Equal(new[] { n }, Ids(await Get(admin, $"{targets}&{RecentDay}")));
        Assert.Equal(new[] { n }, Ids(await Get(admin, targets)));
        Assert.Empty(Ids(await Get(outsider, $"/api/planning/targets?{OldDay}")));

        await InBothRanges(admin, outsider, "/api/production/balance/proposals", o, n);

        Assert.Equal(new[] { n, o }, Ids(await Get(admin, "/api/overtime?status=Completed&unconfirmed=true")));
        Assert.Equal(3, Ids(await Get(admin, "/api/overtime?status=Completed")).Count);
    }

    [DockerFact]
    public async Task Checkups_awareness_and_one_workers_health_record_are_found_by_date()
    {
        var (factory, line) = await TestAccess.NewFactory(Api, "H");
        var t = Tag();
        var worker = Guid.NewGuid();
        var (oldId, newId) = (Guid.NewGuid(), Guid.NewGuid());
        var (self, user) = await Person(R.Worker, factory);
        await Seed(async db =>
        {
            db.Workers.Add(new WorkerProfile { Id = worker, WorkerNumber = await TestWorkers.NextNumberAsync(db), FactoryId = factory, WorkerCode = $"W-{t}", FullName = "Synthetic worker", LineId = line, UserId = user });
            await db.SaveChangesAsync();
            foreach (var (id, at) in new[] { (oldId, Old), (newId, Recent) })
            {
                var day = DateOnly.FromDateTime(at.UtcDateTime);
                var r = $"{id:N}"[..10];
                db.CheckupCampaigns.Add(new HealthCheckupCampaign { Id = id, FactoryId = factory, Title = $"Check {r}", Kind = "GENERAL", StartDate = day.AddDays(-2), EndDate = day.AddDays(2), CreatedByEmail = "t@tests.local" });
                db.AwarenessCampaigns.Add(new HealthAwarenessCampaign { Id = id, FactoryId = factory, Title = $"Talk {r}", Category = "HYGIENE", SessionDate = day, CreatedByEmail = "t@tests.local" });
                db.MedicalVisits.Add(new MedicalVisit { Id = id, Reference = $"MV-{r}", FactoryId = factory, WorkerId = worker, ArrivedAt = at, ChiefComplaint = "Headache", RegisteredByEmail = "t@tests.local", CreatedAt = at, UpdatedAt = at });
                db.Prescriptions.Add(new Prescription { Id = id, Reference = $"RX-{r}", FactoryId = factory, WorkerId = worker, Status = "FINALIZED", FinalizedAt = at, PrescriberEmail = "doc@tests.local", CreatedByEmail = "doc@tests.local", CreatedAt = at, UpdatedAt = at });
                db.Set<HealthcareComplaint>().Add(new HealthcareComplaint { Id = id, Reference = $"CP-{r}", FactoryId = factory, WorkerId = worker, Kind = "FEEDBACK", Subject = "s", Description = "d", CreatedAt = at, UpdatedAt = at });
            }
        });
        using var doctor = await TestAccess.ClientIn(Api, R.Doctor, factory);
        using var medical = await TestAccess.ClientIn(Api, R.MedicalAdmin, factory);
        var (o, n) = (oldId.ToString(), newId.ToString());
        await PicksByDay(medical, "/api/medical/checkups/campaigns", o, n);
        await PicksByDay(medical, "/api/medical/awareness/sessions", o, n);

        var record = $"/api/medical/profiles/{worker}";
        foreach (var list in new[] { "visits", "prescriptions" })
        {
            Assert.Equal(new[] { o }, Ids((await Get(doctor, $"{record}?{OldDay}")).GetProperty(list)));
            Assert.Equal(new[] { n }, Ids((await Get(doctor, $"{record}?{RecentDay}")).GetProperty(list)));
            Assert.Equal(new[] { n, o }, Ids((await Get(doctor, record)).GetProperty(list)));
        }
        using (var hr = await TestAccess.ClientIn(Api, R.HrOfficer, factory))
            await Get(hr, $"{record}?{OldDay}", HttpStatusCode.Forbidden);

        using (self)
            foreach (var list in new[] { "prescriptions", "complaints" })
            {
                Assert.Equal(new[] { o }, Ids((await Get(self, $"/api/medical/me?{OldDay}")).GetProperty(list)));
                Assert.Equal(new[] { n, o }, Ids((await Get(self, "/api/medical/me")).GetProperty(list)));
            }
    }

    [DockerFact]
    public async Task Document_runs_ai_usage_and_excel_analyses_of_an_earlier_period_are_found()
    {
        var (factory, _) = await TestAccess.NewFactory(Api, "H");
        var (elsewhere, _) = await TestAccess.NewFactory(Api, "H");
        var (oldId, newId) = (Guid.NewGuid(), Guid.NewGuid());
        var (admin, user) = await Person(R.FactoryAdmin, factory);
        await Seed(db =>
        {
            foreach (var (id, at) in new[] { (oldId, Old), (newId, Recent) })
            {
                var day = DateOnly.FromDateTime(at.UtcDateTime);
                db.DocumentScheduleRuns.Add(new DocumentScheduleRun { Id = id, FactoryId = factory, TypeCode = "DAILY_PRODUCTION_REPORT", PeriodFrom = day, PeriodTo = day, Status = "NO_DATA", FirstAttemptAt = at, LastAttemptAt = at });
                db.AiApiUsage.Add(new AiApiUsage { FactoryId = factory, OccurredAt = at, Purpose = $"p{at.Year}", Provider = "test", Model = "test", Outcome = "ok", Attempts = 1 });
                db.ExcelAiSessions.Add(new ExcelAiSession { Id = id, FactoryId = factory, UserId = user, UserEmail = "t@tests.local", Title = $"Analysis {at.Year}", CreatedAt = at, LastActiveAt = at });
            }
            return Task.CompletedTask;
        });
        using var outsider = await TestAccess.ClientIn(Api, R.FactoryAdmin, elsewhere);
        using (admin)
        {
            var f = $"factoryId={factory}";
            var runs = $"/api/documents/schedule-runs?{f}";
            Assert.Equal(new[] { oldId.ToString() }, Ids((await Get(admin, $"{runs}&{OldDay}")).GetProperty("runs")));
            Assert.Equal(new[] { newId.ToString(), oldId.ToString() }, Ids((await Get(admin, $"{runs}&from=2025-01-01")).GetProperty("runs")));
            Assert.Equal(1, (await Get(admin, $"/api/documents/ai-usage?{f}&{OldDay}")).GetProperty("calls").GetInt32());
            Assert.Equal(2, (await Get(admin, $"/api/documents/ai-usage?{f}&to=2026-02-20")).GetProperty("calls").GetInt32());
            await Get(outsider, $"{runs}&{OldDay}", HttpStatusCode.NotFound);
            await InBothRanges(admin, null, $"/api/excel-ai/sessions?{f}", oldId.ToString(), newId.ToString());
        }
    }
}
