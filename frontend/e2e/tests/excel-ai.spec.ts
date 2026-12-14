import { expect, test, type Page } from "@playwright/test";
import { apiAs, creds, fakeLlmStats, login, prepare } from "./helpers";

/**
 * Excel AI Analysis (phase E6), end to end against the real API with the
 * harness's scripted model (e2e/run-e2e.mjs, excelAiReply): the degraded state,
 * a manager's journey from attaching a sheet to a checked allocation, its table,
 * chart, actions and scenario panel (golden tests GT-1/GT-2 in the browser), a
 * supervisor refused a line outside their scope (GT-4), a Bangla question, the
 * read-only Management Viewer, the offline state and the narrow-screen drawer.
 */

test.describe.configure({ mode: "serial" });

async function setModel(enabled: boolean) {
  const admin = await apiAs("admin");
  const res = await admin.post("/api/settings/llm", {
    data: enabled ? { provider: "openai", apiKey: "e2e-fake-key-not-a-real-key", model: "e2e-chat-model" } : { clearAll: true },
  });
  expect(res.status()).toBe(200);
  await admin.dispose();
}

/** Ask with the keyboard (Enter sends) and wait for the answer. */
async function ask(page: Page, text: string) {
  const answers = page.getByTestId("excel-ai-answer");
  const before = await answers.count();
  const input = page.getByTestId("excel-ai-input");
  await input.fill(text);
  await input.press("Enter");
  await expect(answers).toHaveCount(before + 1, { timeout: 30_000 });
  return answers.last();
}

const ORDERS_CSV = "PO No,Line,Order Qty\nPO-1,L1,100\nPO-2,L2,50\nPO-3,L1,70\n";

test.beforeEach(async ({ page }) => {
  await prepare(page);
});

test.afterAll(async () => {
  await setModel(false);
});

test("without a language model the page is degraded: sources and saved analyses still show, Send is off", async ({ page }) => {
  await setModel(false);
  await login(page, "manager", "/app/excel-ai");
  await expect(page.getByTestId("excel-ai-health")).toContainText("Degraded");
  await page.getByTestId("excel-ai-input").fill("Anything");
  await expect(page.getByTestId("excel-ai-send")).toBeDisabled();
  await expect(page.getByTestId("excel-ai-send-reason")).toContainText("No language model is configured");
  await expect(page.getByTestId("excel-ai-internal-sources")).toBeVisible();
  await expect(page.getByTestId("excel-ai-recent")).toBeVisible();
});

