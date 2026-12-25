import { existsSync } from "node:fs";
import path from "node:path";
import { expect, test, type Page } from "@playwright/test";

// Excel AI's sample workbooks: a visitor without a file of their own gets one
// attached, ready to ask about, with one click. The API's answers are played by
// the test, so nothing is stored.

const FACTORY = { id: "11111111-1111-4111-8111-111111111111", code: "E2E", name: "E2E Test Factory" };
const USER = {
  id: "22222222-2222-4222-8222-222222222222", email: "p@example.test", fullName: "Test Planner", role: "PlanningOfficer", roles: ["PlanningOfficer"],
  permissions: ["excel_ai.view", "excel_ai.upload_external", "excel_ai.run_analysis", "self.view"], scope: "Factory", factories: [FACTORY], lineIds: [], mustChangePassword: false,
};
const SESSION = {
  id: "33333333-3333-4333-8333-333333333333", factoryId: FACTORY.id, title: "New analysis", status: "ACTIVE", createdAt: "2026-12-25T20:00:00Z",
  lastActiveAt: "2026-12-25T20:00:00Z", ownerEmail: USER.email, isMine: true, messageCount: 0,
};
const status = (upload: boolean) => ({
  factoryId: FACTORY.id, factoryName: FACTORY.name, health: "online", provider: "openai", model: "test-model", promptVersion: "excel-ai-system.v1",
  capabilities: {
    view: true, queryInternal: true, uploadExternal: upload, runAnalysis: true, simulate: true, export: true, applyDraft: true,
    scheduleReport: true, viewAllSessions: false, manageSettings: false, readOnly: false,
  },
  limits: {
    maxFileMb: 10, supervisorMaxFileMb: 5, maxSheets: 20, maxRows: 200000, maxColumns: 200, maxFilesPerSession: 5,
    dailyUploadsPerUser: 50, retentionDays: 30, maxSteps: 12, maxToolCalls: 25, dailyTokenBudget: 2000000,
  },
  ruleset: { label: "default rules", maxUtilizationPct: 90, changeoverLossPct: 0, minBatch: 0, atRiskMarginPct: 10, dhuThresholdPct: 5, reconcileTolerancePct: 0.5 },
  checkedAt: "2026-12-25T20:00:00Z",
});

type Mapping = { sheet: string; columns: Record<string, string>; expectedVersion: number };

/** Opens the page on a played API and returns what the page sent to it. */
async function open(page: Page, opts: { upload?: boolean; refuse?: boolean } = {}) {
  const sent = { sessions: 0, files: [] as string[], mappings: [] as Mapping[] };
  const datasets: { id: string; fileName: string; status: string; version: number; [k: string]: unknown }[] = [];
  const detail = (d: (typeof datasets)[number]) => ({
    dataset: d,
    sheets: [{ name: "Data", hidden: false, parsed: true, headerRow: 1, headerRows: 1, rows: 2, columns: 2 }],
    profile: {
      kind: "xlsx", fileHash: "00", scan: "not_configured",
      sheets: [{
        sheet: "Data", headerRow: 1, headerRows: 1, rows: 2,
        columns: ["PO No", "Order Qty"].map((name, i) => ({
          name, letter: "AB"[i], type: i ? "number" : "string", filled: 2, empty: 0, emptyRate: 0, distinct: 2, distinctCapped: false, samples: ["1", "2"], issues: [],
        })),
        proposed: [{ column: "PO No", concept: "po_number", confidence: "high", matchedName: "po no" }, { column: "Order Qty", concept: "quantity", confidence: "high", matchedName: "order qty" }],
        totalsRowsExcluded: [], repeatedHeadersSkipped: 0, notes: [],
      }],
      notes: [], profiledAt: SESSION.createdAt,
    },
    mapping: { sheets: [] }, concepts: [{ id: "po_number", type: "string" }, { id: "quantity", type: "number" }],
  });

  await page.addInitScript(() => {
    for (const k of ["onboardingComplete", "tourCompleted", "tourDismissed"]) window.localStorage.setItem(`bunonbrain:${k}`, "true");
    window.localStorage.setItem("bunonbrain:locale", '"en"');
  });
  await page.route((u) => u.pathname.startsWith("/api/") || u.pathname.startsWith("/hubs/"), async (route) => {
    const req = route.request();
    const url = new URL(req.url());
    const at = `${req.method()} ${url.pathname}`;
    const json = (body: unknown, code = 200) => route.fulfill({ status: code, contentType: "application/json", body: JSON.stringify(body) });
    const id = url.pathname.split("/")[4];
    const found = datasets.find((d) => d.id === id);

    if (at === "POST /api/auth/refresh") return json({ accessToken: "test", expiresIn: 900, user: USER });
    if (at === "GET /api/excel-ai/status") return json(status(opts.upload ?? true));
    if (at === "GET /api/excel-ai/sessions") return json({ items: [], page: 1, pageSize: 50, total: 0 });
    if (at === "POST /api/excel-ai/sessions") { sent.sessions++; return json({ session: SESSION, messages: [] }); }
    if (at === `GET /api/excel-ai/sessions/${SESSION.id}`) return json({ session: SESSION, messages: [] });
    if (at === "GET /api/excel-ai/datasets") return json(datasets);
    if (at === "POST /api/excel-ai/uploads/init") {
      if (opts.refuse) return json({ title: "Service unavailable", status: 503 }, 503);
      const { fileName, sizeBytes } = req.postDataJSON() as { fileName: string; sizeBytes: number };
      const d = {
        id: `44444444-4444-4444-8444-44444444444${datasets.length}`, sessionId: SESSION.id, factoryId: FACTORY.id, origin: "EXTERNAL", fileName, sizeBytes,
        status: "AWAITING_UPLOAD", createdAt: SESSION.createdAt, expiresAt: "2027-01-24T20:00:00Z", isOwner: true, version: 1,
      };
      datasets.push(d);
      sent.files.push(`${fileName}:${sizeBytes > 1000 ? "has content" : "empty"}`);
      return json({ dataset: d, upload: { mode: "direct", url: `${url.origin}/api/test-storage/${d.id}`, method: "PUT", headers: {}, expiresAt: d.expiresAt, maxBytes: 10485760 } });
    }
    if (at.startsWith("PUT /api/test-storage/")) return route.fulfill({ status: 200, body: "" });
    if (found && at.endsWith("/complete")) { Object.assign(found, { status: "MAPPING_NEEDED", version: 2 }); return json(detail(found)); }
    if (found && at.endsWith("/mapping")) {
      sent.mappings.push(req.postDataJSON() as Mapping);
      Object.assign(found, { status: "READY", version: 3 });
      return json(detail(found));
    }
    if (found) return json(detail(found));
    return json({ title: "Service unavailable", status: 503 }, 503);
  });
  await page.goto("/app/excel-ai");
  await expect(page.getByTestId("excel-ai-input")).toBeVisible();
  return sent;
}

