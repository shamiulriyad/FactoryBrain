using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using BunonBrain.Infrastructure.ExcelAi.Runtime;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using R = BunonBrain.Application.Access.SystemRoles;

namespace BunonBrain.Api.Tests;

/// <summary>
/// Excel AI phase E8 on PostgreSQL through the API (section 16, 18, 19): another company can't reach any object by guessing
/// its id; every required step is audited with actor, company and run; the model failing opens the circuit breaker; storage
/// failing leaves nothing half-done and the step can be retried; two completes at once are safe; feedback and metrics;
/// 50 concurrent sessions. Synthetic data only; no network.
/// </summary>
public sealed partial class DbExcelAiSkillsTests
{
    private const string OrdersCsv = "PO No,Line,Order Qty\nPO-1,L1,100\nPO-2,L2,50\n";
    private static readonly Dictionary<string, string?> OrdersMapping = new() { ["PO No"] = "po_number", ["Line"] = "line", ["Order Qty"] = "quantity" };

    // ── Isolation: object ids from another company ───────────────────────────

    [DockerFact]
    public async Task Another_companys_people_get_not_found_for_every_object_and_nothing_changes()
    {
        // Company A: an analysis with a file, an answer with a proposal sent for approval, a template, a ruleset change.
        var r = await NewRig();
        var (orderC, _) = await NewOrder(r);
        using var plannerA = await Client(R.PlanningOfficer, r.Factory);
        using var adminA = await Client(R.FactoryAdmin, r.Factory);
        var sessionA = await NewSession(plannerA);
        var datasetA = await Upload(plannerA, sessionA, "a.csv", OrdersCsv, OrdersMapping);
        var runA = await ProposalRun(plannerA, r);
        var sent = await Json(await Apply(plannerA, new { runId = runA, @base = "t1", orderId = orderC }, dryRun: false, Guid.NewGuid().ToString("N")), HttpStatusCode.Created);
        var proposalA = sent.GetProperty("proposal").GetProperty("id").GetString();
        var approvalA = sent.GetProperty("proposal").GetProperty("approvalId").GetString();
        var templateA = (await Json(await plannerA.PostAsJsonAsync("/api/excel-ai/templates", new { runId = runA, name = "A's template" }), HttpStatusCode.Created)).GetProperty("id").GetString();
        var rulesetA = (await Json(await adminA.PostAsJsonAsync("/api/excel-ai/rulesets", new { factoryId = r.Factory, @params = new { maxUtilizationPct = 85 }, changeNote = "A" }), HttpStatusCode.Created)).GetProperty("id").GetString();

        // Company B: the same roles, guessing A's ids.
        var (fB, _) = await TestAccess.NewFactory(Api, "XB");
        using var plannerB = await Client(R.PlanningOfficer, fB);
        using var managerB = await Client(R.FactoryManager, fB);
        using var adminB = await Client(R.FactoryAdmin, fB);
        var probes = new List<(string What, Task<HttpResponseMessage> Call)>
        {
            ("session", plannerB.GetAsync($"/api/excel-ai/sessions/{sessionA}")),
            ("rename session", plannerB.PutAsJsonAsync($"/api/excel-ai/sessions/{sessionA}", new { title = "x" })),
            ("ask in session", plannerB.PostAsJsonAsync($"/api/excel-ai/sessions/{sessionA}/messages", new { text = "hi" })),
            ("dataset", plannerB.GetAsync($"/api/excel-ai/datasets/{datasetA}")),
            ("delete dataset", plannerB.DeleteAsync($"/api/excel-ai/datasets/{datasetA}")),
            ("run", plannerB.GetAsync($"/api/excel-ai/runs/{runA}")),
            ("replay", plannerB.GetAsync($"/api/excel-ai/runs/{runA}/replay")),
            ("cancel", plannerB.PostAsync($"/api/excel-ai/runs/{runA}/cancel", null)),
            ("scenario", plannerB.GetAsync($"/api/excel-ai/runs/{runA}/scenario?base=t1")),
            ("simulate", plannerB.PostAsJsonAsync($"/api/excel-ai/runs/{runA}/simulate", new { @base = "t1", operatorsChange = 1 })),
            ("export", plannerB.PostAsJsonAsync("/api/excel-ai/actions/export", new { runId = runA })),
            ("apply preview", Apply(plannerB, new { runId = runA, @base = "t1", orderId = orderC }, dryRun: true)),
            ("orders", plannerB.GetAsync($"/api/excel-ai/runs/{runA}/orders")),
            ("proposal", plannerB.GetAsync($"/api/excel-ai/proposals/{proposalA}")),
            ("feedback", plannerB.PostAsJsonAsync($"/api/excel-ai/runs/{runA}/feedback", new { rating = "down" })),
            ("run template", plannerB.PostAsync($"/api/excel-ai/templates/{templateA}/run", null)),
            ("rename template", plannerB.PutAsJsonAsync($"/api/excel-ai/templates/{templateA}", new { title = "x" })),
            ("delete template", plannerB.DeleteAsync($"/api/excel-ai/templates/{templateA}")),
            ("approve proposal", managerB.PostAsJsonAsync($"/api/approvals/{approvalA}/approve", new { })),
            ("reject proposal", managerB.PostAsJsonAsync($"/api/approvals/{approvalA}/reject", new { reason = "x" })),
            ("approve ruleset", adminB.PostAsJsonAsync($"/api/excel-ai/rulesets/{rulesetA}/approve", new { })),
            ("reject ruleset", adminB.PostAsJsonAsync($"/api/excel-ai/rulesets/{rulesetA}/reject", new { note = "x" })),
        };
        foreach (var (what, call) in probes)
        {
            using var res = await call;
            Assert.True(res.StatusCode == HttpStatusCode.NotFound, $"{what}: expected 404, got {(int)res.StatusCode} {await res.Content.ReadAsStringAsync()}");
        }

        // Nothing changed in company A.
        await Rag.WithDb(Api, async db =>
        {
            Assert.Equal("ACTIVE", (await db.ExcelAiSessions.AsNoTracking().FirstAsync(s => s.Id == Guid.Parse(sessionA))).Status);
            Assert.Null((await db.ExcelAiDatasets.AsNoTracking().FirstAsync(d => d.Id == Guid.Parse(datasetA))).DeletedAt);
            Assert.Equal("PENDING_APPROVAL", (await db.ExcelAiActions.AsNoTracking().FirstAsync(a => a.Id == Guid.Parse(proposalA!))).Status);
            Assert.True((await db.ExcelAiTemplates.AsNoTracking().FirstAsync(t => t.Id == Guid.Parse(templateA!))).IsActive);
            Assert.Equal("PENDING_APPROVAL", (await db.ExcelAiRulesets.AsNoTracking().FirstAsync(x => x.Id == Guid.Parse(rulesetA!))).Status);
            Assert.Equal(0, await db.ExcelAiDecisions.AsNoTracking().CountAsync(d => d.RunId == runA));
            Assert.Equal(0, await db.ProductionAllocations.AsNoTracking().CountAsync(a => a.OrderId == orderC));
            return 0;
        });
    }

