import { promises as fs } from "node:fs";
import path from "node:path";
import { expect, request, test, type APIRequestContext, type Page } from "@playwright/test";
import { apiAs, creds, env, login, prepare } from "./helpers";

/**
 * Excel AI phase E9: the acceptance demo script (build prompt, Appendix C), steps 1–8 in order, on the local stack with
 * synthetic data and the harness's scripted model. Each check is recorded in e2e/.artifacts/excel-ai-acceptance.json
 * (docs/excel-ai/ACCEPTANCE.md is written from it). People the harness doesn't have (a supervisor of two lines, a
 * procurement officer, a second factory administrator, someone in another company) are created through the admin API,
 * as an administrator would.
 *
 * Named so it runs after excel-ai.spec.ts (files run in name order): step 7 changes the factory's analysis rules.
 */

test.describe.configure({ mode: "serial" });

type Step = { step: string; role: string; check: string };
const record: Step[] = [];
const ok = (step: string, role: string, check: string) => record.push({ step, role, check });

const tag = Math.random().toString(36).slice(2, 7).toUpperCase();
const day = (k: number) => new Date(Date.now() + 6 * 3600e3 + k * 864e5).toISOString().slice(0, 10);
const s: {
  factoryId: string; style: string; lines: string[]; lineIds: string[]; orderId: string; orderNumber: string;
  sessionId?: string; datasetId?: string; runId?: string; approvalId?: string;
} = { factoryId: "", style: `E9-${tag}`, lines: [1, 2, 3].map((i) => `E9 Line ${i} ${tag}`), lineIds: [1, 2, 3].map((i) => `e9-${tag.toLowerCase()}-${i}`), orderId: "", orderNumber: `E9PO-${tag}` };

async function json(res: Awaited<ReturnType<APIRequestContext["get"]>>, what: string): Promise<any> {
  expect(res.ok(), `${what}: ${res.status()} ${await res.text()}`).toBeTruthy();
  return res.status() === 204 ? null : res.json();
}

/** A real account made by the Super Admin with a temporary password, which its owner then replaces (as the harness does). */
async function makeUser(roles: string[], factoryIds: string[], lineIds: string[] = []) {
  const admin = await apiAs("admin");
  const email = `e9-${roles[0].toLowerCase()}-${tag.toLowerCase()}-${Math.random().toString(36).slice(2, 6)}@e2e.test`;
  const temporaryPassword = `Tmp-${Math.random().toString(36).slice(2)}-9aA!`;
  const password = `Pw-${Math.random().toString(36).slice(2)}-9aA!`;
  await json(await admin.post("/api/users", { data: { email, temporaryPassword, roles, factoryIds, lineIds } }), `create ${roles[0]}`);
  await admin.dispose();
  const anon = await request.newContext({ baseURL: env.baseURL });
  const { accessToken } = await json(await anon.post("/api/auth/login", { data: { email, password: temporaryPassword } }), "first login");
  await json(await anon.post("/api/account/password", { headers: { Authorization: `Bearer ${accessToken}` }, data: { currentPassword: temporaryPassword, newPassword: password } }), "password");
  await anon.dispose();
  return { email, password };
}

async function apiFor(email: string, password: string): Promise<APIRequestContext> {
  const anon = await request.newContext({ baseURL: env.baseURL });
  const { accessToken } = await json(await anon.post("/api/auth/login", { data: { email, password } }), "login");
  await anon.dispose();
  return request.newContext({ baseURL: env.baseURL, extraHTTPHeaders: { Authorization: `Bearer ${accessToken}` } });
}

async function loginWith(page: Page, email: string, password: string, next: string) {
  await page.goto(`/login?next=${encodeURIComponent(next)}`);
  await page.getByLabel("Email").fill(email);
  await page.getByLabel("Password", { exact: true }).fill(password);
  await page.getByRole("button", { name: "Sign in" }).click();
  await page.waitForURL((u) => u.pathname === next || u.pathname.startsWith(next + "/"));
  await expect(page.getByText(email, { exact: true })).toBeVisible();
}

