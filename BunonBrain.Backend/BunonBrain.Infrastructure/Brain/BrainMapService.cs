using BunonBrain.Application.Dtos.Access;
using BunonBrain.Application.Abstractions.Interfaces;
using BunonBrain.Application.Access;
using BunonBrain.Application.Dtos.Brain;
using BunonBrain.Application.ExcelAi;
using BunonBrain.Domain.Entities;
using BunonBrain.Domain.Enums;
using BunonBrain.Infrastructure.Documents;
using BunonBrain.Infrastructure.Persistence;
using BunonBrain.Infrastructure.Production;
using BunonBrain.Infrastructure.Qc;
using Microsoft.EntityFrameworkCore;

namespace BunonBrain.Infrastructure.Brain;

public interface IBrainMapService
{
    Task<AccessResult<BrainMapResponse>> MapAsync(AccessContext caller, Guid? factoryId, CancellationToken ct);
}

/// <summary>
/// The whole platform drawn as one brain, like a human one: senses (cameras,
/// machines, attendance readers, documents), memory (the knowledge base and
/// the factory's records), thinking (the assistant, the agents, Excel AI,
/// production and planning rules), actions (approvals, alerts, the medical
/// centre) and the guard (access control and the audit log). Every region
/// is read live from the company's own records. A region the caller may not
/// open is returned "locked", without numbers; the feed only carries
/// signals from regions the caller can open. A line-scoped caller (Production
/// Supervisor) gets the line-keyed numbers and signals of their own lines only.
/// Nothing is written.
/// </summary>
public sealed class BrainMapService : IBrainMapService
{
    public const int WindowDays = 7;
    private const int FeedPerSource = 4;
    private const int FeedSize = 20;
    /// <summary>Health-private counts below this are shown as "fewer than 3".</summary>
    public const int SmallCount = 3;

    private readonly BunonBrainDbContext _db;
    private readonly IPyRagClient _rag;
    private readonly QcOptions _qc;
    private readonly ExcelAiOptions _excel;
    private readonly DocumentAiClient _ai;

    private readonly ReadLanes? _lanes;

    /// <param name="lanes">Optional (DI gives them): the region counts and each feed source are read side by side.</param>
    public BrainMapService(BunonBrainDbContext db, IPyRagClient rag, QcOptions qc, ExcelAiOptions excel, DocumentAiClient ai, ReadLanes? lanes = null)
    { _db = db; _rag = rag; _qc = qc; _excel = excel; _ai = ai; _lanes = lanes; }

    private sealed record Def(string Id, string Name, string Lobe, string Organ, string What, string[] Ai, string[] Reads, string[] Produces,
        string Permission, string Href, string Unit, bool Private = false);

    private sealed record Stat(long Week, long Total, DateTimeOffset? Last, bool Off = false);