const CASES = [
  { id: "orders", files: ["sample-order-book.xlsx"], question: /total order quantity for each buyer/ },
  { id: "output", files: ["sample-line-output.xlsx"], question: /target and output for each line/ },
  { id: "supplier", files: ["sample-supplier-delivery.xlsx", "sample-goods-received.xlsx"], question: /by PO number/ },
];

for (const c of CASES)
  test(`the ${c.id} sample is attached, its columns confirmed and its question written`, async ({ page }) => {
    const sent = await open(page);
    await page.getByTestId(`excel-ai-sample-${c.id}`).click();
    await expect(page.getByTestId("excel-ai-input")).toHaveValue(c.question);
    for (const f of c.files) await expect(page.getByTestId("excel-ai-attached")).toContainText(f);
    await expect(page.getByTestId("excel-ai-send")).toBeEnabled();
    await expect(page.getByRole("dialog")).toHaveCount(0);
    expect(sent.sessions).toBe(1);
    expect(sent.files).toEqual(c.files.map((f) => `${f}:has content`));
    expect(sent.mappings).toEqual(c.files.map(() => ({ sheet: "Data", columns: { "PO No": "po_number", "Order Qty": "quantity" }, expectedVersion: 2 })));
  });

test("every sample can be downloaded, and the page says the figures are invented", async ({ page }) => {
  await open(page);
  const samples = page.getByTestId("excel-ai-samples");
  await expect(samples).toContainText("The figures are invented.");
  const links = await samples.getByRole("link").evaluateAll((els) => els.map((e) => e.getAttribute("href") ?? ""));
  expect(links).toHaveLength(4);
  for (const href of links) expect(existsSync(path.join(__dirname, "../../public", href)), href).toBe(true);
});

test("a sample that can't be attached says so and leaves the question empty", async ({ page }) => {
  await open(page, { refuse: true });
  await page.getByTestId("excel-ai-sample-orders").click();
  await expect(page.getByText("sample-order-book.xlsx").first()).toBeVisible();
  await expect(page.getByTestId("excel-ai-input")).toHaveValue("");
  await expect(page.getByTestId("excel-ai-sample-orders")).toBeEnabled();
});

test("someone who may not upload is not offered the samples", async ({ page }) => {
  await open(page, { upload: false });
  await expect(page.getByTestId("excel-ai-samples")).toHaveCount(0);
});
