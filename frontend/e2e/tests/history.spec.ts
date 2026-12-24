import { expect, test } from "@playwright/test";
import { login, prepare } from "./helpers";

// The date range on history lists: choosing a period asks the server for that
// period (nothing is filtered in the browser), and "All dates" asks for everything.
test.beforeEach(async ({ page }) => {
  await prepare(page);
});

const LISTS: { page: string; range: string; api: string; from?: string }[] = [
  { page: "/app/approvals", range: "approvals-range", api: "/api/approvals" },
  { page: "/app/insights", range: "insights-range", api: "/api/insights" },
  { page: "/app/audit", range: "audit-range", api: "/api/audit" },
  { page: "/app/monitoring/alerts", range: "alerts-range", api: "/api/monitoring/alerts" },
  { page: "/app/cameras-devices/health", range: "device-events-range", api: "/api/devices/events" },
  { page: "/app/inventory", range: "inventory-range", api: "/api/inventory/movements" },
  { page: "/app/attendance/corrections", range: "corrections-range", api: "/api/attendance/corrections" },
  { page: "/app/planning/exceptions", range: "exc-range", api: "/api/planning/exceptions" },
  { page: "/app/planning/orders", range: "orders-due-range", api: "/api/production/orders", from: "dueFrom" }
];

for (const list of LISTS) {
  test(`${list.page} loads a chosen period from the server`, async ({ page }) => {
    const errors: string[] = [];
    page.on("pageerror", (e) => errors.push(e.message));
    await login(page, "admin", list.page);
    const period = page.getByTestId(`${list.range}-period`);
    await expect(period).toBeVisible();
    const asked = (has: boolean) => page.waitForResponse((r) => {
      const u = new URL(r.url());
      return u.pathname === list.api && u.searchParams.has(list.from ?? "from") === has;
    });

    const [year] = await Promise.all([asked(true), period.selectOption("12m")]);
    expect(year.status()).toBe(200);
    await expect(period).toHaveValue("12m");
    const [all] = await Promise.all([asked(false), period.selectOption("all")]);
    expect(all.status()).toBe(200);
    expect(errors).toEqual([]);
  });
}