    // ── Audit ───────────────────────────────────────────────────────────────

    [DockerFact]
    public async Task Every_required_step_is_audited_with_actor_company_and_run()
    {
        var r = await NewRig();
        var (orderC, _) = await NewOrder(r);
        using var planner = await Client(R.PlanningOfficer, r.Factory);
        using var manager = await Client(R.FactoryManager, r.Factory);
        using var admin1 = await Client(R.FactoryAdmin, r.Factory);
        using var admin2 = await Client(R.FactoryAdmin, r.Factory);
        var session = await NewSession(planner);
        var dataset = await Upload(planner, session, "orders.csv", OrdersCsv, OrdersMapping);
        await Json(await planner.GetAsync($"/api/excel-ai/datasets/{dataset}"), HttpStatusCode.OK);
        await Json(await planner.DeleteAsync($"/api/excel-ai/datasets/{dataset}"), HttpStatusCode.OK);
        var run = await ProposalRun(planner, r);
        Assert.Equal(HttpStatusCode.OK, (await planner.PostAsJsonAsync("/api/excel-ai/actions/export", new { runId = run })).StatusCode);
        await Json(await Apply(planner, new { runId = run, @base = "t1", orderId = orderC }, dryRun: true), HttpStatusCode.OK);
        var sent = await Json(await Apply(planner, new { runId = run, @base = "t1", orderId = orderC }, dryRun: false, Guid.NewGuid().ToString("N")), HttpStatusCode.Created);
        await Json(await manager.PostAsJsonAsync($"/api/approvals/{sent.GetProperty("proposal").GetProperty("approvalId").GetString()}/approve", new { }), HttpStatusCode.OK);
        var settings = await Json(await admin1.GetAsync($"/api/excel-ai/settings?factoryId={r.Factory}"), HttpStatusCode.OK);
        await Json(await admin1.PutAsJsonAsync("/api/excel-ai/settings", new { factoryId = r.Factory, retentionDays = 5, expectedVersion = settings.TryGetProperty("version", out var v) ? v.GetUInt32() : (uint?)null, reason = "Shorter retention." }), HttpStatusCode.OK);
        var ruleset = (await Json(await admin1.PostAsJsonAsync("/api/excel-ai/rulesets", new { factoryId = r.Factory, @params = new { maxUtilizationPct = 85 }, changeNote = "Audit test" }), HttpStatusCode.Created)).GetProperty("id").GetString();
        await Json(await admin2.PostAsJsonAsync($"/api/excel-ai/rulesets/{ruleset}/approve", new { }), HttpStatusCode.OK);

        var entries = await Rag.WithDb(Api, db => db.AuditLog.AsNoTracking().Where(a => a.FactoryId == r.Factory).ToListAsync());
        // Section 16: upload, delete, run, export, preview, apply, settings change, ruleset change (and viewing a file).
        foreach (var action in new[] { "excel_ai.uploaded", "excel_ai.dataset_viewed", "excel_ai.dataset_deleted", "excel_ai.run_started", "excel_ai.exported",
                     "excel_ai.apply_previewed", "excel_ai.apply_proposed", "excel_ai.proposal_applied", "excel_ai.settings_updated", "excel_ai.ruleset_proposed", "excel_ai.ruleset_approved" })
            Assert.True(entries.Any(e => e.Action == action), $"no {action} in the audit log");
        foreach (var e in entries.Where(e => e.Action.StartsWith("excel_ai.", StringComparison.Ordinal)))
        {
            Assert.False(string.IsNullOrWhiteSpace(e.ActorEmail), e.Action);
            Assert.False(string.IsNullOrWhiteSpace(e.EntityId), e.Action);
            Assert.Equal(r.Factory, e.FactoryId);
            Assert.True(DateTime.UtcNow - e.OccurredAt < TimeSpan.FromMinutes(10), e.Action);
        }
        // Run-related steps name the run.
        foreach (var action in new[] { "excel_ai.run_started", "excel_ai.exported", "excel_ai.apply_previewed", "excel_ai.apply_proposed" })
            Assert.Contains(entries, e => e.Action == action && (e.EntityId == run.ToString() || (e.Reason ?? "").Contains(run.ToString(), StringComparison.Ordinal)));
    }