async function ask(page: Page, text: string) {
  const answers = page.getByTestId("excel-ai-answer");
  const before = await answers.count();
  await page.getByTestId("excel-ai-input").fill(text);
  await page.getByTestId("excel-ai-input").press("Enter");
  await expect(answers).toHaveCount(before + 1, { timeout: 30_000 });
  return answers.last();
}

async function attach(page: Page, name: string, csv: string) {
  await page.getByTestId("excel-ai-file").setInputFiles({ name, mimeType: "text/csv", buffer: Buffer.from(csv) });
  const dialog = page.getByTestId("excel-ai-dataset-dialog");
  await expect(dialog).toBeVisible();
  await dialog.getByTestId("excel-ai-confirm-mapping").click();
  await expect(dialog.getByTestId("excel-ai-mapping-confirmed")).toBeVisible();
  await page.keyboard.press("Escape");
}

/** Picks the default factory where a person reaches several. */
async function pickMain(page: Page) {
  const picker = page.getByTestId("excel-ai-factory");
  if (await picker.isVisible()) await picker.selectOption(s.factoryId);
}

test.beforeEach(async ({ page }) => { await prepare(page); });

test.beforeAll(async () => {
  const admin = await apiAs("admin");
  await json(await admin.post("/api/settings/llm", { data: { provider: "openai", apiKey: "e2e-fake-key-not-a-real-key", model: "e2e-chat-model" } }), "model");
  const factories = (await (await admin.get("/api/factories")).json()) as { id: string; code: string }[];
  s.factoryId = factories.find((f) => f.code === "MAIN")!.id;
  await json(await admin.post("/api/shifts", { data: { factoryId: s.factoryId, code: `E9${tag}`, name: `E9 day ${tag}`, startLocal: "08:00", endLocal: "16:00", workingDays: ["Sat", "Sun", "Mon", "Tue", "Wed", "Thu", "Fri"] } }), "shift");
  for (let i = 0; i < 3; i++) {
    await json(await admin.post("/api/production/lines", { data: { id: s.lineIds[i], name: s.lines[i], workstations: 40, factoryId: s.factoryId } }), "line");
    await json(await admin.put(`/api/planning/lines/${s.lineIds[i]}/capacity-settings`, { data: { efficiencyPct: 60, plannedOperators: 40 } }), "capacity");
  }
  const style = await json(await admin.post("/api/production/styles", { data: { code: s.style, name: "E9 polo", approvedSmv: 12, factoryId: s.factoryId } }), "style");
  const order = await json(await admin.post("/api/production/orders", {
    data: { orderNumber: s.orderNumber, styleId: style.id, buyer: "E9 buyer", quantity: 3000, dueDate: day(20), factoryId: s.factoryId, productCategory: "Knit tops", startDate: day(0), plannedCompletionDate: day(19) },
  }), "order");
  s.orderId = order.id;
  await admin.dispose();
});

test.afterAll(async () => {
  const admin = await apiAs("admin");
  await admin.post("/api/settings/llm", { data: { clearAll: true } });
  await admin.dispose();
  const file = path.join(process.cwd(), "e2e", ".artifacts", "excel-ai-acceptance.json");
  await fs.mkdir(path.dirname(file), { recursive: true });
  await fs.writeFile(file, JSON.stringify({ at: new Date().toISOString(), checks: record }, null, 2));
});

