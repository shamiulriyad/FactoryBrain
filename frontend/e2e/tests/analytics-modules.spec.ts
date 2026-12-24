import { expect, test } from "@playwright/test";
import { login, prepare } from "./helpers";

// The system-wide analytics: the overview, every module page, the filters kept
// in the address, and what a role without a module gets to see.
test.beforeEach(async ({ page }) => {
  await prepare(page);
});

test("the overview leads to every module, and every module page opens without an error", async ({ page }) => {
  test.setTimeout(180_000);
  const errors: string[] = [];
  page.on("pageerror", (e) => errors.push(e.message));
  page.on("response", (r) => { if (r.status() >= 500) errors.push(`${r.status()} ${r.url()}`); });
  const list = page.waitForResponse((r) => new URL(r.url()).pathname === "/api/analytics/summary");
  await login(page, "admin", "/app/analytics");
  const modules = ((await (await list).json()) as { modules: { module: { id: string } }[] }).modules.map((m) => m.module.id);
  expect(modules.length).toBeGreaterThanOrEqual(12);
  for (const id of modules) await expect(page.getByTestId(`module-card-${id}`)).toBeVisible();
  for (const id of modules) {
    await page.goto(`/app/analytics/modules/${id}`);
    await expect(page.getByTestId(`analytics-module-${id}`)).toBeVisible();
    await expect(page.getByTestId("module-scope")).toBeVisible();
    await expect(page.getByTestId("module-kpis")).toBeVisible();
  }
  expect(errors).toEqual([]);
});

test("period, comparison and grouping go to the server and stay in the address", async ({ page }) => {
  await login(page, "manager", "/app/analytics/modules/output");
  await expect(page.getByTestId("module-scope")).toContainText("compared with");
  const asked = (key: string, value: string) => page.waitForResponse((r) => {
    const u = new URL(r.url());
    return u.pathname === "/api/analytics/modules/output" && u.searchParams.get(key) === value && r.status() === 200;
  });
  await Promise.all([asked("compare", "NONE"), page.getByTestId("module-compare").selectOption("NONE")]);
  await expect(page.getByTestId("module-scope")).not.toContainText("compared with");
  await Promise.all([asked("grain", "WEEK"), page.getByTestId("module-grain").selectOption("WEEK")]);
  await page.getByTestId("module-period").getByRole("button", { name: "90D" }).click();
  await expect(page).toHaveURL(/from=\d{4}-\d{2}-\d{2}/);
  await page.reload();
  await expect(page.getByTestId("module-compare")).toHaveValue("NONE");
  await expect(page.getByTestId("module-grain")).toHaveValue("WEEK");
});

test("a module outside the role is not listed and its address explains why", async ({ page }) => {
  await login(page, "supervisor", "/app/analytics");
  await expect(page.getByTestId("module-card-output")).toBeVisible();
  await expect(page.getByTestId("module-card-finance")).toHaveCount(0);
  await page.goto("/app/analytics/modules/finance");
  await expect(page.getByTestId("module-unavailable")).toBeVisible();
});

test("a worker has no analytics", async ({ page }) => {
  await login(page, "worker", "/app/me");
  await page.goto("/app/analytics");
  await expect(page.getByTestId("access-denied")).toBeVisible();
});

test("the module pages fit a phone", async ({ page }) => {
  await login(page, "manager", "/app/analytics"); // signs in at desktop width: the helper reads the email in the top bar
  await page.setViewportSize({ width: 390, height: 844 });
  for (const path of ["/app/analytics", "/app/analytics/modules/output", "/app/analytics/modules/people"]) {
    await page.goto(path);
    await expect(page.getByTestId("module-scope")).toBeVisible();
    expect(await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth)).toBeLessThanOrEqual(1);
  }
});
