import { expect, test } from "@playwright/test";
import { ROLE_GROUPS } from "../../src/content/site/facts";
import { ROLE_BN, SCENES } from "../../src/content/site/dayStory";

// The public story page (/one-day): every role is in it, the picture follows the
// scroll, and it can be read in Bangla. No API is needed: the demo page's role list is played by the test.

const ROLES = ROLE_GROUPS.flatMap((g) => g.roles);

test("the story has a part for every role on the site", () => {
  const cast = new Set(SCENES.flatMap((s) => s.beats.map((b) => b.who)).filter((w) => w !== "BunonBrain"));
  expect([...cast].sort()).toEqual([...ROLES].sort());
  expect(Object.keys(ROLE_BN).sort()).toEqual([...ROLES].sort());
  // One beat per actor in a scene (the list is keyed by actor).
  for (const s of SCENES) expect(new Set(s.beats.map((b) => b.who)).size, s.id).toBe(s.beats.length);
});

test("the picture follows the scroll, and a role leads to its scene", async ({ page }) => {
  await page.goto("/one-day");
  const stage = page.getByTestId("story-stage");
  await expect(stage).toHaveAttribute("data-scene", "gate-opens");
  await expect(page.getByTestId("story-role")).toHaveCount(ROLES.length);

  await page.getByTestId("story-role").filter({ hasText: "Doctor" }).click();
  await expect(stage).toHaveAttribute("data-scene", "someone-dizzy");
  await expect(stage.locator('[data-place="medical"]')).toHaveAttribute("data-state", "lit");
  await expect(page.getByTestId("story-left")).toHaveText("540");

  await page.getByRole("button", { name: "Next scene" }).click();
  await expect(stage).toHaveAttribute("data-scene", "behind-plan");
});

test("the story can be read in Bangla", async ({ page }) => {
  await page.goto("/one-day");
  await page.getByRole("button", { name: "বাংলা" }).click();
  await expect(page.getByRole("heading", { level: 1 })).toHaveText("একটা অর্ডার আজ রাতেই যেতে হবে।");
  await expect(page.getByTestId("story-left")).toHaveText("৮০০");
});

test("the demo's role list leads into the story", async ({ page }) => {
  await page.route((u) => u.pathname.startsWith("/api/"), (route) =>
    new URL(route.request().url()).pathname === "/api/auth/judge"
      ? route.fulfill({
          json: {
            enabled: true, factoryName: "E2E Test Factory", factoryCode: "E2E", sessionHours: 12,
            roles: [{ roleId: "Doctor", name: "Doctor", description: "The factory doctor.", scope: "Factory", identityName: "Test Doctor", identityEmail: "d@example.test", current: false }],
          },
        })
      : route.fulfill({ status: 401, json: {} }),
  );
  await page.goto("/explore-demo");
  const story = page.getByTestId("demo-story");
  // The story is above the roles and leaves them on the first screen.
  const roles = (await page.getByTestId("demo-teams").boundingBox())!;
  expect((await story.boundingBox())!.y).toBeLessThan(roles.y);
  await expect(page.getByTestId("demo-teams").getByText("Healthcare")).toBeInViewport({ ratio: 1 });
  await story.getByRole("link", { name: "Read the story" }).click();
  await expect(page).toHaveURL(/\/one-day$/);
  await expect(page.getByTestId("story-stage")).toBeVisible();

  // With a team open the page is about its roles only.
  await page.goto("/explore-demo?team=healthcare");
  await expect(page.getByTestId("demo-role-Doctor")).toBeVisible();
  await expect(page.getByTestId("demo-story")).toHaveCount(0);

  await page.goto("/explore-demo");
  await page.getByTestId("demo-story").getByRole("link", { name: "বাংলায় পড়ুন" }).click();
  await expect(page.getByRole("heading", { level: 1 })).toHaveText("একটা অর্ডার আজ রাতেই যেতে হবে।");
});