test("a manager attaches a sheet, gets a checked allocation, reads it as a table and a chart, and simulates overtime", async ({ page, context }) => {
  await setModel(true);
  await context.grantPermissions(["clipboard-read", "clipboard-write"]);
  await login(page, "manager", "/app/excel-ai");
  await expect(page.getByTestId("excel-ai-health")).toContainText("Online");

  // The rules every calculation uses, from the chip.
  await page.getByTestId("excel-ai-ruleset-chip").click();
  const rules = page.getByTestId("excel-ai-ruleset");
  await expect(rules).toContainText("Highest planned line utilisation");
  await expect(rules).toContainText("90%");
  await expect(rules).toContainText("the defaults apply");
  await page.keyboard.press("Escape");

  // Attach a sheet: it is checked, its columns confirmed, and it becomes the active workbook.
  await page.getByTestId("excel-ai-file").setInputFiles({ name: "e2e-orders.csv", mimeType: "text/csv", buffer: Buffer.from(ORDERS_CSV) });
  const dataset = page.getByTestId("excel-ai-dataset-dialog");
  await expect(dataset).toBeVisible();
  await dataset.getByTestId("excel-ai-confirm-mapping").click();
  await expect(dataset.getByTestId("excel-ai-mapping-confirmed")).toBeVisible();
  await page.keyboard.press("Escape");
  await expect(page.getByTestId("excel-ai-files-chip")).toContainText("e2e-orders.csv · 1 sheet(s) · 3 rows");
  await expect(page.getByTestId("excel-ai-attached")).toContainText("e2e-orders.csv");

  // GT-1: the server's allocator places 2,320 on line A and leaves 680; every number is checked.
  const answer = await ask(page, "E2E-ALLOC: can lines A and B take 3000 more pieces this week?");
  await expect(answer.getByTestId("excel-ai-summary")).toContainText("Line A can take 2320 more pieces; 680 stay unallocated");
  await expect(answer.getByTestId("excel-ai-answer-footer")).toContainText("Numbers checked");
  await expect(answer.getByTestId("excel-ai-answer-rules")).toHaveText("Rules: default rules");
  const table = answer.getByTestId("excel-ai-table");
  const rows = table.locator("tbody tr");
  await expect(rows).toHaveCount(2);
  await expect(rows.first()).toContainText("Line A");
  await expect(rows.first()).toContainText("2,320");
  await expect(table.locator("tfoot")).toContainText("Total");

  // Sort: line names ascending, then descending.
  const sortByLine = table.getByRole("button", { name: /^Sort by line/i });
  await sortByLine.click();
  await expect(rows.first()).toContainText("Line A");
  await sortByLine.click();
  await expect(rows.first()).toContainText("Line B");
  await expect(table.locator("th").first()).toHaveAttribute("aria-sort", "descending");

  // Copy pastes into Excel as cells.
  await table.getByTestId("excel-ai-table-copy").click();
  await expect(page.getByText("Table copied. Paste it into Excel.")).toBeVisible();
  const copied = await page.evaluate(() => navigator.clipboard.readText());
  expect(copied.split("\n")[1]).toMatch(/^Line B\t3960\t0\t/);

  // The chart and its data-table alternative.
  const chart = answer.getByTestId("excel-ai-chart");
  await expect(chart.getByRole("img", { name: "Chart: Pieces by line" })).toBeVisible();
  // The bars are really drawn (Recharts reads React elements with react-is; it must match the React that renders).
  await expect(chart.locator(".recharts-bar-rectangle").first()).toBeVisible();
  await chart.getByTestId("excel-ai-chart-toggle").click();
  await expect(chart.getByTestId("excel-ai-chart-table")).toContainText("Line A");

  // Actions: only what this person may do. Figures given in the question can't go into the plan.
  const actions = answer.getByTestId("excel-ai-actions");
  await expect(actions.getByTestId("excel-ai-action-apply_draft")).toBeDisabled();
  await expect(actions.getByTestId("excel-ai-action-apply_draft")).toHaveAttribute("title", /came from your question/);
  await expect(actions.getByTestId("excel-ai-action-export")).toBeEnabled();
  await actions.getByTestId("excel-ai-action-chart").click();
  const full = page.getByTestId("excel-ai-chart-dialog");
  await expect(full).toBeVisible();
  await expect(full.getByTestId("excel-ai-chart-download")).toBeEnabled();
  await page.keyboard.press("Escape");

  // GT-2 in the scenario panel: 2 h overtime for 5 days on line A places everything; nothing is saved.
  await actions.getByTestId("excel-ai-action-simulate").click();
  const panel = page.getByTestId("excel-ai-scenario");
  await expect(panel.getByTestId("excel-ai-scenario-base")).toContainText("3,000 pieces");
  await panel.getByTestId("excel-ai-scenario-hours").fill("2");
  await panel.getByTestId("excel-ai-scenario-days").fill("5");
  await panel.getByRole("group", { name: /On these lines/ }).getByLabel("Line A").check();
  await panel.getByTestId("excel-ai-scenario-run").click();
  const result = panel.getByTestId("excel-ai-scenario-result");
  await expect(result).toContainText("Unallocated pieces: 680 before, 0 with the scenario.");
  await expect(result).toContainText("nothing was saved");
  await expect(result.getByTestId("excel-ai-scenario-table").locator("tbody tr").first()).toContainText("Line A");
  // A scenario that changes nothing is refused with a reason.
  await panel.getByTestId("excel-ai-scenario-hours").fill("");
  await panel.getByTestId("excel-ai-scenario-days").fill("");
  await panel.getByRole("group", { name: /On these lines/ }).getByLabel("Line A").uncheck();
  await panel.getByTestId("excel-ai-scenario-run").click();
  await expect(panel.getByTestId("excel-ai-scenario-error")).toContainText("Change at least one thing");
  await page.keyboard.press("Escape");

  // How I got this, and the next questions.
  await answer.getByTestId("excel-ai-how").click();
  await expect(page.getByTestId("excel-ai-trace-steps")).toContainText("Proposing where the pieces can go");
  await page.keyboard.press("Escape");
  await expect(page.getByTestId("excel-ai-suggestions")).toBeVisible();

  // Reopened later from Recent analyses, the stored answer reads the same.
  await page.reload();
  await page.getByTestId("excel-ai-open-session").first().click();
  await expect(page.getByTestId("excel-ai-summary").first()).toContainText("Line A can take 2320 more pieces");
  await expect(page.getByTestId("excel-ai-actions").first()).toBeVisible();
});