    // ── Resilience ──────────────────────────────────────────────────────────

    [DockerFact]
    public async Task When_the_model_keeps_failing_asking_pauses_the_page_says_so_and_data_still_works()
    {
        var breaker = Api.Services.GetRequiredService<ExcelAiModelBreaker>();
        breaker.Reset();
        var r = await NewRig();
        using var planner = await Client(R.PlanningOfficer, r.Factory);
        try
        {
            // Three questions the provider fails (after its own retries): each ends as "model unavailable".
            for (var i = 0; i < ExcelAiModelBreaker.FailureThreshold; i++)
            {
                var session = await NewSession(planner);
                var created = await Json(await planner.PostAsJsonAsync($"/api/excel-ai/sessions/{session}/messages", new { text = $"{DbApiFactory.ForceLlmFailure} question {i}" }), HttpStatusCode.Created);
                var runId = Guid.Parse(created.GetProperty("id").GetString()!);
                Api.ExcelAiScript = _ => Done;
                for (var t = 0; t < 300; t++)
                {
                    var status = await Rag.WithDb(Api, db => db.ExcelAiRuns.AsNoTracking().Where(x => x.Id == runId).Select(x => new { x.Status, x.ErrorCode }).FirstAsync());
                    if (status.Status is "FAILED" or "SUCCEEDED") { Assert.Equal(("FAILED", "model_unavailable"), (status.Status, status.ErrorCode)); break; }
                    await Task.Delay(100);
                }
            }
            Assert.True(breaker.IsOpen);

            // The status says degraded, a new question is refused at once (503), and data still answers.
            var status2 = await Json(await planner.GetAsync($"/api/excel-ai/status?factoryId={r.Factory}"), HttpStatusCode.OK);
            Assert.Equal(("degraded", "excelAi.health.modelFailing"), (status2.GetProperty("health").GetString(), status2.GetProperty("healthReason").GetString()));
            var s2 = await NewSession(planner);
            var refused = await planner.PostAsJsonAsync($"/api/excel-ai/sessions/{s2}/messages", new { text = "Anything?" });
            Assert.Equal(HttpStatusCode.ServiceUnavailable, refused.StatusCode);
            Assert.Equal("model_unavailable", (await Json(refused, HttpStatusCode.ServiceUnavailable)).GetProperty("code").GetString());
            Assert.Equal(HttpStatusCode.OK, (await planner.GetAsync($"/api/excel-ai/catalog?factoryId={r.Factory}")).StatusCode);

            using var admin = await Client(R.FactoryAdmin, r.Factory);
            var metrics = await Json(await admin.GetAsync($"/api/excel-ai/metrics?factoryId={r.Factory}"), HttpStatusCode.OK);
            Assert.True(metrics.GetProperty("modelPaused").GetBoolean());
            Assert.Contains(metrics.GetProperty("alerts").EnumerateArray(), a => a.GetProperty("code").GetString() == "model_paused");
            Assert.Equal(3, metrics.GetProperty("runs").GetProperty("failedBy").GetProperty("model_unavailable").GetInt32());
        }
        finally
        {
            breaker.Reset();
            Api.ExcelAiScript = null;
        }
        // Closed again: asking works.
        Assert.Equal("online", (await Json(await planner.GetAsync($"/api/excel-ai/status?factoryId={r.Factory}"), HttpStatusCode.OK)).GetProperty("health").GetString());
    }

