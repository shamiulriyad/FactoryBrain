import { expect, test } from "@playwright/test";
import { env, login, prepare, type Role } from "./helpers";

// The date range on history lists: choosing a period asks the server for that
// period (nothing is filtered in the browser), and "All dates" asks for everything.
test.beforeEach(async ({ page }) => {
  await prepare(page);
});

const LISTS: { page: string; range: string; api: string; from?: string; as?: Role; keeps?: boolean }[] = [
  { page: "/app/approvals", range: "approvals-range", api: "/api/approvals" },
  { page: "/app/insights", range: "insights-range", api: "/api/insights" },
  { page: "/app/audit", range: "audit-range", api: "/api/audit" },
  { page: "/app/monitoring/alerts", range: "alerts-range", api: "/api/monitoring/alerts" },
  { page: "/app/cameras-devices/health", range: "device-events-range", api: "/api/devices/events" },
  { page: "/app/inventory", range: "inventory-range", api: "/api/inventory/movements" },
  { page: "/app/attendance/corrections", range: "corrections-range", api: "/api/attendance/corrections" },
  { page: "/app/planning/exceptions", range: "exc-range", api: "/api/planning/exceptions" },
  { page: "/app/planning/orders", range: "orders-due-range", api: "/api/production/orders", from: "dueFrom" },
  { page: "/app/planning/plans", range: "plans-range", api: "/api/planning/daily-plans" },
  { page: "/app/planning/targets", range: "targets-range", api: "/api/planning/targets" },
  { page: "/app/planning/allocations", range: "alloc-range", api: "/api/planning/allocations" },
  { page: "/app/production?tab=orders", range: "prod-orders-range", api: "/api/production/orders", from: "dueFrom" },
  { page: "/app/production?tab=plans", range: "prod-plans-range", api: "/api/production/plans" },
  { page: "/app/production?tab=history", range: "prod-output-range", api: "/api/production/output" },
  { page: "/app/activity", range: "floor-alerts-range", api: "/api/floor-alerts" },
  { page: "/app/documents/settings", range: "doc-runs-range", api: "/api/documents/schedule-runs" },
  { page: "/app/medical/checkups", range: "campaigns-range", api: "/api/medical/checkups/campaigns", as: "medic" },
  { page: "/app/medical/awareness", range: "sessions-range", api: "/api/medical/awareness/sessions", as: "medic" },
  { page: `/app/medical/workers/${env.workerId}`, range: "worker-health-range", api: `/api/medical/profiles/${env.workerId}`, keeps: true, as: "medic" },
  { page: `/app/workers/${env.workerId}`, range: "worker-assignments-range", api: `/api/workers/${env.workerId}/assignments`, keeps: true },
  { page: "/app/me", range: "my-attendance-range", api: "/api/attendance/me", as: "worker" },
  { page: "/app/me/health", range: "my-health-range", api: "/api/medical/me", keeps: true, as: "worker" }
];

for (const list of LISTS) {
  test(`${list.page} loads a chosen period from the server`, async ({ page }) => {
    const errors: string[] = [];
    page.on("pageerror", (e) => errors.push(e.message));
    await login(page, list.as ?? "admin", list.page);
    const period = page.getByTestId(`${list.range}-period`);
    await expect(period).toBeVisible();
    const asked = (has: boolean) => page.waitForResponse((r) => {
      const u = new URL(r.url());
      return u.pathname === list.api && u.searchParams.has(list.from ?? "from") === has;
    });

    const [year] = await Promise.all([asked(true), period.selectOption("12m")]);
    expect(year.status()).toBe(200);
    await expect(period).toHaveValue("12m");
    const all = asked(false).catch(() => null);
    await period.selectOption("all");
    await expect(period).toHaveValue("all");
    if (!list.keeps) expect((await all)?.status()).toBe(200);
    expect(errors).toEqual([]);
  });
}

test("delivery dates can be looked at ahead: the coming days and the whole month", async ({ page }) => {
  await login(page, "admin", "/app/planning/orders");
  const period = page.getByTestId("orders-due-range-period");
  const asked = () => page.waitForResponse((r) => {
    const u = new URL(r.url());
    return u.pathname === "/api/production/orders" && u.searchParams.has("dueFrom");
  });
  const today = new Date(Date.now() + 6 * 3600_000).toISOString().slice(0, 10);

  const [next] = await Promise.all([asked(), period.selectOption("next30")]);
  const n = new URL(next.url()).searchParams;
  expect(n.get("dueFrom")).toBe(today);
  expect((Date.parse(n.get("dueTo")!) - Date.parse(today)) / 86_400_000).toBe(29);

  const [month] = await Promise.all([asked(), period.selectOption("month")]);
  const m = new URL(month.url()).searchParams;
  expect(m.get("dueFrom")).toBe(`${today.slice(0, 8)}01`);
  expect(new Date(Date.parse(m.get("dueTo")!) + 86_400_000).getUTCDate()).toBe(1);
  await expect(period).toHaveValue("month");
});