test("a supervisor asking about a line outside their scope is told so, and the trace shows the refusal", async ({ page }) => {
  await setModel(true);
  await login(page, "supervisor", "/app/excel-ai");
  const answer = await ask(page, "E2E-LINE3: what is the capacity of Line 3 this week?");
  await expect(answer.getByTestId("excel-ai-summary")).toContainText("not in your scope");
  await answer.getByTestId("excel-ai-how").click();
  await expect(page.getByTestId("excel-ai-trace-steps")).toContainText("Not allowed");
});

test("a question in Bangla is answered in Bangla, rendered as Bangla text", async ({ page }) => {
  await setModel(true);
  await login(page, "manager", "/app/excel-ai");
  const question = "লাইন দুই-এর আজকের উৎপাদন কেমন চলছে?";
  const answer = await ask(page, question);
  await expect(page.getByTestId("excel-ai-question").last()).toHaveText(question);
  await expect(answer).toHaveAttribute("lang", "bn");
  await expect(answer.getByTestId("excel-ai-summary")).toContainText("আপনার প্রশ্নটি দেখা হয়েছে");
});

test("the Management Viewer works read-only: no upload, and nothing can be applied", async ({ page }) => {
  await setModel(true);
  await login(page, "mviewer", "/app/excel-ai");
  await expect(page.getByTestId("excel-ai-readonly")).toBeVisible();
  await expect(page.getByTestId("excel-ai-attach")).toBeDisabled();
  await expect(page.getByTestId("excel-ai-attach")).toHaveAttribute("title", /read-only/);
  const answer = await ask(page, "E2E-ALLOC: where would 3000 pieces go?");
  const apply = answer.getByTestId("excel-ai-action-apply_draft");
  await expect(apply).toBeDisabled();
  await expect(apply).toHaveAttribute("title", /Management Viewer works read-only/);
  await expect(answer.getByTestId("excel-ai-action-simulate")).toBeEnabled();
});

test("going offline shows a clear offline state and stops sending", async ({ page, context }) => {
  await setModel(true);
  await login(page, "manager", "/app/excel-ai");
  await expect(page.getByTestId("excel-ai-health")).toContainText("Online");
  await context.setOffline(true);
  await expect(page.getByTestId("excel-ai-offline")).toBeVisible();
  await expect(page.getByTestId("excel-ai-health")).toContainText("Offline");
  await page.getByTestId("excel-ai-input").fill("Anything");
  await expect(page.getByTestId("excel-ai-send")).toBeDisabled();
  await context.setOffline(false);
  await expect(page.getByTestId("excel-ai-offline")).toHaveCount(0);
});

test("on a narrow screen the context panel opens as a drawer", async ({ page }) => {
  await setModel(true);
  await login(page, "manager", "/app/excel-ai");
  await page.setViewportSize({ width: 820, height: 1000 });
  await page.getByTestId("excel-ai-context-drawer").click();
  await expect(page.getByRole("dialog").getByTestId("excel-ai-internal")).toBeVisible();
});

// ── Phase E7: actions ───────────────────────────────────────────────────────

type Seeded = { factoryId: string; style: string; lines: [string, string]; lineIds: [string, string]; orderId: string; orderNumber: string };

