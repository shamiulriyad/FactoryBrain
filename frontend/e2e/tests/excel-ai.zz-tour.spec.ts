import { expect, test, type Page } from "@playwright/test";
import { apiAs, login, prepare } from "./helpers";

/**
 * Excel AI: a screenshot tour of the main screens (synthetic data, scripted model). Pictures go to
 * e2e/.artifacts/screenshots/excel-ai/. Run alone with `E2E_ONLY=excel-ai.zz-tour npm run e2e`.
 */

test.describe.configure({ mode: "serial" });
test.use({ viewport: { width: 1440, height: 900 } });

const dir = "e2e/.artifacts/screenshots/excel-ai";
const tag = Math.random().toString(36).slice(2, 6).toUpperCase();
const day = (k: number) => new Date(Date.now() + 6 * 3600e3 + k * 864e5).toISOString().slice(0, 10);
const s = { factoryId: "", style: `POLO-${tag}`, lines: [`Line 1`, `Line 2`].map((l) => `${l} (${tag})`), orderNumber: `PO-24${tag}` };

/** A screenshot without the toasts that pile up in the corner. */
async function shot(page: Page, name: string) {
  await page.addStyleTag({ content: '[data-testid="toast"]{display:none !important}' });
  await page.screenshot({ path: `${dir}/${name}.png` });
}

async function ask(page: Page, text: string) {
  const answers = page.getByTestId("excel-ai-answer");
  const before = await answers.count();
  await page.getByTestId("excel-ai-input").fill(text);
  await page.getByTestId("excel-ai-input").press("Enter");
  await expect(answers).toHaveCount(before + 1, { timeout: 30_000 });
  return answers.last();
}

test.beforeEach(async ({ page }) => { await prepare(page); });

/** Whether a model was switched on before this file switched one on (the other specs expect it off). */
let modelWasLive = false;

test.beforeAll(async () => {
  const admin = await apiAs("admin");
  const ok = async (r: Awaited<ReturnType<typeof admin.post>>) => { expect(r.ok(), await r.text()).toBeTruthy(); return (await r.json()) as { id: string }; };
  const llm = await admin.get("/api/settings/llm");
  expect(llm.ok(), await llm.text()).toBeTruthy();
  modelWasLive = ((await llm.json()) as { mode?: string }).mode === "live";
  await ok(await admin.post("/api/settings/llm", { data: { provider: "openai", apiKey: "e2e-fake-key-not-a-real-key", model: "e2e-chat-model" } }));
  const factories = (await (await admin.get("/api/factories")).json()) as { id: string; code: string }[];
  s.factoryId = factories.find((f) => f.code === "MAIN")!.id;
  await ok(await admin.post("/api/shifts", { data: { factoryId: s.factoryId, code: `T${tag}`, name: "Day shift", startLocal: "08:00", endLocal: "16:00", workingDays: ["Sat", "Sun", "Mon", "Tue", "Wed", "Thu", "Fri"] } }));
  const ops = [40, 36];
  const eff = [60, 55];
  for (let i = 0; i < 2; i++) {
    const id = `t-${tag.toLowerCase()}-${i + 1}`;
    await ok(await admin.post("/api/production/lines", { data: { id, name: s.lines[i], workstations: 40, factoryId: s.factoryId } }));
    await ok(await admin.put(`/api/planning/lines/${id}/capacity-settings`, { data: { efficiencyPct: eff[i], plannedOperators: ops[i] } }));
  }
  const style = await ok(await admin.post("/api/production/styles", { data: { code: s.style, name: "Men's polo", approvedSmv: 12, factoryId: s.factoryId } }));
  await ok(await admin.post("/api/production/orders", {
    data: { orderNumber: s.orderNumber, styleId: style.id, buyer: "Nordic Wear", quantity: 3000, dueDate: day(20), factoryId: s.factoryId, productCategory: "Knit tops", startDate: day(0), plannedCompletionDate: day(19) },
  }));
  await admin.dispose();
});


// Put the model back as it was, so files that run later (settings.spec) start from the same state.
test.afterAll(async () => {
  if (modelWasLive) return; // it was on before: leave it on (the key can't be read back to restore it exactly)
  const admin = await apiAs("admin");
  const res = await admin.post("/api/settings/llm", { data: { clearAll: true } });
  expect(res.ok(), await res.text()).toBeTruthy();
  expect(((await res.json()) as { mode?: string }).mode).toBe("demo");
  await admin.dispose();
});