    /// <summary>Starts an upload and sends the bytes; returns the dataset id (not completed yet).</summary>
    private static async Task<string> SendFile(HttpClient c, string session, string name, string csv)
    {
        var bytes = Encoding.UTF8.GetBytes(csv);
        var init = await Json(await c.PostAsJsonAsync("/api/excel-ai/uploads/init", new { sessionId = session, fileName = name, sizeBytes = bytes.Length }), HttpStatusCode.Created);
        var id = init.GetProperty("dataset").GetProperty("id").GetString()!;
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue("text/csv");
        await Json(await c.PutAsync(init.GetProperty("upload").GetProperty("url").GetString()!, content), HttpStatusCode.OK);
        return id;
    }

    [DockerFact]
    public async Task When_storage_fails_nothing_is_half_done_and_the_step_can_be_retried_and_two_completes_at_once_are_safe()
    {
        var r = await NewRig();
        using var planner = await Client(R.PlanningOfficer, r.Factory);
        var session = await NewSession(planner);
        var id = await SendFile(planner, session, "orders.csv", OrdersCsv);
        Api.ExcelAiStorageDown = true;
        try
        {
            var down = await planner.PostAsync($"/api/excel-ai/uploads/{id}/complete", null);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, down.StatusCode);
            Assert.Equal("storage_unavailable", (await Json(down, HttpStatusCode.ServiceUnavailable)).GetProperty("code").GetString());
        }
        finally { Api.ExcelAiStorageDown = false; }
        // Like a crash mid-parse: the file is still waiting, nothing was written, and completing again works.
        Assert.Equal("AWAITING_UPLOAD", await Rag.WithDb(Api, db => db.ExcelAiDatasets.AsNoTracking().Where(d => d.Id == Guid.Parse(id)).Select(d => d.Status).FirstAsync()));
        var done = await Json(await planner.PostAsync($"/api/excel-ai/uploads/{id}/complete", null), HttpStatusCode.OK);
        Assert.Equal("MAPPING_NEEDED", done.GetProperty("dataset").GetProperty("status").GetString());