    /// <summary>The regions, in reading order (senses → memory → thinking → actions → guard).</summary>
    private IReadOnlyList<Def> Regions()
    {
        var o = _rag.Options;
        var vision = _qc.Mode == QcOptions.ModeNone ? "Vision AI (not configured)" : $"Vision AI ({_qc.VisionModel ?? _qc.Mode})";
        var rag = $"RAG answers ({o.LlmModel})";
        return new Def[]
        {
            new("qc-camera", "QC camera", "sense", "Eyes",
                "Looks at every garment the QC camera sees, names it and boxes the defects.",
                new[] { vision }, new[] { "Garment photos" }, new[] { "Defects with boxes and severity", "Major/critical defect alerts", "QC inspection records" },
                Permissions.QcView, "/app/vision", "inspections"),
            new("floor-cameras", "Floor cameras & monitoring", "sense", "Eyes on the floor",
                "Camera and sensor events from the floor: people at workstations, idle stations, safety events.",
                new[] { "Camera AI events", "Alert rules" }, new[] { "Camera events", "RFID reads" }, new[] { "Monitoring alerts for review" },
                Permissions.MonitoringView, "/app/monitoring", "events"),
            new("machines", "Machines & IoT devices", "sense", "Nerves",
                "Every connected device reports its heartbeat, so the brain knows which machines and readers are alive.",
                new[] { "Connection and heartbeat rules" }, new[] { "Device heartbeats", "Machine state" }, new[] { "Offline / maintenance status", "Readings for the Maintenance agent" },
                Permissions.DevicesView, "/app/integrations", "devices seen"),
            new("attendance", "Attendance card readers", "sense", "Touch",
                "Every card punch at the gate and the lines: who is in, late, on break or working overtime.",
                new[] { "Attendance and overtime rules" }, new[] { "Card punches" }, new[] { "Attendance sessions", "Lateness and overtime counts" },
                Permissions.AttendanceView, "/app/attendance", "punches"),
            new("production-output", "Hourly production output", "sense", "Heartbeat",
                "Each line's hourly output, rework, rejects and downtime as they are recorded.",
                new[] { "Validation rules" }, new[] { "Hourly output entries", "Machine counters" }, new[] { "Output vs plan per line" },
                Permissions.ProductionView, "/app/production", "hourly records"),
            new("documents", "Documents & e-mail inbox", "sense", "Ears",
                "Factory documents of every department and the e-mails that arrive with attachments.",
                new[] { "Document AI summaries", "Missing-document checks" }, new[] { "Forms, uploads, e-mails" }, new[] { "Documents for approval", "Summaries", "Reminders" },
                Permissions.DocumentsView, "/app/documents", "documents and e-mails"),
            new("merchandising", "Buyer orders & tech packs", "sense", "Reading",
                "Purchase orders, tech packs and buyer instructions: the AI pulls the values out, a person confirms them.",
                new[] { "Document extraction AI", "Conflict checks" }, new[] { "PO and tech-pack files" }, new[] { "Confirmed order values", "Conflicts to resolve" },
                Permissions.MerchandisingView, "/app/merchandising", "document versions"),

            new("knowledge", "Knowledge base", "memory", "Long-term memory",
                "Your manuals, SOPs and compliance documents, split into passages and indexed so every answer can cite them.",
                new[] { $"Embeddings ({o.EmbeddingModel})", $"Vector search ({o.Collection})" }, new[] { "Manuals, SOPs, PDFs" }, new[] { "Cited passages for every answer" },
                Permissions.KnowledgeView, "/app/knowledge", "documents"),
            new("store", "Store stock", "memory", "Working memory: materials",
                "Every receipt and issue of fabric, trims and accessories; stock is always the sum of its movements.",
                new[] { "Reorder-level rules" }, new[] { "Goods received, issues" }, new[] { "Stock on hand", "Low-stock readings for the Store agent" },
                Permissions.InventoryView, "/app/inventory", "stock movements"),

            new("ask", "Ask the assistant", "think", "Language",
                "Anyone can ask a question in English or Bangla; the answer comes only from your documents, with citations.",
                new[] { rag }, new[] { "A question", "The knowledge base" }, new[] { "An answer with sources" },
                Permissions.KnowledgeView, "/app/ask", "questions"),
            new("agents", "AI agents", "think", "Decision-making",
                "Eight agents (line, maintenance, manager, merchandising, planning, store, quality, workforce) read their part of the factory and propose what to do.",
                new[] { rag }, new[] { "Readings from every sense and memory region" }, new[] { "Insights", "Approvals for medium/high risk", "Floor alerts" },
                Permissions.KnowledgeView, "/app/agents", "findings"),
            new("excel-ai", "Excel AI analyst", "think", "Calculation",
                "Chat with the factory's data and uploaded sheets; every number is checked before it is shown, and changes go to Approvals.",
                new[] { "LLM with checked tools", "Allocation, reconciliation and delay-risk skills" }, new[] { "Factory data", "Uploaded Excel / CSV" }, new[] { "Checked answers, charts, exports", "Draft plan changes for approval" },
                Permissions.ExcelAiView, "/app/excel-ai", "analyses"),
            new("production-analysis", "Production analysis", "think", "Pattern recognition",
                "Compares output with plan, finds the bottleneck operation and raises exceptions when a line falls behind.",
                new[] { "Line-balance and bottleneck rules", "Delay-risk forecast" }, new[] { "Hourly output", "Targets", "Time study" }, new[] { "Production exceptions", "Orders at risk" },
                Permissions.ProductionView, "/app/production", "exceptions"),
            new("planning", "Production planning", "think", "Planning",
                "Places orders on lines within capacity and builds the daily plan that targets come from.",
                new[] { "Capacity and allocation rules" }, new[] { "Orders", "Line capacity", "Styles (SMV)" }, new[] { "Line allocations", "Daily plans and targets" },
                Permissions.PlanningView, "/app/planning", "allocations and plans"),

            new("approvals", "Approvals", "act", "Conscience",
                "Nothing risky happens on its own: agent proposals, plan changes and documents wait here until a person decides.",
                new[] { "Risk tiers", "Separation of duties" }, new[] { "Proposals from agents, Excel AI and planners" }, new[] { "Approved or rejected actions" },
                Permissions.ApprovalsView, "/app/approvals", "requests"),
            new("alerts", "Alerts & notifications", "act", "Voice",
                "Tells the right person at once: floor alerts from agents and the QC camera, and in-app notifications.",
                new[] { "Routing by role and line" }, new[] { "Findings, defects, decisions" }, new[] { "Floor alerts", "Notifications" },
                Permissions.NotificationsView, "/app/activity", "alerts and notifications"),
            new("medical", "Medical centre", "act", "Heart",
                "The factory clinic: visits, emergencies, medicines and checkups. Private: the brain only ever sees anonymised counts.",
                new[] { "Privacy rules (small groups hidden)" }, new[] { "Clinic visits and emergencies" }, new[] { "Care for workers", "Anonymised health counts" },
                Permissions.MedicalReportsAggregate, "/app/medical", "clinic visits", Private: true),

            new("guard", "Access control & audit log", "guard", "Immune system",
                "Checks every request against the person's role, factory and line, and writes every decision to an append-only log.",
                new[] { "23 roles, permission checks on every request" }, new[] { "Every request and decision" }, new[] { "Audit trail" },
                Permissions.AuditView, "/app/audit", "audited actions"),
        };
    }

