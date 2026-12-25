import { expect, test, type Page, type Route } from "@playwright/test";

// One screen from the sensor to the maintenance record, and the button that opens
// it from the judge demo. The API's answers are played by the test.

const FACTORY = { id: "11111111-1111-4111-8111-111111111111", code: "E2E", name: "E2E Test Factory" };
const M = "33333333-3333-4333-8333-333333333333";
const SIM = "44444444-4444-4444-8444-444444444444";
const EVENT = "55555555-5555-4555-8555-555555555555";
const USER = {
  id: "22222222-2222-4222-8222-222222222222", email: "m@example.test", fullName: "Test Manager", role: "FactoryManager", roles: ["FactoryManager"],
  permissions: ["monitoring.view", "approvals.view", "approvals.decide", "documents.view", "self.view"],
  scope: "Factory", factories: [FACTORY], lineIds: [], mustChangePassword: false, judgeDemo: true, judgeDemoExpiresAt: new Date(Date.now() + 36e5).toISOString(),
};
const session = { accessToken: "test", expiresIn: 900, user: USER };
const JUDGE = {
  enabled: true, factoryName: FACTORY.name, factoryCode: FACTORY.code, sessionHours: 12,
  roles: [{ roleId: "FactoryManager", name: "Factory Manager", description: "Runs the floor.", scope: "Factory", identityName: "Test Manager", identityEmail: "m@example.test", current: false }],
};

const iso = (secondsAgo: number) => new Date(Date.now() - secondsAgo * 1000).toISOString();
const machine = (id: string, code: string, simulated: boolean, vibrationMmS: number | null) => ({
  id, code, machineKind: "SEWING", factoryId: FACTORY.id, factoryCode: "E2E", line: { id: "l1", name: "Line 1" }, isActive: true, monitored: true, state: "UNKNOWN",
  sourceType: simulated ? "SIMULATED" : "REAL", isSimulated: simulated, vibrationMmS, lastTelemetryAt: iso(5), inMaintenance: false, activeConditions: [], devices: [],
});

type State = { reading: number; readingAge: number; alertAge: number | null; answerAge: number | null; status: string; approved: number; mayDecide: boolean; failAlerts: boolean };

async function play(page: Page, over: Partial<State> = {}) {
  const s: State = { reading: 1.2, readingAge: 3, alertAge: null, answerAge: null, status: "pending_approval", approved: 0, mayDecide: true, failAlerts: false, ...over };
  const json = (route: Route, body: unknown, status = 200) => route.fulfill({ status, contentType: "application/json", body: JSON.stringify(body) });
  await page.addInitScript(() => {
    for (const k of ["onboardingComplete", "tourCompleted", "tourDismissed"]) window.localStorage.setItem(`bunonbrain:${k}`, "true");
    window.localStorage.setItem("bunonbrain:locale", '"en"');
  });
  const user = () => ({ ...USER, permissions: USER.permissions.filter((p) => s.mayDecide || p !== "approvals.decide") });
  await page.route((u) => u.pathname.startsWith("/api/") || u.pathname.startsWith("/hubs/"), (route) => {
    const path = new URL(route.request().url()).pathname;
    const post = route.request().method() === "POST";
    if (path === "/api/auth/judge") return json(route, post ? { ...session, user: user() } : JUDGE);
    if (path === "/api/auth/refresh") return json(route, { ...session, user: user() });
    if (path === "/api/iot/machines") return json(route, { items: [machine(SIM, "MC-SIM", true, 5), machine("66666666-6666-4666-8666-666666666666", "MC-NONE", false, null), machine(M, "MC-REAL", false, s.reading)] });
    if (path === `/api/iot/machines/${M}` || path === `/api/iot/machines/${SIM}`) return json(route, { machine: machine(M, "MC-REAL", false, s.reading), profile: { maxVibrationMmS: 12 }, alerts: [] });
    if (path.endsWith("/telemetry")) {
      const sourceType = path.includes(SIM) ? "SIMULATED" : "REAL";
      return json(route, { items: [{ id: 2, vibrationMmS: s.reading, occurredAt: iso(s.readingAge), sourceType }, { id: 1, vibrationMmS: 2, occurredAt: iso(s.readingAge + 10), sourceType }] });
    }
    if (path === "/api/monitoring/alerts") {
      if (s.failAlerts) return json(route, { title: "Service unavailable", detail: "Test failure", status: 503 }, 503);
      return json(route, { items: s.alertAge === null ? [] : [{
        id: "a1", code: "ALT-1", alertType: "MACHINE_HIGH_VIBRATION", machine: { id: M, code: "MC-REAL" }, eventId: EVENT, sourceType: "REAL",
        description: "Vibration 97.8 mm/s above the limit 12.0 mm/s. Machine data only.", firstOccurredAt: iso(s.alertAge), lastOccurredAt: iso(s.alertAge) }] });
    }
    if (path === "/api/approvals/apr-1/approve" && post) { s.approved++; s.status = "approved"; return json(route, { id: "apr-1" }); }
    if (path === "/api/approvals") {
      const id = `ins-mc-${M.replace(/-/g, "")}-${EVENT.replace(/-/g, "")}`;
      return json(route, { pendingCount: 1, total: 1, items: s.answerAge === null ? [] : [{
        id: "apr-1", insightId: id, title: "MC-REAL: high vibration", riskTier: "medium", status: s.status, createdAt: iso(s.answerAge), decidedAt: s.status === "approved" ? iso(0) : null,
        workOrder: s.status === "approved" ? { documentId: "d1", reference: "DOC-MNT-1" } : null,
        insight: { id, finding: "1. **Inspect the driving ring.**\n2. Clean the handwheel.", evidence: [{ domain: "manuals", count: 1, previewIds: ["C102.pdf p.5"] }], recommendation: { action: "Send a technician to inspect MC-REAL." }, factors: [] } }] });
    }
    return json(route, { title: "Service unavailable", detail: "Test failure", status: 503 }, 503);
  });
  return s;
}