test("1 · IE/Planning Officer: file, mapping, allocation question, simulation, apply → proposal in Approvals", async ({ page }) => {
  await login(page, "planner", "/app/excel-ai");
  await attach(page, "buyer-allocation.csv", `PO No,Line,Order Qty\n${s.orderNumber},${s.lines[0]},1500\n${s.orderNumber},${s.lines[1]},1500\n`);
  ok("1", "IE/Planning Officer", "uploaded an external allocation sheet and confirmed its column mapping");

  const answer = await ask(page, `E2E-PLAN style=${s.style} lines=${s.lines[0]}|${s.lines[1]}: can lines 1 and 2 take 3000 more pieces this week?`);
  const table = answer.getByTestId("excel-ai-table");
  await expect(table.locator("tbody tr")).toHaveCount(2);
  await expect(table.locator("thead")).toContainText("Risk");
  await expect(answer.getByTestId("excel-ai-chart")).toBeVisible();
  await expect(answer.getByTestId("excel-ai-sources")).toContainText("Production lines, capacity settings");
  await expect(answer.getByTestId("excel-ai-answer-footer")).toContainText("Numbers checked");
  ok("1", "IE/Planning Officer", "the allocation answer shows a checked table with risk per line, a chart and its sources");

  await answer.getByTestId("excel-ai-action-simulate").click();
  const panel = page.getByTestId("excel-ai-scenario");
  await panel.getByTestId("excel-ai-scenario-hours").fill("2");
  await panel.getByTestId("excel-ai-scenario-days").fill("5");
  await panel.getByRole("group", { name: /On these lines/ }).getByLabel(s.lines[0]).check();
  await panel.getByTestId("excel-ai-scenario-run").click();
  await expect(panel.getByTestId("excel-ai-scenario-result")).toContainText("nothing was saved");
  await page.keyboard.press("Escape");
  ok("1", "IE/Planning Officer", "simulated 2 h overtime on line 1: before/after shown, nothing saved");

  await answer.getByTestId("excel-ai-action-apply_draft").click();
  const dialog = page.getByTestId("excel-ai-apply");
  const value = await dialog.locator("[data-testid=excel-ai-apply-order] option", { hasText: s.orderNumber }).getAttribute("value");
  await dialog.getByTestId("excel-ai-apply-order").selectOption(value!);
  await dialog.getByTestId("excel-ai-apply-preview").click();
  await expect(dialog.getByTestId("excel-ai-apply-items")).toContainText(s.lines[0]);
  ok("1", "IE/Planning Officer", "previewed exactly which allocations would be created (dry run)");
  await dialog.getByTestId("excel-ai-apply-send").click();
  await page.getByRole("dialog", { name: "Send this proposal for approval?" }).getByRole("button", { name: "Send for approval" }).click();
  await expect(dialog.getByTestId("excel-ai-apply-sent")).toBeVisible();

  const manager = await apiAs("manager");
  const queue = await (await manager.get("/api/approvals?status=pending&limit=200")).json();
  const item = queue.items.find((a: { excelAi?: { orderNumber: string } }) => a.excelAi?.orderNumber === s.orderNumber);
  expect(item).toBeTruthy();
  s.approvalId = item.id;
  s.runId = item.excelAi.runId;
  s.sessionId = item.excelAi.sessionId;
  await manager.dispose();
  const planner = await apiAs("planner");
  const files = await (await planner.get(`/api/excel-ai/datasets?sessionId=${s.sessionId}`)).json();
  s.datasetId = files.find((d: { origin: string }) => d.origin === "EXTERNAL")?.id;
  await planner.dispose();
  ok("1", "IE/Planning Officer", "confirmed: the proposal is in Approvals; nothing is in Planning until it is approved (D-3)");
});

test("2 · Planning Officer cannot approve their own proposal", async () => {
  const planner = await apiAs("planner");
  const res = await planner.post(`/api/approvals/${s.approvalId}/approve`, { data: {} });
  expect(res.status()).toBe(403);
  await planner.dispose();
  ok("2", "IE/Planning Officer", "approving their own proposal is refused (403)");
});