    /// <summary>How the regions connect through the core.</summary>
    private static readonly (string From, string To, string Label)[] Wiring =
    {
        ("qc-camera", "core", "garment photos"),
        ("floor-cameras", "core", "camera events"),
        ("machines", "core", "heartbeats"),
        ("attendance", "core", "card punches"),
        ("production-output", "core", "hourly output"),
        ("documents", "core", "documents & e-mails"),
        ("merchandising", "core", "PO & tech-pack values"),
        ("knowledge", "core", "cited passages"),
        ("store", "core", "stock movements"),
        ("core", "ask", "question + passages"),
        ("core", "agents", "readings + passages"),
        ("core", "excel-ai", "factory data"),
        ("core", "production-analysis", "output vs plan"),
        ("core", "planning", "orders & capacity"),
        ("agents", "approvals", "proposals"),
        ("agents", "alerts", "floor alerts"),
        ("excel-ai", "approvals", "draft plan changes"),
        ("planning", "approvals", "plans to approve"),
        ("production-analysis", "alerts", "exceptions"),
        ("qc-camera", "alerts", "major defects"),
        ("medical", "core", "anonymised counts"),
        ("approvals", "guard", "decisions"),
    };

    public async Task<AccessResult<BrainMapResponse>> MapAsync(AccessContext caller, Guid? factoryId, CancellationToken ct)
    {
        var factory = await ResolveFactoryAsync(caller, factoryId, ct);
        if (factory is null) return AccessResult<BrainMapResponse>.NotFound("factory_not_found", "Factory not found.");
        var fid = factory.Id;
        var since = DateTimeOffset.UtcNow.AddDays(-WindowDays);
        var sinceUtc = since.UtcDateTime;
        var sinceDay = DateOnly.FromDateTime(sinceUtc);

        // Line-keyed records follow the caller's lines (null: every line of the company).
        IQueryable<string>? mine = caller.IsLineScoped ? ProductionScope.LineIds(_db, caller, fid) : null;

        var defs = Regions();
        // The region counts (on the request's context: the first part) and the recent signals, side by side.
        var r = ReadLanes.Start(_lanes, _db, ct);
        var statsT = r.Run(_ => StatsAsync(defs.Where(d => caller.Has(d.Permission)).Select(d => d.Id), fid, mine, since, sinceUtc, sinceDay, ct));
        var feedT = FeedAsync(r, caller, fid, sinceUtc, since, ct);
        await Task.WhenAll(statsT, feedT);
        var stats = statsT.Result;
        var regions = new List<BrainRegion>();
        foreach (var d in defs)
        {
            var roles = AccessCatalog.AllRoles.Where(r => r.Permissions.Contains(d.Permission)).Select(r => r.Id).ToList();
            if (!caller.Has(d.Permission))
            {
                regions.Add(Region(d, roles, "locked", null));
                continue;
            }
            var stat = stats.GetValueOrDefault(d.Id) ?? new Stat(0, 0, null);
            var status = stat.Off ? "off" : stat.Week > 0 ? "live" : "idle";
            if (d.Private && stat.Week is > 0 and < SmallCount) stat = stat with { Week = SmallCount - 1 }; // shown as "fewer than 3"
            regions.Add(Region(d, roles, status, stat));
        }

        var open = regions.Where(r => r.Status != "locked").ToDictionary(r => r.Id);
        var flows = Wiring.Select(w =>
        {
            var source = w.From == "core" ? w.To : w.From;
            return new BrainFlow(w.From, w.To, w.Label, open.TryGetValue(source, out var r) ? r.Week : null);
        }).ToList();

        var core = new BrainCore("BunonBrain core", Models(), regions.Count, regions.Count(r => r.Status == "live"),
            regions.Where(r => r.Status != "locked" && !r.Private).Sum(r => r.Week ?? 0));

        var feed = feedT.Result;

        var roleViews = AccessCatalog.AllRoles.OrderByDescending(r => r.Rank).Select(r =>
        {
            var reach = defs.Where(d => r.Permissions.Contains(d.Permission)).Select(d => d.Id).ToList();
            var kind = reach.Count == 0 ? "none" : reach.Count >= defs.Count / 2 ? "full" : reach.Count <= 1 ? "own" : "department";
            return new BrainRoleView(r.Id, r.Name, kind, reach);
        }).ToList();

        return AccessResult<BrainMapResponse>.Ok(new BrainMapResponse(fid, factory.Code, factory.Name, DateTimeOffset.UtcNow,
            $"last {WindowDays} days", core, regions, flows, feed, roleViews));
    }