const step = (page: Page, id: string) => page.getByTestId(`fault-step-${id}`);

test("the judge demo opens the live screen with one click, on the real sensor's machine", async ({ page }) => {
  await play(page);
  await page.goto("/explore-demo");
  await page.getByTestId("demo-live-open").click();
  await expect(page).toHaveURL(/\/app\/fault-to-repair$/);
  await expect(page.getByTestId("fault-to-repair")).toContainText("MC-REAL");
  await expect(page.getByTestId("fault-value")).toHaveText("1.2");
  await expect(page.getByTestId("fault-reading").getByTestId("source-real")).toBeVisible();
  await expect(page.getByTestId("fault-when")).toHaveText("No fault recorded on this machine");
  // A machine without a vibration sensor isn't offered; a simulated one says so.
  await expect(page.getByTestId("fault-machine").locator("option")).toHaveText(["MC-REAL · real sensor", "MC-SIM · simulated"]);
});

test("a fault runs through alert, finding, approval and record without a reload", async ({ page }) => {
  const s = await play(page);
  await page.goto("/app/fault-to-repair");
  await expect(step(page, "alert")).toHaveAttribute("data-state", "todo");

  s.reading = 97.8; s.alertAge = 4;
  await expect(page.getByTestId("fault-reading")).toHaveAttribute("data-over", "true", { timeout: 15_000 });
  await expect(step(page, "alert")).toContainText("Vibration 97.8 mm/s above the limit 12.0 mm/s.");
  await expect(step(page, "agent")).toHaveAttribute("data-state", "working");
  await expect(page.getByTestId("fault-approve")).toHaveCount(0);

  s.reading = 1; s.alertAge = 60; s.answerAge = 10;
  await expect(step(page, "agent")).toContainText("Answered in 50 s", { timeout: 20_000 });
  await expect(page.getByTestId("fault-finding")).not.toContainText("**");
  await expect(page.getByTestId("fault-sources")).toContainText("C102.pdf p.5");

  await page.getByTestId("fault-approve").click();
  await expect(page.getByTestId("fault-record")).toHaveAttribute("href", "/app/documents/d1");
  await expect(step(page, "decision")).toContainText("Approved");
  expect(s.approved).toBe(1);
});

test("an old fault is shown as the last one, and a silent sensor is not shown as live", async ({ page }) => {
  await play(page, { reading: 40, readingAge: 7200, alertAge: 7200, answerAge: 7150, mayDecide: false });
  await page.goto("/app/fault-to-repair");
  await expect(page.getByTestId("fault-when")).toContainText("Last fault:");
  await expect(page.getByTestId("fault-reading-note")).toContainText("not sending now");
  await expect(page.getByTestId("fault-reading")).toHaveAttribute("data-over", "false");
  // A role that may not decide sees the finding but no button.
  await expect(page.getByTestId("fault-finding")).toBeVisible();
  await expect(page.getByTestId("fault-approve")).toHaveCount(0);
});

test("a finding from yesterday is not passed off as the answer to a new alert", async ({ page }) => {
  await play(page, { alertAge: 20, answerAge: 50_000 });
  await page.goto("/app/fault-to-repair");
  await expect(step(page, "agent")).toHaveAttribute("data-state", "working");
  await expect(page.getByTestId("fault-finding")).toHaveCount(0);
});

test("a failed request is not shown as no fault; the page fits a phone", async ({ page }) => {
  await page.setViewportSize({ width: 360, height: 780 });
  await play(page, { failAlerts: true });
  await page.goto("/app/fault-to-repair");
  await expect(page.getByText(/Unable to load alerts/)).toBeVisible();
  await expect(page.getByText("No fault recorded on this machine")).toHaveCount(0);
  expect(await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth)).toBeLessThanOrEqual(0);
});
