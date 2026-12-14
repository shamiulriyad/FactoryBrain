import { expect, test } from "@playwright/test";
import { login, prepare } from "./helpers";

// The department agents (merchandising, planning, store, quality, workforce)
// come from the server like the floor agents and explain what they read.

test.beforeEach(async ({ page }) => {
  await prepare(page);
});

test("the department agents are listed and show how they work", async ({ page }) => {
  await login(page, "manager", "/app/agents");
  for (const id of ["merchandising-agent", "planning-agent", "store-agent", "quality-agent", "workforce-agent"]) {
    await expect(page.locator(`[data-agent-id="${id}"]`).first()).toBeVisible();
  }
  const merch = page.locator('[data-agent-id="merchandising-agent"]').first();
  await expect(merch).toContainText("Buyer orders & TNA");
  await merch.getByTestId("agent-how-link").click();
  await expect(page).toHaveURL(/\/app\/agents\/merchandising-agent/);
  const read = page.getByTestId("agent-step-read");
  await expect(read).toContainText("Buyer orders & TNA");
  await expect(read).toContainText("overdue or upcoming milestones");
});
