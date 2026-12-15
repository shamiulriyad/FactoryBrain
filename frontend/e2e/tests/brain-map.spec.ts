import { expect, test } from "@playwright/test";
import { login, prepare } from "./helpers";

// The one-brain view: every module of the company as a region of one brain,
// with the AI engines in the core, live signals and which role reaches what.

test.beforeEach(async ({ page }) => {
  await prepare(page);
});

test("the brain page opens on the one-brain view and explains every region", async ({ page }) => {
  await login(page, "manager", "/app/brain");
  await expect(page.getByTestId("one-brain")).toBeVisible();
  await expect(page.getByTestId("brain-svg")).toBeVisible();
  for (const id of ["qc-camera", "knowledge", "agents", "excel-ai", "approvals", "guard"]) {
    await expect(page.getByTestId(`brain-region-${id}`)).toBeVisible();
  }
  await expect(page.getByTestId("brain-models")).toContainText("Vision");

  // A region explains itself and links to its page.
  await page.getByTestId("brain-region-agents").click();
  const panel = page.getByTestId("brain-region-panel");
  await expect(panel).toContainText("Decision-making");
  await expect(panel).toContainText("Roles that can open it");
  await expect(panel.getByTestId("brain-region-open")).toHaveAttribute("href", "/app/agents");

  // The example walks through the brain; the role table lists every role.
  await page.getByTestId("brain-story-play").click();
  await expect(page.getByTestId("brain-story")).toContainText("audit log");
  await expect(page.getByTestId("brain-roles")).toContainText("Factory Manager");
  await expect(page.getByTestId("brain-roles")).toContainText("Doctor");

  // The factory graph is still one tab away.
  await page.getByTestId("brain-tab-graph").click();
  await expect(page.getByTestId("one-brain")).toHaveCount(0);
});