test("planner: page, file, answer, trace, scenario, apply, Bangla, template", async ({ page }) => {
  await login(page, "planner", "/app/excel-ai");
  await expect(page.getByTestId("excel-ai-internal-sources")).toBeVisible();
  await shot(page, "01-page");

  await page.getByTestId("excel-ai-file").setInputFiles({
    name: "buyer-allocation.csv", mimeType: "text/csv",
    buffer: Buffer.from(`PO No,Line,Style,Colour,Order Qty,Delivery Date\n${s.orderNumber},Line 1,${s.style},Navy,1500,20/01/2027\n${s.orderNumber},Line 2,${s.style},White,1500,20/01/2027\nPO-24877,Line 1,${s.style},Black,800,25/01/2027\n`),
  });
  const dataset = page.getByTestId("excel-ai-dataset-dialog");
  await expect(dataset.getByTestId("excel-ai-columns")).toBeVisible();
  await shot(page, "02-file-mapping");
  await dataset.getByTestId("excel-ai-confirm-mapping").click();
  await expect(dataset.getByTestId("excel-ai-mapping-confirmed")).toBeVisible();
  await page.keyboard.press("Escape");

  const answer = await ask(page, `E2E-PLAN style=${s.style} lines=${s.lines[0]}|${s.lines[1]}: can Lines 1 and 2 take 3000 more pieces this week?`);
  await answer.getByTestId("excel-ai-feedback-up").click();
  await answer.getByTestId("excel-ai-summary").scrollIntoViewIfNeeded();
  await page.mouse.wheel(0, -120);
  await shot(page, "03-answer-table");
  const chart = answer.getByTestId("excel-ai-chart");
  await expect(chart.locator(".recharts-bar-rectangle").first()).toBeVisible();
  await answer.getByTestId("excel-ai-answer-footer").scrollIntoViewIfNeeded();
  await shot(page, "03b-answer-chart-actions");
  await answer.getByTestId("excel-ai-action-chart").click();
  await expect(page.getByTestId("excel-ai-chart-dialog").locator(".recharts-bar-rectangle").first()).toBeVisible();
  await shot(page, "03c-full-size-chart");
  await page.keyboard.press("Escape");

  await answer.getByTestId("excel-ai-how").click();
  await expect(page.getByTestId("excel-ai-trace-steps")).toBeVisible();
  await shot(page, "04-how-i-got-this");
  await page.keyboard.press("Escape");

  await answer.getByTestId("excel-ai-action-simulate").click();
  const panel = page.getByTestId("excel-ai-scenario");
  await panel.getByTestId("excel-ai-scenario-hours").fill("2");
  await panel.getByTestId("excel-ai-scenario-days").fill("5");
  await panel.getByRole("group", { name: /On these lines/ }).getByLabel(s.lines[0]).check();
  await panel.getByTestId("excel-ai-scenario-run").click();
  await expect(panel.getByTestId("excel-ai-scenario-result")).toBeVisible();
  await panel.getByTestId("excel-ai-scenario-result").scrollIntoViewIfNeeded();
  await shot(page, "05-scenario");
  await page.keyboard.press("Escape");

  await answer.getByTestId("excel-ai-action-apply_draft").click();
  const dialog = page.getByTestId("excel-ai-apply");
  const value = await dialog.locator("[data-testid=excel-ai-apply-order] option", { hasText: s.orderNumber }).getAttribute("value");
  await dialog.getByTestId("excel-ai-apply-order").selectOption(value!);
  await dialog.getByTestId("excel-ai-apply-preview").click();
  await expect(dialog.getByTestId("excel-ai-apply-items")).toBeVisible();
  await shot(page, "06-apply-preview");
  await dialog.getByTestId("excel-ai-apply-send").click();
  await page.getByRole("dialog", { name: "Send this proposal for approval?" }).getByRole("button", { name: "Send for approval" }).click();
  await expect(dialog.getByTestId("excel-ai-apply-sent")).toBeVisible();
  await shot(page, "07-apply-sent");
  await dialog.getByRole("button", { name: "Close" }).first().click();

  await answer.getByTestId("excel-ai-save-template").click();
  await page.getByTestId("excel-ai-template-name").fill("Weekly polo capacity check");
  await page.getByTestId("excel-ai-save-template-confirm").click();
  await page.getByTestId("excel-ai-open-templates").click();
  await expect(page.getByTestId("excel-ai-template-list")).toBeVisible();
  await shot(page, "08-templates");
  await page.keyboard.press("Escape");

  const bn = await ask(page, "লাইন দুই-এর এই সপ্তাহের অবস্থা কেমন?");
  await bn.scrollIntoViewIfNeeded();
  await shot(page, "09-bangla");
});

test("manager: the proposal in Approvals", async ({ page }) => {
  await login(page, "manager", "/app/approvals");
  const card = page.locator("[data-approval-card]").filter({ hasText: s.orderNumber });
  await expect(card).toBeVisible();
  await shot(page, "10-approvals-queue");
  await card.getByRole("button", { name: /^Details for / }).click();
  const proposal = page.getByTestId("approval-detail").getByTestId("excel-ai-proposal");
  await proposal.scrollIntoViewIfNeeded();
  await shot(page, "11-approval-detail");
});

test("management viewer: read-only", async ({ page }) => {
  await login(page, "mviewer", "/app/excel-ai");
  await expect(page.getByTestId("excel-ai-readonly")).toBeVisible();
  await shot(page, "12-viewer-read-only");
});

test("administrator: rules and usage", async ({ page }) => {
  await login(page, "admin", "/app/excel-ai");
  const picker = page.getByTestId("excel-ai-factory");
  if (await picker.isVisible()) await picker.selectOption(s.factoryId);
  await page.getByTestId("excel-ai-open-rulesets").click();
  await expect(page.getByTestId("excel-ai-rulesets-active")).toBeVisible();
  await shot(page, "13-analysis-rules");
  await page.keyboard.press("Escape");
  await page.getByTestId("excel-ai-open-metrics").click();
  await expect(page.getByTestId("excel-ai-metrics-runs")).toBeVisible();
  await shot(page, "14-usage-and-quality");
});