    private static BrainRegion Region(Def d, IReadOnlyList<string> roles, string status, Stat? s) => new(
        d.Id, d.Name, d.Lobe, d.Organ, d.What, d.Ai, d.Reads, d.Produces, d.Permission, roles, d.Href, status,
        s?.Week, s is null || d.Private ? null : s.Total, d.Unit, d.Private ? null : s?.Last, d.Private);

    private IReadOnlyList<BrainModel> Models()
    {
        var o = _rag.Options;
        // The model set in Settings → AI (Excel AI, Documents, Inbox, Medical insights) is not the RAG service's.
        var settingsLlm = _ai.Status();
        return new[]
        {
            new BrainModel(o.LlmModel, "LLM", "Ask answers and agents (through the knowledge base)", "on"),
            new BrainModel(settingsLlm.Configured ? settingsLlm.Model! : "Language model (not set)", "LLM",
                "Excel AI, Documents, Inbox and Medical insights (Settings → AI)", settingsLlm.Configured ? "on" : "off"),
            new BrainModel(o.EmbeddingModel, "Embeddings", $"Indexing the knowledge base ({o.Collection})", "on"),
            new BrainModel(string.IsNullOrWhiteSpace(_qc.VisionModel) ? "Vision AI" : _qc.VisionModel, "Vision", "QC camera: naming garments and boxing defects", _qc.Mode == QcOptions.ModeNone ? "off" : "on"),
            new BrainModel("Excel AI tools", "LLM + checked tools", "Analysis of factory data and sheets", _excel.Enabled ? "on" : "off"),
            new BrainModel("Factory rules", "Rules", "Line balance, delay risk, capacity, attendance, stock and privacy rules", "on"),
        };
    }

    // ── Live numbers per region (one company) ───────────────────────────────

    /// <summary>One region's numbers as the database returns them; the last time comes from whichever column fits its table.</summary>
    private sealed class StatRow
    {
        public string Id { get; set; } = "";
        public int Week { get; set; }
        public int Total { get; set; }
        public DateTime? LastUtc { get; set; }
        public DateTimeOffset? Last { get; set; }
        public DateTimeOffset? Last2 { get; set; }
    }