/** Planning data for the default factory, through the API as the Super Admin: an all-week shift, two lines with capacity settings, a style and an order. */
async function seedPlanning(): Promise<Seeded> {
  const admin = await apiAs("admin");
  const ok = async (res: Awaited<ReturnType<typeof admin.post>>, what: string): Promise<{ id: string }> => {
    expect(res.ok(), `${what}: ${res.status()} ${await res.text()}`).toBeTruthy();
    return (await res.json()) as { id: string };
  };
  const factories = (await (await admin.get("/api/factories")).json()) as { id: string; code: string }[];
  const factoryId = factories.find((f) => f.code === "MAIN")!.id;
  const tag = Math.random().toString(36).slice(2, 7).toUpperCase();
  const day = (k: number) => new Date(Date.now() + 6 * 3600e3 + k * 864e5).toISOString().slice(0, 10);
  await ok(await admin.post("/api/shifts", { data: { factoryId, code: `E7${tag}`, name: `E7 day ${tag}`, startLocal: "08:00", endLocal: "16:00", workingDays: ["Sat", "Sun", "Mon", "Tue", "Wed", "Thu", "Fri"] } }), "shift");
  const lineIds: [string, string] = [`e7-${tag.toLowerCase()}-1`, `e7-${tag.toLowerCase()}-2`];
  const lines: [string, string] = [`E7 Line 1 ${tag}`, `E7 Line 2 ${tag}`];
  for (let i = 0; i < 2; i++) {
    await ok(await admin.post("/api/production/lines", { data: { id: lineIds[i], name: lines[i], workstations: 40, factoryId } }), "line");
    await ok(await admin.put(`/api/planning/lines/${lineIds[i]}/capacity-settings`, { data: { efficiencyPct: 60, plannedOperators: 40 } }), "capacity");
  }
  const style = `E7-${tag}`;
  const st = await ok(await admin.post("/api/production/styles", { data: { code: style, name: "E2E polo", approvedSmv: 12, factoryId } }), "style");
  const orderNumber = `E7PO-${tag}`;
  const order = await ok(await admin.post("/api/production/orders", {
    data: { orderNumber, styleId: st.id, buyer: "E2E buyer", quantity: 3000, dueDate: day(20), factoryId, productCategory: "Knit tops", startDate: day(0), plannedCompletionDate: day(19) },
  }), "order");
  await admin.dispose();
  return { factoryId, style, lines, lineIds, orderId: order.id, orderNumber };
}

test("a manager exports a proposal, sends it for approval, cannot approve it, and another manager approves it in Approvals", async ({ page, browser }) => {
  await setModel(true);
  const s = await seedPlanning();
  await login(page, "manager", "/app/excel-ai");
  const answer = await ask(page, `E2E-PLAN style=${s.style} lines=${s.lines[0]}|${s.lines[1]}: where do 3000 polos go this week?`);
  await expect(answer.getByTestId("excel-ai-table").locator("tbody tr")).toHaveCount(2);
  const actions = answer.getByTestId("excel-ai-actions");

  // Export: a workbook named after the analysis, the factory and the day.
  const [download] = await Promise.all([page.waitForEvent("download"), actions.getByTestId("excel-ai-action-export").click()]);
  expect(download.suggestedFilename()).toMatch(/_MAIN_\d{4}-\d{2}-\d{2}\.xlsx$/);

  // Apply: preview for the seeded order, then confirm; nothing changes until someone else approves.
  await actions.getByTestId("excel-ai-action-apply_draft").click();
  const dialog = page.getByTestId("excel-ai-apply");
  const value = await dialog.locator("[data-testid=excel-ai-apply-order] option", { hasText: s.orderNumber }).getAttribute("value");
  await dialog.getByTestId("excel-ai-apply-order").selectOption(value!);
  await dialog.getByTestId("excel-ai-apply-preview").click();
  await expect(dialog.getByTestId("excel-ai-apply-items")).toContainText(s.lines[0]);
  await expect(dialog.getByTestId("excel-ai-apply-result")).toContainText("nothing has been sent or changed");
  await dialog.getByTestId("excel-ai-apply-send").click();
  await page.getByRole("dialog", { name: "Send this proposal for approval?" }).getByRole("button", { name: "Send for approval" }).click();
  await expect(dialog.getByTestId("excel-ai-apply-sent")).toContainText(s.orderNumber);
  await dialog.getByRole("button", { name: "Close" }).first().click();

  // The proposer sees it in Approvals but can't approve it.
  await page.goto("/app/approvals");
  const mine = page.locator("[data-approval-card]").filter({ hasText: s.orderNumber });
  await expect(mine.getByTestId("approval-blocked")).toContainText("You proposed this");
  await expect(mine.getByTestId("approval-approve")).toBeDisabled();

  // Another manager opens it (what it creates, from which question) and approves it.
  const other = await browser.newContext();
  const page2 = await other.newPage();
  await prepare(page2);
  await login(page2, "operator", "/app/approvals");
  const card = page2.locator("[data-approval-card]").filter({ hasText: s.orderNumber });
  await card.getByRole("button", { name: /^Details for / }).click();
  const proposal = page2.getByTestId("approval-detail").getByTestId("excel-ai-proposal");
  await expect(proposal).toContainText(s.orderNumber);
  await expect(proposal).toContainText("where do 3000 polos go this week?");
  await page2.keyboard.press("Escape");
  await card.getByTestId("approval-approve").click();
  await expect(card).toHaveCount(0);

  // The allocation now exists in Planning, created as the approver.
  const api = await apiAs("admin");
  const allocations = await (await api.get(`/api/planning/orders/${s.orderId}/allocations`)).json();
  expect(allocations.allocations.map((a: { lineId: string }) => a.lineId)).toContain(s.lineIds[0]);
  expect(allocations.allocations[0].createdByEmail).toBe(creds("operator").email);
  await api.dispose();
  await other.close();
});

