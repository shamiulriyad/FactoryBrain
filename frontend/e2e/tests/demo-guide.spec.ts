import { expect, test, type Page, type Route } from "@playwright/test";

// The demo guide and the notes that tell "nothing recorded", "zero" and "failed"
// apart. The API's answers are played by the test, because the shared test server
// has no judge demo and an API can't be asked to fail on demand.

const FACTORY = { id: "11111111-1111-4111-8111-111111111111", code: "E2E", name: "E2E Test Factory" };
const JUDGE = {
  enabled: true, factoryName: FACTORY.name, factoryCode: FACTORY.code, sessionHours: 12,
  roles: [{ roleId: "FactoryAdmin", name: "Factory Admin", description: "Runs the factory.", scope: "Factory", identityName: "Test Admin", identityEmail: "a@example.test", current: false }],
};
const USER = {
  id: "22222222-2222-4222-8222-222222222222", email: "a@example.test", fullName: "Test Admin", role: "FactoryAdmin", roles: ["FactoryAdmin"],
  permissions: ["attendance.view", "workers.view", "users.view", "approvals.view", "production.view", "factories.view", "self.view"],
  scope: "Factory", factories: [FACTORY], lineIds: [], mustChangePassword: false, judgeDemo: true, judgeDemoExpiresAt: new Date(Date.now() + 36e5).toISOString(),
};
const today = new Date(Date.now() + 6 * 36e5).toISOString().slice(0, 10);

const json = (route: Route, body: unknown, status = 200) => route.fulfill({ status, contentType: "application/json", body: JSON.stringify(body) });
const fail = (route: Route) => json(route, { title: "Service unavailable", detail: "Test failure", status: 503 }, 503);

/** Every API call fails except the ones a test answers (by path, without the query). */
async function mockApi(page: Page, answers: Record<string, unknown>) {
  await page.addInitScript(() => {
    for (const k of ["onboardingComplete", "tourCompleted", "tourDismissed"]) window.localStorage.setItem(`bunonbrain:${k}`, "true");
    window.localStorage.setItem("bunonbrain:locale", '"en"');
  });
  await page.route((u) => u.pathname.startsWith("/api/") || u.pathname.startsWith("/hubs/"), (route) => {
    const path = new URL(route.request().url()).pathname;
    return path in answers ? json(route, answers[path]) : fail(route);
  });
}

const signedIn = { "/api/auth/judge": JUDGE, "/api/auth/refresh": { accessToken: "test", expiresIn: 900, user: USER } };

const stats = (over: Record<string, unknown> = {}) => ({
  date: today, factoryId: FACTORY.id, scheduledWorkers: 40, present: 0, absent: 40, late: 0, checkedIn: 0, missingPunches: 0, onBreak: 0, overdueBreaks: 0,
  pendingOvertimeApprovals: 0, completedOvertime: 0, pendingCorrections: 0, simulatedEvents: 0, deviceEvents: 0, manualEvents: 0, overdueBreakList: [], onLeave: 0, ...over,
});

const kpi = (metricId: string, value: number | null, unit = "worker-days", availability = value === null ? "NO_DATA" : "OK") =>
  ({ metricId, label: metricId, value, unit, kind: "MEASURED", availability });
const overview = (punches: number) => ({
  scope: { scope: FACTORY.name, from: today, to: today, source: "REAL", filters: [], generatedAt: new Date().toISOString() }, warnings: [],
  groups: [
    { id: "workforce", title: "Workforce", kpis: [kpi("workers.scheduled", 40), kpi("attendance.present", punches), kpi("attendance.late", 0)] },
    { id: "production", title: "Production", kpis: [kpi("production.pieces", null, "pieces")] },
  ],
  coverage: [{ source: "attendance_sessions", label: "Attendance punches", records: punches, availability: punches ? "OK" : "NO_DATA" }],
});

test("the role list leads to the guide, which describes the live company", async ({ page }) => {
  await mockApi(page, { "/api/auth/judge": JUDGE });
  await page.goto("/explore-demo");
  await expect(page.getByTestId("demo-teams")).toBeVisible();
  await page.getByTestId("demo-guide-link").click();
  await expect(page).toHaveURL(/\/explore-demo\/guide$/);
  for (const id of ["demo-data", "history", "analytics", "daily", "environment"]) await expect(page.getByTestId(`guide-${id}`)).toBeVisible();
  await expect(page.getByTestId("guide-env-judge")).toContainText(FACTORY.name);
  await expect(page.getByTestId("guide-env-judge")).toContainText("Data is not restored each day");
  // Not signed in: a page link goes through the role list first.
  await expect(page.getByRole("link", { name: "Open Attendance" })).toHaveAttribute("href", "/explore-demo?next=%2Fapp%2Fattendance");
  await page.getByTestId("guide-back").click();
  await expect(page.getByTestId("demo-teams")).toBeVisible();
});