    /// <summary>
    /// The numbers of every region in <paramref name="ids"/>, in ONE database round trip:
    /// each region is a row of scalar subqueries, and the rows are joined with UNION ALL.
    /// (One query per number meant about 60 round trips: some 16 seconds from Render to Supabase.)
    /// </summary>
    private async Task<Dictionary<string, Stat>> StatsAsync(IEnumerable<string> ids, Guid fid, IQueryable<string>? mine, DateTimeOffset since, DateTime sinceUtc, DateOnly sinceDay, CancellationToken ct)
    {
        IQueryable<StatRow>? all = null;
        foreach (var id in ids)
        {
            if (RowOf(id, fid, mine, since, sinceUtc, sinceDay) is not { } row) continue;
            all = all is null ? row : all.Concat(row);
        }
        var rows = all is null ? new List<StatRow>() : await all.ToListAsync(ct);
        return rows.ToDictionary(r => r.Id, r => new Stat(r.Week, r.Total,
            Max(Max(r.LastUtc is { } t ? Utc(t) : null, r.Last), r.Last2),
            Off: (r.Id == "qc-camera" && _qc.Mode == QcOptions.ModeNone) || (r.Id == "excel-ai" && !_excel.Enabled)));
    }

    /// <summary>One region's row (null for a region without numbers). The single company row carries the subqueries.</summary>
    private IQueryable<StatRow>? RowOf(string id, Guid fid, IQueryable<string>? mine, DateTimeOffset since, DateTime sinceUtc, DateOnly sinceDay)
    {
        var one = _db.Factories.AsNoTracking().Where(f => f.Id == fid);
        switch (id)
        {
            case "qc-camera":
            {
                var q = _db.QcInspections.Where(x => x.FactoryId == fid);
                if (mine is not null) q = q.Where(x => x.LineId != null && mine.Contains(x.LineId));
                return one.Select(_ => new StatRow { Id = "qc-camera", Week = q.Count(x => x.CreatedAt >= sinceUtc), Total = q.Count(),
                    LastUtc = q.Max(x => (DateTime?)x.CreatedAt), Last = null, Last2 = null });
            }
            case "floor-cameras":
            {
                var q = _db.MonitoringEvents.Where(x => x.FactoryId == fid);
                if (mine is not null) q = q.Where(x => x.LineId != null && mine.Contains(x.LineId));
                return one.Select(_ => new StatRow { Id = "floor-cameras", Week = q.Count(x => x.OccurredAt >= since), Total = q.Count(),
                    LastUtc = null, Last = q.Max(x => (DateTimeOffset?)x.OccurredAt), Last2 = null });
            }
            case "machines":
            {
                var q = _db.Devices.Where(x => x.FactoryId == fid && x.Status != "Disabled");
                return one.Select(_ => new StatRow { Id = "machines", Week = q.Count(x => x.LastSeenAt >= since), Total = q.Count(),
                    LastUtc = null, Last = q.Max(x => x.LastSeenAt), Last2 = null });
            }
            case "attendance":
            {
                var q = _db.AttendanceEvents.Where(x => x.FactoryId == fid);
                return one.Select(_ => new StatRow { Id = "attendance", Week = q.Count(x => x.OccurredAt >= since), Total = q.Count(),
                    LastUtc = null, Last = q.Max(x => (DateTimeOffset?)x.OccurredAt), Last2 = null });
            }
            case "production-output":
            {
                var lines = mine ?? _db.ProductionLines.Where(l => l.FactoryId == fid).Select(l => l.Id);
                var q = _db.ProductionOutputEvents.Where(x => !x.IsSuperseded && lines.Contains(x.LineId));
                return one.Select(_ => new StatRow { Id = "production-output", Week = q.Count(x => x.RecordedAt >= sinceUtc), Total = q.Count(),
                    LastUtc = q.Max(x => (DateTime?)x.RecordedAt), Last = null, Last2 = null });
            }
            case "documents":
            {
                var d = _db.FactoryDocuments.Where(x => x.FactoryId == fid);
                var m = _db.InboxMessages.Where(x => x.FactoryId == fid);
                return one.Select(_ => new StatRow { Id = "documents",
                    Week = d.Count(x => x.CreatedAt >= since) + m.Count(x => x.ReceivedAt >= since), Total = d.Count() + m.Count(),
                    LastUtc = null, Last = d.Max(x => (DateTimeOffset?)x.CreatedAt), Last2 = m.Max(x => (DateTimeOffset?)x.ReceivedAt) });
            }
            case "merchandising":
            {
                var orders = _db.MerchOrders.Where(o => o.FactoryId == fid).Select(o => o.Id);
                var q = _db.MerchDocumentVersions.Where(v => orders.Contains(v.OrderId));
                return one.Select(_ => new StatRow { Id = "merchandising", Week = q.Count(x => x.CreatedAt >= sinceUtc), Total = q.Count(),
                    LastUtc = q.Max(x => (DateTime?)x.CreatedAt), Last = null, Last2 = null });
            }
            case "knowledge":
            {
                var q = _db.ManualDocuments.AsQueryable();
                return one.Select(_ => new StatRow { Id = "knowledge", Week = q.Count(x => x.CreatedAt >= sinceUtc), Total = q.Count(),
                    LastUtc = q.Max(x => (DateTime?)x.CreatedAt), Last = null, Last2 = null });
            }
            case "store":
            {
                var q = _db.StockMovements.Where(x => x.FactoryId == fid);
                return one.Select(_ => new StatRow { Id = "store", Week = q.Count(x => x.MovementDate >= sinceDay), Total = q.Count(),
                    LastUtc = null, Last = q.Max(x => (DateTimeOffset?)x.RecordedAt), Last2 = null });
            }
            case "ask":
            {
                var users = _db.UserFactories.Where(u => u.FactoryId == fid).Select(u => u.UserId);
                var convs = _db.AskConversations.Where(c => users.Contains(c.UserId)).Select(c => c.Id);
                var q = _db.AskMessages.Where(m => convs.Contains(m.ConversationId));
                return one.Select(_ => new StatRow { Id = "ask", Week = q.Count(x => x.CreatedAt >= since), Total = q.Count(),
                    LastUtc = null, Last = q.Max(x => (DateTimeOffset?)x.CreatedAt), Last2 = null });
            }
            case "agents":
            {
                var q = _db.Insights.Where(x => x.FactoryId == fid);
                return one.Select(_ => new StatRow { Id = "agents", Week = q.Count(x => x.CreatedAt >= sinceUtc), Total = q.Count(),
                    LastUtc = q.Max(x => (DateTime?)x.CreatedAt), Last = null, Last2 = null });
            }
            case "excel-ai":
            {
                var q = _db.ExcelAiRuns.Where(x => x.FactoryId == fid);
                return one.Select(_ => new StatRow { Id = "excel-ai", Week = q.Count(x => x.StartedAt >= since), Total = q.Count(),
                    LastUtc = null, Last = q.Max(x => (DateTimeOffset?)x.StartedAt), Last2 = null });
            }
            case "production-analysis":
            {
                var q = _db.ProductionExceptions.Where(x => x.FactoryId == fid);
                if (mine is not null) q = q.Where(x => x.LineId != null && mine.Contains(x.LineId));
                return one.Select(_ => new StatRow { Id = "production-analysis", Week = q.Count(x => x.DetectedAt >= since), Total = q.Count(),
                    LastUtc = null, Last = q.Max(x => (DateTimeOffset?)x.LastDetectedAt), Last2 = null });
            }
            case "planning":
            {
                var a = _db.ProductionAllocations.Where(x => x.FactoryId == fid);
                var p = _db.DailyProductionPlans.Where(x => x.FactoryId == fid);
                return one.Select(_ => new StatRow { Id = "planning",
                    Week = a.Count(x => x.CreatedAt >= since) + p.Count(x => x.CreatedAt >= since), Total = a.Count() + p.Count(),
                    LastUtc = null, Last = a.Max(x => (DateTimeOffset?)x.UpdatedAt), Last2 = p.Max(x => (DateTimeOffset?)x.UpdatedAt) });
            }
            case "approvals":
            {
                var q = _db.Approvals.Where(x => x.FactoryId == fid);
                return one.Select(_ => new StatRow { Id = "approvals", Week = q.Count(x => x.CreatedAt >= sinceUtc), Total = q.Count(),
                    LastUtc = q.Max(x => (DateTime?)x.CreatedAt), Last = null, Last2 = null });
            }
            case "alerts":
            {
                var a = _db.FloorAlerts.Where(x => x.FactoryId == fid);
                var n = _db.UserNotifications.Where(x => x.FactoryId == fid);
                return one.Select(_ => new StatRow { Id = "alerts",
                    Week = a.Count(x => x.CreatedAt >= sinceUtc) + n.Count(x => x.CreatedAt >= since), Total = a.Count() + n.Count(),
                    LastUtc = a.Max(x => (DateTime?)x.CreatedAt), Last = n.Max(x => (DateTimeOffset?)x.CreatedAt), Last2 = null });
            }
            case "medical":
            {
                // Anonymised: only this week's count, never a total or a date.
                var q = _db.MedicalVisits.Where(x => x.FactoryId == fid);
                return one.Select(_ => new StatRow { Id = "medical", Week = q.Count(x => x.ArrivedAt >= since), Total = 0,
                    LastUtc = null, Last = null, Last2 = null });
            }
            case "guard":
            {
                var q = _db.AuditLog.Where(x => x.FactoryId == fid);
                return one.Select(_ => new StatRow { Id = "guard", Week = q.Count(x => x.OccurredAt >= sinceUtc), Total = q.Count(),
                    LastUtc = q.Max(x => (DateTime?)x.OccurredAt), Last = null, Last2 = null });
            }
            default:
                return null;
        }
    }