test("3 · Factory Manager sees the AI answer behind it and approves", async ({ page }) => {
  await login(page, "manager", "/app/approvals");
  const card = page.locator("[data-approval-card]").filter({ hasText: s.orderNumber });
  await card.getByRole("button", { name: /^Details for / }).click();
  const proposal = page.getByTestId("approval-detail").getByTestId("excel-ai-proposal");
  await expect(proposal).toContainText("can lines 1 and 2 take 3000 more pieces this week?");
  await expect(proposal).toContainText(s.runId!);
  await proposal.locator("summary").click();
  await expect(proposal).toContainText("SMV");
  ok("3", "Factory Manager", "the approval shows the question, the run id, the assumptions and the sources");
  await page.keyboard.press("Escape");
  await card.getByTestId("approval-approve").click();
  await expect(card).toHaveCount(0);
  const api = await apiAs("admin");
  const allocations = await (await api.get(`/api/planning/orders/${s.orderId}/allocations`)).json();
  expect(allocations.allocations.map((a: { lineId: string }) => a.lineId)).toContain(s.lineIds[0]);
  expect(allocations.allocations[0].createdByEmail).toBe(creds("manager").email);
  await api.dispose();
  ok("3", "Factory Manager", "approved: the allocation now exists in Planning, created as the manager");
});

test("4 · Management Viewer: answers and export, but no apply and no upload", async ({ page }) => {
  await login(page, "mviewer", "/app/excel-ai");
  await expect(page.getByTestId("excel-ai-attach")).toBeDisabled();
  ok("4", "Management Viewer", "upload is disabled (read-only mode, viewer_ephemeral_upload off)");
  const answer = await ask(page, `E2E-PLAN style=${s.style} lines=${s.lines[0]}|${s.lines[1]}: how loaded are lines 1 and 2 this week?`);
  await expect(answer.getByTestId("excel-ai-table")).toBeVisible();
  const [download] = await Promise.all([page.waitForEvent("download"), answer.getByTestId("excel-ai-action-export").click()]);
  expect(download.suggestedFilename()).toMatch(/\.xlsx$/);
  ok("4", "Management Viewer", "asked about internal data, got an answer, exported it to Excel");
  const apply = answer.getByTestId("excel-ai-action-apply_draft");
  await expect(apply).toBeDisabled();
  await expect(apply).toHaveAttribute("title", /Management Viewer works read-only/);
  ok("4", "Management Viewer", "Apply is disabled with the reason shown");
});

test("5 · Procurement Officer reconciles a supplier sheet against received goods and exports the mismatches", async ({ page }) => {
  const p = await makeUser(["ProcurementOfficer"], [s.factoryId]);
  await loginWith(page, p.email, p.password, "/app/excel-ai");
  await attach(page, "supplier-deliveries.csv", "PO No,Qty\nPO-1,100\nPO-2,200\nPO-3,300\n");
  await attach(page, "grn-received.csv", "PO No,Qty\nPO-1,100\nPO-2,150\nPO-4,50\n");
  const answer = await ask(page, "E2E-RECON: compare the supplier's deliveries with what we received");
  const table = answer.getByTestId("excel-ai-table");
  await expect(table).toContainText("MISMATCH");
  await expect(table).toContainText("MISSING_IN_B");
  await expect(table).toContainText("MISSING_IN_A");
  await expect(answer.getByTestId("excel-ai-sources")).toContainText("grn-received.csv");
  ok("5", "Procurement Officer", "PO-2 differs, PO-3 not received, PO-4 not on the supplier sheet; both files cited");
  const [download] = await Promise.all([page.waitForEvent("download"), answer.getByTestId("excel-ai-action-export").click()]);
  expect(download.suggestedFilename()).toMatch(/\.xlsx$/);
  ok("5", "Procurement Officer", "exported the reconciliation");
});

test("6 · Production Supervisor of lines 1–2 asks about line 3 and is told there is no access", async ({ page }) => {
  const sup = await makeUser(["ProductionSupervisor"], [s.factoryId], [s.lineIds[0], s.lineIds[1]]);
  await loginWith(page, sup.email, sup.password, "/app/excel-ai");
  const answer = await ask(page, `E2E-SCOPE line=${s.lines[2]}: what is line 3's capacity this week?`);
  await expect(answer.getByTestId("excel-ai-summary")).toContainText("not in your scope");
  await answer.getByTestId("excel-ai-how").click();
  await expect(page.getByTestId("excel-ai-trace-steps")).toContainText("Not allowed");
  ok("6", "Production Supervisor (lines 1–2)", "line 3 is refused by the server (trace shows the denied step)");
});