test("a saved template runs again on today's data without the AI model", async ({ page }) => {
  await setModel(true);
  const s = await seedPlanning();
  await login(page, "planner", "/app/excel-ai");
  const answer = await ask(page, `E2E-PLAN style=${s.style} lines=${s.lines[0]}|${s.lines[1]}: weekly capacity check`);
  await answer.getByTestId("excel-ai-save-template").click();
  await page.getByTestId("excel-ai-template-name").fill("E2E weekly capacity");
  await page.getByTestId("excel-ai-save-template-confirm").click();
  await expect(page.getByText("Saved “E2E weekly capacity”.")).toBeVisible();

  const before = (await fakeLlmStats()).excelAi ?? 0;
  await page.getByTestId("excel-ai-open-templates").click();
  const templates = page.getByTestId("excel-ai-templates");
  await templates.getByTestId("excel-ai-template-list").locator("li").filter({ hasText: "E2E weekly capacity" }).getByTestId("excel-ai-template-run").click();
  const ran = page.getByTestId("excel-ai-answer").last();
  await expect(ran.getByTestId("excel-ai-no-model")).toBeVisible();
  await expect(ran.getByTestId("excel-ai-summary")).toContainText("without the AI model");
  await expect(ran.getByTestId("excel-ai-table")).toBeVisible();
  expect((await fakeLlmStats()).excelAi ?? 0).toBe(before);
});

test("an administrator proposes new analysis rules, cannot approve them alone, and can withdraw them", async ({ page }) => {
  await setModel(true);
  await login(page, "admin", "/app/excel-ai");
  const picker = page.getByTestId("excel-ai-factory");
  if (await picker.isVisible()) {
    const admin = await apiAs("admin");
    const factories = (await (await admin.get("/api/factories")).json()) as { id: string; code: string }[];
    await picker.selectOption(factories.find((f) => f.code === "MAIN")!.id);
    await admin.dispose();
  }
  await page.getByTestId("excel-ai-open-rulesets").click();
  const rules = page.getByTestId("excel-ai-rulesets");
  await rules.getByTestId("excel-ai-rule-maxUtilizationPct").fill("85");
  await rules.getByTestId("excel-ai-rule-note").fill("E2E: lines run hot");
  await rules.getByTestId("excel-ai-rulesets-propose").click();
  const pending = rules.getByTestId("excel-ai-rulesets-pending");
  await expect(pending).toContainText("waits for approval");
  await expect(pending.getByTestId("excel-ai-rulesets-approve")).toBeDisabled();
  await expect(pending).toContainText("another administrator must approve it");
  await pending.getByRole("textbox").fill("E2E clean-up");
  await pending.getByRole("button", { name: "Withdraw" }).click();
  await expect(rules.getByTestId("excel-ai-rulesets-pending")).toHaveCount(0);
  await expect(rules.getByTestId("excel-ai-rulesets-versions")).toContainText("Rejected");
  await expect(rules.getByTestId("excel-ai-rulesets-active")).toContainText("default rules");
});