    // ── Recent signals, only from regions the caller can open ───────────────

    /// <summary>
    /// The recent signals: each source is its own part (side by side when lanes are available); the lists
    /// are joined in the same source order as before, so equal times keep the same order.
    /// </summary>
    private async Task<IReadOnlyList<BrainSignal>> FeedAsync(ReadLanes.Parts parts, AccessContext caller, Guid fid, DateTime sinceUtc, DateTimeOffset since, CancellationToken ct)
    {
        // Line-keyed records follow the caller's lines (null: every line of the company), on each part's context.
        IQueryable<string>? Mine(BunonBrainDbContext db) => caller.IsLineScoped ? ProductionScope.LineIds(db, caller, fid) : null;
        var sources = new List<Task<List<BrainSignal>>>();
        if (caller.Has(Permissions.KnowledgeView))
            sources.Add(parts.Run(async db => (await db.Insights.AsNoTracking().Where(i => i.FactoryId == fid && i.CreatedAt >= sinceUtc)
                    .OrderByDescending(i => i.CreatedAt).Take(FeedPerSource).Select(i => new { i.CreatedAt, i.AgentId, i.AgentLabel, i.Title }).ToListAsync(ct))
                .Select(i => new BrainSignal(Utc(i.CreatedAt), RegionOfAgent(i.AgentId), $"{i.AgentLabel}: {i.Title}")).ToList()));
        if (caller.Has(Permissions.QcView))
            sources.Add(parts.Run(async db =>
            {
                var qc = db.QcInspections.AsNoTracking().Where(q => q.FactoryId == fid && q.CreatedAt >= sinceUtc);
                if (Mine(db) is { } mine) qc = qc.Where(q => q.LineId != null && mine.Contains(q.LineId));
                return (await qc
                        .OrderByDescending(q => q.CreatedAt).Take(FeedPerSource).Select(q => new { q.CreatedAt, q.Reference, q.ProductType, q.Status, q.Outcome }).ToListAsync(ct))
                    .Select(q => new BrainSignal(Utc(q.CreatedAt), "qc-camera",
                        $"QC camera checked a {q.ProductType} ({q.Reference}): {(q.Outcome is { } o ? o.ToString().ToLowerInvariant() : q.Status.ToString().ToLowerInvariant())}")).ToList();
            }));
        if (caller.Has(Permissions.ExcelAiView))
            sources.Add(parts.Run(async db => (await db.ExcelAiRuns.AsNoTracking().Where(r => r.FactoryId == fid && r.StartedAt >= since)
                    .OrderByDescending(r => r.StartedAt).Take(FeedPerSource).Select(r => new { r.StartedAt, r.Status }).ToListAsync(ct))
                .Select(r => new BrainSignal(r.StartedAt, "excel-ai", $"Excel AI analysis {r.Status.ToLowerInvariant()}")).ToList()));
        if (caller.Has(Permissions.ApprovalsView))
            sources.Add(parts.Run(async db => (await db.Approvals.AsNoTracking().Where(a => a.FactoryId == fid && a.CreatedAt >= sinceUtc)
                    .OrderByDescending(a => a.CreatedAt).Take(FeedPerSource).Select(a => new { a.CreatedAt, a.Title, a.Stage }).ToListAsync(ct))
                .Select(a => new BrainSignal(Utc(a.CreatedAt), "approvals", $"Approval {(a.Stage == Stage.PendingApproval ? "waiting" : a.Stage.ToString().ToLowerInvariant())}: {a.Title}")).ToList()));
        if (caller.Has(Permissions.NotificationsView))
            sources.Add(parts.Run(async db => (await db.FloorAlerts.AsNoTracking().Where(a => a.FactoryId == fid && a.CreatedAt >= sinceUtc)
                    .OrderByDescending(a => a.CreatedAt).Take(FeedPerSource).Select(a => new { a.CreatedAt, a.BodyEn }).ToListAsync(ct))
                .Select(a => new BrainSignal(Utc(a.CreatedAt), "alerts", $"Floor alert: {a.BodyEn}")).ToList()));
        if (caller.Has(Permissions.ProductionView))
            sources.Add(parts.Run(async db =>
            {
                var exc = db.ProductionExceptions.AsNoTracking().Where(e => e.FactoryId == fid && e.DetectedAt >= since);
                if (Mine(db) is { } mine) exc = exc.Where(e => e.LineId != null && mine.Contains(e.LineId));
                return (await exc
                        .OrderByDescending(e => e.DetectedAt).Take(FeedPerSource).Select(e => new { e.DetectedAt, e.Title }).ToListAsync(ct))
                    .Select(e => new BrainSignal(e.DetectedAt, "production-analysis", $"Production exception: {e.Title}")).ToList();
            }));
        if (caller.Has(Permissions.MonitoringView))
            sources.Add(parts.Run(async db =>
            {
                var mon = db.MonitoringEvents.AsNoTracking().Where(e => e.FactoryId == fid && e.OccurredAt >= since);
                if (Mine(db) is { } mine) mon = mon.Where(e => e.LineId != null && mine.Contains(e.LineId));
                return (await mon
                        .OrderByDescending(e => e.OccurredAt).Take(FeedPerSource).Select(e => new { e.OccurredAt, e.EventType, e.Severity }).ToListAsync(ct))
                    .Select(e => new BrainSignal(e.OccurredAt, "floor-cameras", $"Floor camera: {e.EventType.Replace('_', ' ').ToLowerInvariant()} ({e.Severity.ToLowerInvariant()})")).ToList();
            }));
        var lists = await Task.WhenAll(sources);
        return lists.SelectMany(x => x).OrderByDescending(s => s.At).Take(FeedSize).ToList();
    }

