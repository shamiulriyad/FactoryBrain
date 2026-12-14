using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BunonBrain.Domain.Entities;
using BunonBrain.Domain.Enums;
using DocumentFormat.OpenXml.Packaging;
using Microsoft.EntityFrameworkCore;
using R = BunonBrain.Application.Access.SystemRoles;

namespace BunonBrain.Api.Tests;

/// <summary>
/// Excel AI phase E7 on PostgreSQL through the API: export as .xlsx (audited); apply to plan as a proposal in the Approvals
/// queue (D-3) — preview, idempotency key, separation of duties (the proposer can't approve), the approver creating the
/// allocations through Planning, a refusal that leaves nothing applied; the ruleset's versions (another administrator
/// approves); templates run again without the language model. Uses the seeded factory of <see cref="DbExcelAiSkillsTests"/>.
/// </summary>
public sealed partial class DbExcelAiSkillsTests
{
    private const string Proposal = """{"answer":{"blocks":[{"type":"summary","text":"Most of it fits on line 1."},{"type":"table","from":"t1"}]}}""";

    /// <summary>A new open order of the rig's style with nothing allocated: 3,000 pieces due in 15 days.</summary>
    private async Task<(Guid Id, string Number)> NewOrder(Rig r, int quantity = 3000)
    {
        var number = $"XC-{Guid.NewGuid():N}"[..12];
        var id = Guid.NewGuid();
        await Rag.WithDb(Api, async db =>
        {
            var style = await db.ProductionStyles.FirstAsync(s => s.FactoryId == r.Factory && s.Code == r.Style);
            db.ProductionOrders.Add(new ProductionOrder { Id = id, OrderNumber = number, StyleId = style.Id, Buyer = "Buyer C", Quantity = quantity, DueDate = Today.AddDays(15), FactoryId = r.Factory, CreatedByEmail = "tests@tests.local" });
            await db.SaveChangesAsync();
            return 0;
        });
        return (id, number);
    }

    /// <summary>A run with an allocation proposal t1 on lines 1 and 2 (GT-1 from the factory's data: line 1 +2,320).</summary>
    private async Task<Guid> ProposalRun(HttpClient c, Rig r) =>
        (await Ask(c, await NewSession(c), "Place 3000 more polos.",
            Calls(new { tool = "propose_allocation", args = new { from = D(r.From), to = D(r.To), style = r.Style, lines = new[] { r.N1, r.N2 }, quantity = 3000 } }),
            Proposal)).Run;

