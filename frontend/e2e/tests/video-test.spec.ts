import { expect, test, type Page } from "@playwright/test";

// The video test's sample videos: a visitor without a floor video can still try
// the detector. The API's answers are played by the test, so nothing is stored.
// Needs installed Chrome: Playwright's own Chromium can't play H.264.

test.use({ channel: "chrome" });

const FACTORY = { id: "11111111-1111-4111-8111-111111111111", code: "E2E", name: "E2E Test Factory" };
const USER = {
  id: "22222222-2222-4222-8222-222222222222", email: "m@example.test", fullName: "Test Manager", role: "FactoryManager", roles: ["FactoryManager"],
  permissions: ["monitoring.view", "self.view"], scope: "Factory", factories: [FACTORY], lineIds: [], mustChangePassword: false,
};

async function open(page: Page) {
  await page.addInitScript(() => {
    for (const k of ["onboardingComplete", "tourCompleted", "tourDismissed"]) window.localStorage.setItem(`bunonbrain:${k}`, "true");
    window.localStorage.setItem("bunonbrain:locale", '"en"');
  });
  await page.route((u) => u.pathname.startsWith("/api/") || u.pathname.startsWith("/hubs/"), (route) =>
    new URL(route.request().url()).pathname === "/api/auth/refresh"
      ? route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify({ accessToken: "test", expiresIn: 900, user: USER }) })
      : route.fulfill({ status: 503, contentType: "application/json", body: JSON.stringify({ title: "Service unavailable", status: 503 }) }));
  await page.goto("/app/monitoring/video-test");
}

for (const id of ["sewing-operator", "folding-table", "busy-line"])
  test(`the sample ${id} loads and can be started`, async ({ page }) => {
    await open(page);
    const card = page.getByTestId(`video-test-sample-${id}`);
    await expect(page.getByTestId("video-test-samples")).toContainText("Want to test this model?");
    await card.click();
    await expect(card).toHaveAttribute("aria-pressed", "true");
    await expect(page.getByTestId("video-test-start")).toBeEnabled();
    await expect(page.getByTestId("video-test-problem")).toHaveCount(0);
  });

test("a sample finds people, and stopping frees the choice again", async ({ page }) => {
  test.setTimeout(120_000);
  await open(page);
  await page.getByTestId("video-test-sample-sewing-operator").click();
  await page.getByTestId("video-test-start").click();
  await expect(page.getByTestId("video-test-person").first()).toBeVisible({ timeout: 90_000 });
  await expect(page.getByTestId("video-test-sample-busy-line")).toBeDisabled();
  await page.getByTestId("video-test-stop").click();
  await page.getByTestId("video-test-sample-busy-line").click();
  await expect(page.getByTestId("video-test-person")).toHaveCount(0);
  await expect(page.getByTestId("video-test-start")).toBeEnabled();
});
