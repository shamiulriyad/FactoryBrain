import { expect, test } from "@playwright/test";
import { ROLE_GROUPS } from "../../src/content/site/facts";
import { ROLE_BN, SCENES } from "../../src/content/site/dayStory";

// The public story page (/one-day): every role is in it, the picture follows the
// scroll, and it can be read in Bangla. No API is needed.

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
