import { expect, test, type Page } from "@playwright/test";

// The judge demo's one-click features: each opens its page as the role that uses
// it, and the teams stay on a laptop's first screen. The API's answers are played
// by the test.

const FACTORY = { id: "11111111-1111-4111-8111-111111111111", code: "E2E", name: "NextGen Apparel Ltd" };
const PERMISSIONS: Record<string, string[]> = {
  FactoryManager: ["monitoring.view", "knowledge.view", "approvals.view", "self.view"],
  QcOfficer: ["qc.view", "qc.manage", "self.view"],
  CommercialOfficer: ["documents.view", "self.view"],
};
const role = (roleId: string) => ({ roleId, name: roleId, description: "A role.", scope: "Factory", identityName: "Test", identityEmail: "t@example.test", current: false });

async function play(page: Page, roleIds: string[], refuse = false) {
  const asked: string[] = [];
  const user = (r: string) => ({
    id: "22222222-2222-4222-8222-222222222222", email: "t@example.test", fullName: "Test", role: r, roles: [r], permissions: PERMISSIONS[r], scope: "Factory",
    factories: [FACTORY], lineIds: [], mustChangePassword: false, judgeDemo: true, judgeDemoExpiresAt: new Date(Date.now() + 36e5).toISOString(),
  });
  await page.route((u) => u.pathname.startsWith("/api/") || u.pathname.startsWith("/hubs/"), (route) => {
    const path = new URL(route.request().url()).pathname, post = route.request().method() === "POST";
    if (path === "/api/auth/judge" && post) {
      const id = route.request().postDataJSON().roleId as string;
      asked.push(id);
      return refuse ? route.fulfill({ status: 429, json: {} }) : route.fulfill({ json: { accessToken: "test", expiresIn: 900, user: user(id) } });
    }
    if (path === "/api/auth/judge") return route.fulfill({ json: { enabled: true, factoryName: FACTORY.name, factoryCode: FACTORY.code, sessionHours: 12, roles: roleIds.map(role) } });
    if (path === "/api/auth/refresh" && asked.length) return route.fulfill({ json: { accessToken: "test", expiresIn: 900, user: user(asked[asked.length - 1]) } });
    return route.fulfill({ status: path === "/api/auth/refresh" ? 401 : 503, json: { title: "Service unavailable", status: 503 } });
  });
  await page.goto("/explore-demo");
  return asked;
}

const ALL = Object.keys(PERMISSIONS);
const OPENS: [id: string, roleId: string, url: RegExp][] = [
  ["live", "FactoryManager", /\/app\/fault-to-repair$/],
  ["video", "FactoryManager", /\/app\/monitoring\/video-test\?sample=sewing-operator$/],
  ["garment", "QcOfficer", /\/app\/qc$/],
  ["ask", "FactoryManager", /\/app\/ask\?q=What/],
  ["invoice", "CommercialOfficer", /\/app\/documents\/list\?type=commercial\.invoice$/],
];

for (const [id, roleId, url] of OPENS)
  test(`${id} opens its page as ${roleId}`, async ({ page }) => {
    const asked = await play(page, ALL);
    await page.getByTestId(`demo-${id}-open`).click();
    await expect(page).toHaveURL(url, { timeout: 45_000 });
    expect(asked).toEqual([roleId]);
    await expect(page.getByTestId("access-denied")).toHaveCount(0);
    if (id === "video") await expect(page.getByTestId("video-test-sample-sewing-operator")).toHaveAttribute("aria-pressed", "true");
    if (id === "ask") await expect(page.getByRole("textbox").first()).toHaveValue(/vibrates too much/);
  });

test("the features come first and the teams still start on a laptop's first screen", async ({ page }) => {
  await page.setViewportSize({ width: 1366, height: 768 });
  await play(page, ALL);
  await expect(page.getByTestId("demo-highlights").getByRole("button")).toHaveCount(5);
  await expect(page.getByTestId("demo-highlights")).toBeInViewport({ ratio: 1 });
  await expect(page.getByTestId("demo-teams").getByText("Management & administration").first()).toBeInViewport({ ratio: 1 });
});

test("a missing role's feature is left out, a refusal is explained, and an open team shows only its roles", async ({ page }) => {
  await play(page, ["FactoryManager"], true);
  await expect(page.getByTestId("demo-highlights").getByRole("button")).toHaveCount(3);
  await page.getByTestId("demo-live-open").click();
  await expect(page.getByRole("alert").filter({ hasText: "Too many sign-ins" })).toBeVisible();
  await expect(page.getByTestId("demo-live-open")).toBeEnabled();
  await page.goto("/explore-demo?team=management");
  await expect(page.getByTestId("demo-highlights")).toHaveCount(0);
});