test("the guide describes the daily-reset demo when that is the one open, and says when it can't tell", async ({ page }) => {
  await mockApi(page, { "/api/auth/judge": { ...JUDGE, enabled: false, roles: [] }, "/api/auth/demo": { enabled: true, ready: true, sessionHours: 4, openAccess: true } });
  await page.goto("/explore-demo/guide");
  await expect(page.getByTestId("guide-env-interactive")).toContainText("Restored every day");

  await page.unrouteAll();
  await mockApi(page, {});
  await page.reload();
  await expect(page.getByTestId("guide-env-error")).toContainText("Unable to load");
  await expect(page.getByTestId("guide-env-judge")).toHaveCount(0);
});

test("the guide fits a phone without sideways scrolling", async ({ page }) => {
  await page.setViewportSize({ width: 360, height: 780 });
  await mockApi(page, { "/api/auth/judge": JUDGE });
  await page.goto("/explore-demo/guide");
  await expect(page.getByTestId("guide-env-judge")).toBeVisible();
  expect(await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth)).toBeLessThanOrEqual(0);
});

test("attendance: no records, a real zero and a failure read differently", async ({ page }) => {
  await mockApi(page, { ...signedIn, "/api/attendance/statistics": stats() });
  await page.goto("/app/attendance");
  await expect(page.getByTestId("attendance-no-records")).toContainText("No attendance has been recorded today.");
  await expect(page.getByTestId("demo-guide-link")).toHaveAttribute("href", "/explore-demo/guide");

  // Records exist and nobody is late: Late is a true zero, without the note.
  await page.unrouteAll();
  await mockApi(page, { ...signedIn, "/api/attendance/statistics": stats({ present: 38, absent: 2, deviceEvents: 38 }) });
  await page.reload();
  await expect(page.getByTestId("stat-present")).toContainText("38");
  await expect(page.getByTestId("stat-late")).toContainText("0");
  await expect(page.getByTestId("attendance-no-records")).toHaveCount(0);

  // The request failed: neither a zero nor "nothing here".
  await page.unrouteAll();
  await mockApi(page, signedIn);
  await page.reload();
  await expect(page.getByText("Couldn't load attendance figures")).toBeVisible();
  await expect(page.getByTestId("stat-present")).toContainText("—");
  await expect(page.getByText("Unable to load breaks.")).toBeVisible();
  await expect(page.getByText("Nothing to review")).toHaveCount(0);
  await expect(page.getByText("No overdue breaks")).toHaveCount(0);
  await expect(page.getByTestId("attendance-no-records")).toHaveCount(0);
});

test("home: a missing day is named, and a failed count is not shown as zero", async ({ page }) => {
  await mockApi(page, { ...signedIn, "/api/factories": [{ ...FACTORY, isActive: true, lineCount: 1 }], "/api/analytics/overview": overview(0) });
  await page.goto("/app");
  await expect(page.getByTestId("home-no-attendance")).toHaveText("No attendance has been recorded today.");
  await expect(page.getByTestId("home-panel-production")).toContainText("No output counter has reported in this period.");
  await expect(page.getByTestId("home-users")).toContainText("Unable to load");
  await expect(page.getByTestId("home-approvals")).toContainText("Unable to load");

  await page.unrouteAll();
  await mockApi(page, {
    ...signedIn, "/api/factories": [{ ...FACTORY, isActive: true, lineCount: 1 }], "/api/analytics/overview": overview(38),
    "/api/users": { items: [], total: 7 }, "/api/approvals": { pendingCount: 0, items: [], total: 0, page: 1, pageSize: 20 },
  });
  await page.reload();
  await expect(page.getByTestId("home-users")).toContainText("7");
  await expect(page.getByTestId("home-approvals")).toContainText("0");
  await expect(page.getByTestId("home-approvals")).not.toContainText("Unable to load");
  await expect(page.getByTestId("home-no-attendance")).toHaveCount(0);
});

test("an ordinary sign-in doesn't show the demo guide link", async ({ page }) => {
  await mockApi(page, { "/api/auth/refresh": { accessToken: "test", expiresIn: 900, user: { ...USER, judgeDemo: undefined } }, "/api/attendance/statistics": stats() });
  await page.goto("/app/attendance");
  await expect(page.getByTestId("attendance-stats")).toBeVisible();
  await expect(page.getByTestId("demo-guide-link")).toHaveCount(0);
});