    private static async Task<HttpResponseMessage> Apply(HttpClient c, object body, bool dryRun, string? key = null)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, $"/api/excel-ai/actions/apply-draft?dryRun={(dryRun ? "true" : "false")}") { Content = JsonContent.Create(body) };
        if (key is not null) req.Headers.Add("Idempotency-Key", key);
        return await c.SendAsync(req);
    }

    private static async Task<string> Code(HttpResponseMessage r, HttpStatusCode status) =>
        (await Json(r, status)).GetProperty("code").GetString()!;

    // ── Export ──────────────────────────────────────────────────────────────

    [DockerFact]
    public async Task An_answer_exports_as_a_workbook_with_its_sources_and_rules_and_the_export_is_audited()
    {
        var r = await NewRig();
        using var planner = await Client(R.PlanningOfficer, r.Factory);
        var runId = await ProposalRun(planner, r);
        var res = await planner.PostAsJsonAsync("/api/excel-ai/actions/export", new { runId });
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", res.Content.Headers.ContentType!.MediaType);
        var fileName = res.Content.Headers.ContentDisposition!.FileNameStar ?? res.Content.Headers.ContentDisposition.FileName!;
        Assert.Matches(@"^Place_3000_more_polos_X[0-9A-F]{6}_\d{4}-\d{2}-\d{2}\.xlsx$", fileName.Trim('"'));

        using var doc = SpreadsheetDocument.Open(new MemoryStream(await res.Content.ReadAsByteArrayAsync()), false);
        var wb = doc.WorkbookPart!;
        Assert.Equal(new[] { "Result", "Assumptions & Rules", "Sources & Freshness", "Run Info" },
            wb.Workbook.Sheets!.Elements<DocumentFormat.OpenXml.Spreadsheet.Sheet>().Select(s => s.Name!.Value));
        string SheetText(string name) => ((WorksheetPart)wb.GetPartById(wb.Workbook.Sheets!.Elements<DocumentFormat.OpenXml.Spreadsheet.Sheet>().Single(s => s.Name == name).Id!))
            .Worksheet.InnerText;
        Assert.Contains(r.N1, SheetText("Result"));
        Assert.Contains("Production lines, capacity settings, shifts, holidays and allocations", SheetText("Sources & Freshness"));
        Assert.Contains("default rules", SheetText("Assumptions & Rules"));
        Assert.Contains("Place 3000 more polos.", SheetText("Run Info"));

        var audit = await Rag.WithDb(Api, db => db.AuditLog.AsNoTracking().Where(a => a.FactoryId == r.Factory && a.Action == "excel_ai.exported").ToListAsync());
        Assert.Single(audit);
        Assert.Equal(1, await Rag.WithDb(Api, db => db.ExcelAiActions.AsNoTracking().CountAsync(a => a.RunId == runId && a.Type == "EXPORT")));

        // Someone else's answer is not found; a missing run id is refused.
        using var other = await Client(R.PlanningOfficer, r.Factory);
        Assert.Equal("run_not_found", await Code(await other.PostAsJsonAsync("/api/excel-ai/actions/export", new { runId }), HttpStatusCode.NotFound));
        Assert.Equal("run_required", await Code(await planner.PostAsJsonAsync("/api/excel-ai/actions/export", new { }), HttpStatusCode.BadRequest));
    }

    // ── Apply to plan (D-3) ─────────────────────────────────────────────────

    [DockerFact]
    public async Task A_proposal_is_previewed_sent_once_per_key_and_only_another_person_can_approve_it_creating_the_allocations_as_them()
    {
        var r = await NewRig();
        var (orderC, numberC) = await NewOrder(r);
        // Factory managers may both propose and decide approvals: the rule, not missing rights, stops self-approval.
        using var proposer = await Client(R.FactoryManager, r.Factory);
        using var approver = await Client(R.FactoryManager, r.Factory);
        var runId = await ProposalRun(proposer, r);

        // The orders the picker offers: the rig's two and the new one.
        var orders = await Json(await proposer.GetAsync($"/api/excel-ai/runs/{runId}/orders"), HttpStatusCode.OK);
        Assert.Contains(orders.EnumerateArray(), o => o.GetProperty("orderNumber").GetString() == numberC);

        // Preview on the rig's order A: line 1 already has A's allocation in these dates → blocking overlap; 2,000 + 2,320 ≤ 5,000.
        var previewA = await Json(await Apply(proposer, new { runId, @base = "t1", orderId = (await Rag.WithDb(Api, db => db.ProductionOrders.FirstAsync(o => o.OrderNumber == r.OrderA))).Id }, dryRun: true), HttpStatusCode.OK);
        Assert.Contains(previewA.GetProperty("conflicts").EnumerateArray(), c => c.GetProperty("code").GetString() == "allocation_overlaps" && c.GetProperty("blocking").GetBoolean());

        // Preview on order C: exactly one allocation, line 1 × 2,320 over the window, no conflicts. Nothing is written.
        var preview = await Json(await Apply(proposer, new { runId, @base = "t1", orderId = orderC }, dryRun: true), HttpStatusCode.OK);
        Assert.True(preview.GetProperty("dryRun").GetBoolean());
        var item = preview.GetProperty("items").EnumerateArray().Single();
        Assert.Equal((r.L1, 2320, D(r.From), D(r.To)), (item.GetProperty("lineId").GetString(), item.GetProperty("quantity").GetInt32(), item.GetProperty("plannedStart").GetString(), item.GetProperty("plannedEnd").GetString()));
        Assert.Equal(0, preview.GetProperty("conflicts").GetArrayLength());
        Assert.Equal(3000, preview.GetProperty("orderQuantity").GetInt32());
        Assert.False(preview.TryGetProperty("proposal", out _));
        Assert.Equal(0, await Rag.WithDb(Api, db => db.Approvals.AsNoTracking().CountAsync(a => a.FactoryId == r.Factory)));

        // Sending needs an idempotency key; with one it is sent once, and the same key returns the same proposal.
        Assert.Equal("idempotency_key_required", await Code(await Apply(proposer, new { runId, @base = "t1", orderId = orderC }, dryRun: false), HttpStatusCode.BadRequest));
        var key = Guid.NewGuid().ToString("N");
        var sent = await Json(await Apply(proposer, new { runId, @base = "t1", orderId = orderC, note = "Buyer C needs it early" }, dryRun: false, key), HttpStatusCode.Created);
        var proposal = sent.GetProperty("proposal");
        Assert.Equal("PENDING_APPROVAL", proposal.GetProperty("status").GetString());
        var approvalId = proposal.GetProperty("approvalId").GetString()!;
        var again = await Json(await Apply(proposer, new { runId, @base = "t1", orderId = orderC, note = "Buyer C needs it early" }, dryRun: false, key), HttpStatusCode.OK);
        Assert.Equal(proposal.GetProperty("id").GetString(), again.GetProperty("proposal").GetProperty("id").GetString());
        Assert.True(again.GetProperty("proposal").GetProperty("replayed").GetBoolean());
        Assert.Equal("idempotency_key_reused", await Code(await Apply(proposer, new { runId, @base = "t1", orderId = (await Rag.WithDb(Api, db => db.ProductionOrders.FirstAsync(o => o.OrderNumber == r.OrderB))).Id }, dryRun: false, key), HttpStatusCode.Conflict));
        Assert.Equal(1, await Rag.WithDb(Api, db => db.ExcelAiActions.AsNoTracking().CountAsync(a => a.RunId == runId && a.Type == "APPLY_DRAFT")));
        Assert.Equal(1, await Rag.WithDb(Api, db => db.Approvals.AsNoTracking().CountAsync(a => a.FactoryId == r.Factory)));
        // Nothing reached the plan yet.
        Assert.Equal(0, await Rag.WithDb(Api, db => db.ProductionAllocations.AsNoTracking().CountAsync(a => a.OrderId == orderC)));

        // The approver sees it in the Approvals queue with what approving creates, the assumptions and the sources.
        var queue = await Json(await approver.GetAsync("/api/approvals?status=pending"), HttpStatusCode.OK);
        var entry = queue.GetProperty("items").EnumerateArray().Single(a => a.GetProperty("id").GetString() == approvalId);
        var shown = entry.GetProperty("excelAi");
        Assert.Equal(numberC, shown.GetProperty("orderNumber").GetString());
        Assert.Equal(2320, shown.GetProperty("proposed").GetInt32());
        Assert.Equal("Place 3000 more polos.", shown.GetProperty("question").GetString());
        Assert.NotEmpty(shown.GetProperty("assumptions").EnumerateArray());
        Assert.NotEmpty(shown.GetProperty("sources").EnumerateArray());
        Assert.Equal("Buyer C needs it early", shown.GetProperty("note").GetString());

        // Separation of duties: the proposer can't approve it.
        var self = await proposer.PostAsJsonAsync($"/api/approvals/{approvalId}/approve", new { });
        Assert.Equal("creator_cannot_approve", await Code(self, HttpStatusCode.Forbidden));
        Assert.Equal(0, await Rag.WithDb(Api, db => db.ProductionAllocations.AsNoTracking().CountAsync(a => a.OrderId == orderC)));

        // Another person approves: the allocation is created as them, through Planning, and linked back.
        var decided = await Json(await approver.PostAsJsonAsync($"/api/approvals/{approvalId}/approve", new { reason = "Fits." }), HttpStatusCode.OK);
        Assert.Equal("approved", decided.GetProperty("status").GetString());
        Assert.Equal("APPROVED", decided.GetProperty("excelAi").GetProperty("status").GetString());
        var made = await Rag.WithDb(Api, db => db.ProductionAllocations.AsNoTracking().Where(a => a.OrderId == orderC).ToListAsync());
        var allocation = Assert.Single(made);
        Assert.Equal((r.L1, 2320, "PLANNED"), (allocation.LineId, allocation.Quantity, allocation.Status));
        Assert.Equal((r.From, r.To), (allocation.PlannedStart, allocation.PlannedEnd));
        Assert.NotEqual(allocation.CreatedByEmail, proposal.GetProperty("createdByEmail").GetString());
        Assert.Contains("From Excel AI proposal", allocation.Notes);
        Assert.Equal(allocation.Id.ToString(), decided.GetProperty("excelAi").GetProperty("allocationIds")[0].GetString());
        var actions = await Rag.WithDb(Api, db => db.AuditLog.AsNoTracking().Where(a => a.FactoryId == r.Factory).Select(a => a.Action).ToListAsync());
        Assert.Contains("excel_ai.apply_previewed", actions);
        Assert.Contains("excel_ai.apply_proposed", actions);
        Assert.Contains("excel_ai.proposal_applied", actions);
        Assert.Contains("approval.approved", actions);
        Assert.Contains("planning.allocation_created", actions);
        var insight = await Rag.WithDb(Api, db => db.Insights.AsNoTracking().FirstAsync(i => i.FactoryId == r.Factory && i.AgentId == "excel-ai"));
        Assert.Equal(Stage.Approved, insight.Stage);

        // Decided once: approving again changes nothing.
        Assert.Equal(HttpStatusCode.Conflict, (await approver.PostAsJsonAsync($"/api/approvals/{approvalId}/approve", new { })).StatusCode);
        Assert.Single(await Rag.WithDb(Api, db => db.ProductionAllocations.AsNoTracking().Where(a => a.OrderId == orderC).ToListAsync()));
    }

    [DockerFact]
    public async Task A_proposal_the_plan_no_longer_fits_is_not_applied_at_all_and_stays_pending_until_rejected()
    {
        var r = await NewRig();
        var (orderC, _) = await NewOrder(r);
        using var proposer = await Client(R.PlanningOfficer, r.Factory);
        using var approver = await Client(R.FactoryManager, r.Factory);
        var runId = await ProposalRun(proposer, r);
        var sent = await Json(await Apply(proposer, new { runId, @base = "t1", orderId = orderC }, dryRun: false, Guid.NewGuid().ToString("N")), HttpStatusCode.Created);
        var approvalId = sent.GetProperty("proposal").GetProperty("approvalId").GetString()!;

        // Meanwhile the whole order is planned on line 3: 3,000 + 2,320 would exceed 3,000.
        await Rag.WithDb(Api, async db =>
        {
            db.ProductionAllocations.Add(new ProductionAllocation { OrderId = orderC, FactoryId = r.Factory, LineId = r.L3, Quantity = 3000, PlannedStart = r.From, PlannedEnd = r.To, CreatedByEmail = "tests@tests.local" });
            await db.SaveChangesAsync();
            return 0;
        });
        var refused = await approver.PostAsJsonAsync($"/api/approvals/{approvalId}/approve", new { });
        Assert.Equal("allocation_exceeds_order", await Code(refused, HttpStatusCode.Conflict));
        Assert.Equal(new[] { r.L3 }, await Rag.WithDb(Api, db => db.ProductionAllocations.AsNoTracking().Where(a => a.OrderId == orderC && a.Status != "CANCELLED").Select(a => a.LineId).ToListAsync()));
        Assert.Equal("PENDING_APPROVAL", await Rag.WithDb(Api, db => db.ExcelAiActions.AsNoTracking().Where(a => a.TargetId == approvalId).Select(a => a.Status).FirstAsync()));

        // The approver rejects it (a reason is required); the proposal is closed.
        Assert.Equal(HttpStatusCode.BadRequest, (await approver.PostAsJsonAsync($"/api/approvals/{approvalId}/reject", new { })).StatusCode);
        var rejected = await Json(await approver.PostAsJsonAsync($"/api/approvals/{approvalId}/reject", new { reason = "The order is already planned." }), HttpStatusCode.OK);
        Assert.Equal("rejected", rejected.GetProperty("status").GetString());
        Assert.Equal("REJECTED", await Rag.WithDb(Api, db => db.ExcelAiActions.AsNoTracking().Where(a => a.TargetId == approvalId).Select(a => a.Status).FirstAsync()));
    }

    [DockerFact]
    public async Task Figures_from_the_question_a_read_only_viewer_and_someone_without_planning_rights_cannot_send_proposals()
    {
        var r = await NewRig();
        var (orderC, _) = await NewOrder(r);
        using var planner = await Client(R.PlanningOfficer, r.Factory);
        var given = (await Ask(planner, await NewSession(planner), "My numbers.",
            Calls(new { tool = "propose_allocation", args = new { smv = 12, quantity = 100, given = new { workingDays = 2, minutesPerDay = 480, lines = new object[] { new { name = "A", operators = 10, efficiencyPct = 50 } } } } }),
            Done)).Run;
        Assert.Equal("given_numbers", await Code(await Apply(planner, new { runId = given, @base = "t1", orderId = orderC }, dryRun: true), HttpStatusCode.Conflict));

        using var viewer = await Client(R.ManagementViewer, r.Factory);
        Assert.Equal(HttpStatusCode.Forbidden, (await Apply(viewer, new { runId = given, @base = "t1", orderId = orderC }, dryRun: true)).StatusCode);

        // A merchandiser may use Excel AI but not create allocations.
        using var merch = await Client(R.Merchandiser, r.Factory);
        var mRun = await ProposalRun(merch, r);
        var status = (await Apply(merch, new { runId = mRun, @base = "t1", orderId = orderC }, dryRun: true)).StatusCode;
        Assert.Equal(HttpStatusCode.Forbidden, status);
    }

    // ── Rulesets ────────────────────────────────────────────────────────────

    [DockerFact]
    public async Task New_analysis_rules_take_effect_only_when_another_administrator_approves_them()
    {
        var r = await NewRig();
        using var admin1 = await Client(R.FactoryAdmin, r.Factory);
        using var admin2 = await Client(R.FactoryAdmin, r.Factory);
        using var planner = await Client(R.PlanningOfficer, r.Factory);
        var q = $"?factoryId={r.Factory}";

        Assert.Equal(HttpStatusCode.Forbidden, (await planner.PostAsJsonAsync("/api/excel-ai/rulesets", new { factoryId = r.Factory, @params = new { maxUtilizationPct = 85 }, changeNote = "x" })).StatusCode);
        Assert.Equal("invalid_ruleset", await Code(await admin1.PostAsJsonAsync("/api/excel-ai/rulesets", new { factoryId = r.Factory, @params = new { maxUtilizationPct = 400 }, changeNote = "x" }), HttpStatusCode.BadRequest));
        Assert.Equal("change_note_required", await Code(await admin1.PostAsJsonAsync("/api/excel-ai/rulesets", new { factoryId = r.Factory, @params = new { maxUtilizationPct = 85 } }), HttpStatusCode.BadRequest));
        var v1 = await Json(await admin1.PostAsJsonAsync("/api/excel-ai/rulesets", new { factoryId = r.Factory, @params = new { maxUtilizationPct = 85 }, changeNote = "Lines run hot in winter." }), HttpStatusCode.Created);
        Assert.Equal((1, "PENDING_APPROVAL"), (v1.GetProperty("version").GetInt32(), v1.GetProperty("status").GetString()));
        Assert.Equal("ruleset_pending", await Code(await admin2.PostAsJsonAsync("/api/excel-ai/rulesets", new { factoryId = r.Factory, @params = new { maxUtilizationPct = 80 }, changeNote = "y" }), HttpStatusCode.Conflict));

        // Still the defaults while it waits; the proposer can't approve it.
        Assert.Equal("default rules", (await Json(await planner.GetAsync($"/api/excel-ai/status{q}"), HttpStatusCode.OK)).GetProperty("ruleset").GetProperty("label").GetString());
        var id1 = v1.GetProperty("id").GetString();
        Assert.Equal("creator_cannot_approve", await Code(await admin1.PostAsJsonAsync($"/api/excel-ai/rulesets/{id1}/approve", new { }), HttpStatusCode.Forbidden));
        Assert.Equal("ACTIVE", (await Json(await admin2.PostAsJsonAsync($"/api/excel-ai/rulesets/{id1}/approve", new { note = "Agreed." }), HttpStatusCode.OK)).GetProperty("status").GetString());
        var status = (await Json(await planner.GetAsync($"/api/excel-ai/status{q}"), HttpStatusCode.OK)).GetProperty("ruleset");
        Assert.Equal(("ruleset v1", 85m), (status.GetProperty("label").GetString(), status.GetProperty("maxUtilizationPct").GetDecimal()));

        // v2 is rejected (a reason is required): v1 stays in force. v3 approved: v1 is retired.
        var id2 = (await Json(await admin2.PostAsJsonAsync("/api/excel-ai/rulesets", new { factoryId = r.Factory, @params = new { maxUtilizationPct = 95 }, changeNote = "More output." }), HttpStatusCode.Created)).GetProperty("id").GetString();
        Assert.Equal("reason_required", await Code(await admin1.PostAsJsonAsync($"/api/excel-ai/rulesets/{id2}/reject", new { }), HttpStatusCode.BadRequest));
        Assert.Equal("REJECTED", (await Json(await admin1.PostAsJsonAsync($"/api/excel-ai/rulesets/{id2}/reject", new { note = "Too high." }), HttpStatusCode.OK)).GetProperty("status").GetString());
        var id3 = (await Json(await admin2.PostAsJsonAsync("/api/excel-ai/rulesets", new { factoryId = r.Factory, @params = new { maxUtilizationPct = 88, minBatch = 200 }, changeNote = "Middle ground." }), HttpStatusCode.Created)).GetProperty("id").GetString();
        await Json(await admin1.PostAsJsonAsync($"/api/excel-ai/rulesets/{id3}/approve", new { }), HttpStatusCode.OK);
        // The proposer may withdraw their own change (a rejection with a reason).
        var id4 = (await Json(await admin1.PostAsJsonAsync("/api/excel-ai/rulesets", new { factoryId = r.Factory, @params = new { maxUtilizationPct = 70 }, changeNote = "Typo." }), HttpStatusCode.Created)).GetProperty("id").GetString();
        Assert.Equal("REJECTED", (await Json(await admin1.PostAsJsonAsync($"/api/excel-ai/rulesets/{id4}/reject", new { note = "Withdrawn: wrong value." }), HttpStatusCode.OK)).GetProperty("status").GetString());
        var list = await Json(await planner.GetAsync($"/api/excel-ai/rulesets{q}"), HttpStatusCode.OK);
        Assert.Equal(new[] { (4, "REJECTED"), (3, "ACTIVE"), (2, "REJECTED"), (1, "RETIRED") },
            list.GetProperty("versions").EnumerateArray().Select(v => (v.GetProperty("version").GetInt32(), v.GetProperty("status").GetString()!)));
        Assert.Equal(200, list.GetProperty("active").GetProperty("minBatch").GetInt32());
        var audit = await Rag.WithDb(Api, db => db.AuditLog.AsNoTracking().Where(a => a.FactoryId == r.Factory && a.Action.StartsWith("excel_ai.ruleset_")).Select(a => a.Action).ToListAsync());
        Assert.Equal(new[] { "excel_ai.ruleset_approved", "excel_ai.ruleset_approved", "excel_ai.ruleset_proposed", "excel_ai.ruleset_proposed", "excel_ai.ruleset_proposed", "excel_ai.ruleset_proposed", "excel_ai.ruleset_rejected", "excel_ai.ruleset_rejected" },
            audit.OrderBy(x => x));
    }

    // ── Templates ───────────────────────────────────────────────────────────

    [DockerFact]
    public async Task A_template_runs_the_saved_calculations_again_on_moved_dates_without_the_model()
    {
        var r = await NewRig();
        using var planner = await Client(R.PlanningOfficer, r.Factory);
        var runId = await ProposalRun(planner, r);
        var t = await Json(await planner.PostAsJsonAsync("/api/excel-ai/templates", new { runId, name = "Weekly polo capacity" }), HttpStatusCode.Created);
        Assert.Equal(new[] { "propose_allocation" }, t.GetProperty("tools").EnumerateArray().Select(x => x.GetString()));
        var templateId = t.GetProperty("id").GetString();
        Assert.Single((await Json(await planner.GetAsync($"/api/excel-ai/templates?factoryId={r.Factory}"), HttpStatusCode.OK)).EnumerateArray());

        // Pretend it was saved a week ago: the run moves every date 7 days.
        await Rag.WithDb(Api, async db =>
        {
            var row = await db.ExcelAiTemplates.FirstAsync(x => x.Id == Guid.Parse(templateId!));
            var def = System.Text.Json.Nodes.JsonNode.Parse(row.DefinitionJson)!;
            def["baseDate"] = D(Today.AddDays(-7));
            row.DefinitionJson = def.ToJsonString();
            await db.SaveChangesAsync();
            return 0;
        });
        var calls = Api.ExcelAiRequests.Count;
        var ran = await Json(await planner.PostAsync($"/api/excel-ai/templates/{templateId}/run", null), HttpStatusCode.OK);
        Assert.Equal((7, 1, 0), (ran.GetProperty("daysShifted").GetInt32(), ran.GetProperty("steps").GetInt32(), ran.GetProperty("failed").GetInt32()));
        Assert.Equal(calls, Api.ExcelAiRequests.Count);                     // the model was not asked
        var newRun = Guid.Parse(ran.GetProperty("runId").GetString()!);
        var step = await Rag.WithDb(Api, db => db.ExcelAiRunSteps.AsNoTracking().FirstAsync(s => s.RunId == newRun && s.Type == "TOOL"));
        Assert.Equal("OK", step.Status);
        var args = JsonDocument.Parse(step.InputRedactedJson).RootElement.GetProperty("args");
        Assert.Equal((D(r.From.AddDays(7)), D(r.To.AddDays(7))), (args.GetProperty("from").GetString(), args.GetProperty("to").GetString()));

        // It reads as a normal answer in a new analysis: a table, the sources, the actions (apply works on it).
        var session = await Json(await planner.GetAsync($"/api/excel-ai/sessions/{ran.GetProperty("sessionId").GetString()}"), HttpStatusCode.OK);
        var answer = session.GetProperty("messages").EnumerateArray().Single(m => m.GetProperty("role").GetString() == "ASSISTANT").GetProperty("content");
        Assert.False(answer.GetProperty("aiGenerated").GetBoolean());
        Assert.Equal(new[] { "summary", "table", "sources", "actions" }, answer.GetProperty("blocks").EnumerateArray().Select(b => b.GetProperty("type").GetString()));
        Assert.Contains("without the AI model", answer.GetProperty("blocks")[0].GetProperty("text").GetString());

        // Only the owner sees, renames, runs and deletes it.
        using var other = await Client(R.PlanningOfficer, r.Factory);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsync($"/api/excel-ai/templates/{templateId}/run", null)).StatusCode);
        Assert.Equal("Polo capacity", (await Json(await planner.PutAsJsonAsync($"/api/excel-ai/templates/{templateId}", new { title = "Polo capacity" }), HttpStatusCode.OK)).GetProperty("name").GetString());
        await Json(await planner.DeleteAsync($"/api/excel-ai/templates/{templateId}"), HttpStatusCode.OK);
        Assert.Empty((await Json(await planner.GetAsync($"/api/excel-ai/templates?factoryId={r.Factory}"), HttpStatusCode.OK)).EnumerateArray());

        // A read-only viewer can't save templates.
        using var viewer = await Client(R.ManagementViewer, r.Factory);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsJsonAsync("/api/excel-ai/templates", new { runId, name = "x" })).StatusCode);
    }
}