        // Two completes of one upload at once (a double click, a retry): no error, one dataset, one "uploaded" entry.
        var id2 = await SendFile(planner, session, "orders2.csv", OrdersCsv);
        var both = await Task.WhenAll(planner.PostAsync($"/api/excel-ai/uploads/{id2}/complete", null), planner.PostAsync($"/api/excel-ai/uploads/{id2}/complete", null));
        Assert.All(both, x => Assert.True(x.StatusCode is HttpStatusCode.OK or HttpStatusCode.Conflict, $"got {(int)x.StatusCode} {x.Content.ReadAsStringAsync().Result}"));
        Assert.Contains(both, x => x.StatusCode == HttpStatusCode.OK);
        Assert.Equal("MAPPING_NEEDED", await Rag.WithDb(Api, db => db.ExcelAiDatasets.AsNoTracking().Where(d => d.Id == Guid.Parse(id2)).Select(d => d.Status).FirstAsync()));
        Assert.Equal(1, await Rag.WithDb(Api, db => db.AuditLog.AsNoTracking().CountAsync(a => a.Action == "excel_ai.uploaded" && a.EntityId == id2)));
    }

    // ── Feedback and metrics ────────────────────────────────────────────────

    [DockerFact]
    public async Task Feedback_is_kept_one_per_person_and_answer_and_the_metrics_count_runs_feedback_and_proposals()
    {
        var r = await NewRig();
        var (orderC, _) = await NewOrder(r);
        using var planner = await Client(R.PlanningOfficer, r.Factory);
        using var manager = await Client(R.FactoryManager, r.Factory);
        using var admin = await Client(R.FactoryAdmin, r.Factory);
        var run = await ProposalRun(planner, r);

        Assert.Equal("rating_required", (await Json(await planner.PostAsJsonAsync($"/api/excel-ai/runs/{run}/feedback", new { rating = "meh" }), HttpStatusCode.BadRequest)).GetProperty("code").GetString());
        await Json(await planner.PostAsJsonAsync($"/api/excel-ai/runs/{run}/feedback", new { rating = "up" }), HttpStatusCode.OK);
        var changed = await Json(await planner.PostAsJsonAsync($"/api/excel-ai/runs/{run}/feedback", new { rating = "down", reason = "Line 2 is down for maintenance." }), HttpStatusCode.OK);
        Assert.Equal("down", changed.GetProperty("rating").GetString());
        var rows = await Rag.WithDb(Api, db => db.ExcelAiDecisions.AsNoTracking().Where(d => d.RunId == run).ToListAsync());
        var row = Assert.Single(rows);
        Assert.Equal((-1, "Line 2 is down for maintenance."), (row.Rating!.Value, row.Reason!));
        // Someone else's answer can't be rated.
        using var other = await Client(R.PlanningOfficer, r.Factory);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsJsonAsync($"/api/excel-ai/runs/{run}/feedback", new { rating = "up" })).StatusCode);

        var sent = await Json(await Apply(planner, new { runId = run, @base = "t1", orderId = orderC }, dryRun: false, Guid.NewGuid().ToString("N")), HttpStatusCode.Created);
        await Json(await manager.PostAsJsonAsync($"/api/approvals/{sent.GetProperty("proposal").GetProperty("approvalId").GetString()}/reject", new { reason = "Not this week." }), HttpStatusCode.OK);

        Assert.Equal(HttpStatusCode.Forbidden, (await planner.GetAsync($"/api/excel-ai/metrics?factoryId={r.Factory}")).StatusCode);
        var m = await Json(await admin.GetAsync($"/api/excel-ai/metrics?factoryId={r.Factory}&days=1"), HttpStatusCode.OK);
        var runs = m.GetProperty("runs");
        Assert.Equal((1, 1), (runs.GetProperty("total").GetInt32(), runs.GetProperty("succeeded").GetInt32()));
        Assert.True(runs.GetProperty("p50Ms").GetInt64() >= 0);
        Assert.Equal(200, runs.GetProperty("inputTokens").GetInt64());        // two model calls × 100 (the fake's usage)
        Assert.Equal((1, 0), (m.GetProperty("tools").GetProperty("calls").GetInt32(), m.GetProperty("tools").GetProperty("errors").GetInt32()));
        Assert.Equal((0, 1), (m.GetProperty("feedback").GetProperty("up").GetInt32(), m.GetProperty("feedback").GetProperty("down").GetInt32()));
        var p = m.GetProperty("proposals");
        Assert.Equal((1, 0, 1, 1.0), (p.GetProperty("sent").GetInt32(), p.GetProperty("approved").GetInt32(), p.GetProperty("rejected").GetInt32(), p.GetProperty("rejectionRate").GetDouble()));
        Assert.Empty(m.GetProperty("alerts").EnumerateArray());               // too few events for a rate alert
    }

    // ── Load ────────────────────────────────────────────────────────────────

    [DockerFact]
    public async Task Fifty_concurrent_sessions_all_get_their_answers_without_errors()
    {
        const int Sessions = 50;
        var r = await NewRig();
        var people = new List<HttpClient>();
        for (var i = 0; i < Sessions; i++) people.Add(await Client(R.PlanningOfficer, r.Factory));
        var sessions = await Task.WhenAll(people.Select(NewSession));
        Api.ExcelAiScript = body => ResultCount(body) == 0
            ? Calls(new { tool = "compute_capacity", args = new { from = D(r.From), to = D(r.To), smv = 12 } })
            : Done;
        try
        {
            var sw = Stopwatch.StartNew();
            var asked = await Task.WhenAll(people.Select((c, i) => c.PostAsJsonAsync($"/api/excel-ai/sessions/{sessions[i]}/messages", new { text = $"Capacity this week? ({i})" })));
            var askMs = sw.ElapsedMilliseconds;
            Assert.All(asked, x => Assert.Equal(HttpStatusCode.Created, x.StatusCode));
            var ids = new List<Guid>();
            foreach (var x in asked) ids.Add(Guid.Parse((await Json(x, HttpStatusCode.Created)).GetProperty("id").GetString()!));
            List<BunonBrain.Domain.Entities.ExcelAiRun> runs = new();
            for (var t = 0; t < 1200; t++)
            {
                runs = await Rag.WithDb(Api, db => db.ExcelAiRuns.AsNoTracking().Where(x => ids.Contains(x.Id)).ToListAsync());
                if (runs.All(x => x.Status is "SUCCEEDED" or "FAILED" or "CANCELLED")) break;
                await Task.Delay(100);
            }
            var totalMs = sw.ElapsedMilliseconds;
            Assert.All(runs, x => Assert.True(x.Status == "SUCCEEDED", $"run {x.Id}: {x.Status} {x.ErrorCode}"));

            // Time to the first progress event (first step) and to the answer, from the question being saved.
            var asks = await Rag.WithDb(Api, db => db.ExcelAiMessages.AsNoTracking().Where(m => m.RunId != null && ids.Contains(m.RunId!.Value) && m.Role == "USER")
                .ToDictionaryAsync(m => m.RunId!.Value, m => m.CreatedAt));
            var firstSteps = await Rag.WithDb(Api, db => db.ExcelAiRunSteps.AsNoTracking().Where(s => ids.Contains(s.RunId))
                .GroupBy(s => s.RunId).Select(g => new { g.Key, First = g.Min(s => s.CreatedAt) }).ToDictionaryAsync(x => x.Key, x => x.First));
            var progress = ids.Select(i => (firstSteps[i] - asks[i]).TotalMilliseconds).OrderBy(x => x).ToList();
            var answer = runs.Select(x => (x.EndedAt!.Value - asks[x.Id]).TotalMilliseconds).OrderBy(x => x).ToList();
            long P(List<double> xs, double p) => BunonBrain.Infrastructure.ExcelAi.ExcelAiMetricsService.Percentile(xs, p) ?? 0;
            _out.WriteLine($"{Sessions} concurrent sessions: all {Sessions} answered; asking took {askMs} ms, all answered after {totalMs} ms.");
            _out.WriteLine($"first progress event: p50 {P(progress, 0.5)} ms, p95 {P(progress, 0.95)} ms (target < 2,000 ms)");
            _out.WriteLine($"answer: p50 {P(answer, 0.5)} ms, p95 {P(answer, 0.95)} ms (target < 30,000 ms for a typical analysis)");
            Assert.True(P(answer, 0.95) < 60_000, "answers took more than a minute");
        }
        finally
        {
            Api.ExcelAiScript = null;
            foreach (var c in people) c.Dispose();
        }
    }
}