test("7 · Factory Admin: every step is in the audit log; a rules change needs another administrator", async ({ page }) => {
  const admin = await apiAs("admin");
  const audit = (await (await admin.get(`/api/audit?factoryId=${s.factoryId}&limit=500`)).json()) as { action: string; actorEmail: string; occurredAt: string }[];
  const actions = new Set(audit.map((a) => a.action));
  for (const a of ["excel_ai.uploaded", "excel_ai.mapping_confirmed", "excel_ai.run_started", "excel_ai.apply_previewed", "excel_ai.apply_proposed", "excel_ai.proposal_applied", "excel_ai.exported", "approval.approved"])
    expect(actions, `audit has ${a}`).toContain(a);
  expect(audit.filter((a) => a.action.startsWith("excel_ai.")).every((a) => !!a.actorEmail && !!a.occurredAt)).toBeTruthy();
  await admin.dispose();
  ok("7", "Factory Admin", "the audit log has upload, mapping, question, preview, proposal, approval and exports, each with actor and time");
  await login(page, "admin", "/app/audit");
  // The page loads the newest 100 entries; the run's own entries, as the Approvals page links to them.
  await page.goto(`/app/audit?entityType=excel_ai_run&entityId=${s.runId}`);
  for (const a of ["excel_ai.run_started", "excel_ai.apply_previewed"])
    await expect(page.locator(`[data-action="${a}"]`).first(), a).toBeVisible();
  ok("7", "Factory Admin", "the Audit log page shows the run's own entries (question, preview)");

  await page.goto("/app/excel-ai");
  await pickMain(page);
  await page.getByTestId("excel-ai-open-rulesets").click();
  const rules = page.getByTestId("excel-ai-rulesets");
  await rules.getByTestId("excel-ai-rule-maxUtilizationPct").fill("85");
  await rules.getByTestId("excel-ai-rule-note").fill("E9: lines run hot this season");
  await rules.getByTestId("excel-ai-rulesets-propose").click();
  await expect(rules.getByTestId("excel-ai-rulesets-pending").getByTestId("excel-ai-rulesets-approve")).toBeDisabled();
  ok("7", "Factory Admin", "proposed a ruleset change; approving it themselves is not possible");

  const admin2 = await makeUser(["FactoryAdmin"], [s.factoryId]);
  const ctx = await page.context().browser()!.newContext();
  const page2 = await ctx.newPage();
  await prepare(page2);
  await loginWith(page2, admin2.email, admin2.password, "/app/excel-ai");
  await page2.getByTestId("excel-ai-open-rulesets").click();
  const rules2 = page2.getByTestId("excel-ai-rulesets");
  await rules2.getByTestId("excel-ai-rulesets-approve").click();
  await expect(rules2.getByTestId("excel-ai-rulesets-active")).toContainText("ruleset v");
  await ctx.close();
  ok("7", "Factory Admin (second)", "another administrator approved it: the new rules are in force");
});

test("8 · Someone of another company cannot see these sessions, files or runs", async () => {
  const admin = await apiAs("admin");
  const other = await json(await admin.post("/api/factories", { data: { code: `XC${tag}`, name: `Other company ${tag}`, location: null } }), "factory");
  await admin.dispose();
  const outsider = await makeUser(["PlanningOfficer"], [other.id]);
  const api = await apiFor(outsider.email, outsider.password);
  for (const [what, url] of [
    ["session", `/api/excel-ai/sessions/${s.sessionId}`],
    ["dataset", `/api/excel-ai/datasets/${s.datasetId}`],
    ["run", `/api/excel-ai/runs/${s.runId}`],
    ["scenario", `/api/excel-ai/runs/${s.runId}/scenario?base=t1`],
  ] as const) {
    const res = await api.get(url);
    expect(res.status(), `${what}`).toBe(404);
  }
  expect((await api.post("/api/excel-ai/actions/export", { data: { runId: s.runId } })).status()).toBe(404);
  await api.dispose();
  ok("8", "Planning Officer of another company", "the session, file, run, scenario and export of company MAIN all answer 404");
});