    private static string RegionOfAgent(string? agentId) => agentId switch
    {
        "qc-inspection" or "qc-flag" or "qc-defect-agent" => "qc-camera",
        "production-planning" => "planning",
        "excel-ai" => "excel-ai",
        _ => "agents"
    };

    private static DateTimeOffset Utc(DateTime t) => new(DateTime.SpecifyKind(t, DateTimeKind.Utc));
    private static DateTimeOffset? Max(DateTimeOffset? a, DateTimeOffset? b) => a is null ? b : b is null ? a : a > b ? a : b;

    // ── Which company ───────────────────────────────────────────────────────

    private sealed record FactoryRef(Guid Id, string Code, string Name);

    private async Task<FactoryRef?> ResolveFactoryAsync(AccessContext caller, Guid? requested, CancellationToken ct)
    {
        var q = _db.Factories.AsNoTracking().Where(f => f.IsActive);
        if (!caller.IsPlatform)
        {
            var mine = caller.FactoryIds.ToList();
            q = q.Where(f => mine.Contains(f.Id));
        }
        if (requested is { } id) q = q.Where(f => f.Id == id);
        // Without a choice: the company with the most production lines, so the first view isn't empty.
        return await q.OrderByDescending(f => _db.ProductionLines.Count(l => l.FactoryId == f.Id && l.IsActive)).ThenBy(f => f.Code)
            .Select(f => new FactoryRef(f.Id, f.Code, f.Name)).FirstOrDefaultAsync(ct);
    }
}
