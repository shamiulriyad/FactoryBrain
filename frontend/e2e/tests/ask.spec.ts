import { expect, test, type Page } from "@playwright/test";
import { apiAs, env, fakeLlmStats, login, prepare } from "./helpers";

// Every state below is produced by the real API for that request; nothing is
// stubbed in the browser. Ask answers through the Python RAG service (here the
// harness's local fake of it): a cited answer is "Live", an answer citing
// nothing is "No source", and a failed service is an error, never a substitute
// answer. The model in Settings → AI does not take part in Ask.
test.describe.configure({ mode: "serial" });

async function ask(page: Page, question: string) {
  const answered = page.waitForResponse((r) => r.url().endsWith("/api/ask") && r.request().method() === "POST");
  await page.getByTestId("ask-input").fill(question);
  await page.getByTestId("ask-input").press("Enter");
  const res = await answered;
  expect(res.status()).toBe(200);
  const body = await res.json();
  await expect(page.getByTestId("ask-finding").last()).toBeVisible();
  return body as { mode: string; warning?: string | null; finding: string; citations: unknown[] };
}

const chip = (page: Page) => page.getByTestId("ask-source-chip");

async function setModel(enabled: boolean) {
  const admin = await apiAs("admin");
  const res = await admin.post("/api/settings/llm", {
    data: enabled
      ? { provider: "openai", apiKey: "e2e-fake-key-not-a-real-key", model: "e2e-chat-model" }
      : { clearAll: true },
  });
  expect(res.status()).toBe(200);
  const status = await res.json();
  expect(status.mode).toBe(enabled ? "live" : "demo");
  expect(JSON.stringify(status)).not.toContain("e2e-fake-key"); // the key is never echoed
  await admin.dispose();
}

test.beforeEach(async ({ page }) => {
  await prepare(page);
  await login(page, "supervisor", "/app/ask");
});

test.afterAll(async () => {
  await setModel(false);
});

test("a cited answer from the RAG service is labelled Live, with its sources and best match", async ({ page }) => {
  const before = await fakeLlmStats();
  const body = await ask(page, "needle breakage procedure");
  expect(body.mode).toBe("live");
  expect(body.citations.length).toBeGreaterThan(0);
  await expect(chip(page)).toHaveAttribute("data-mode", "live");
  await expect(chip(page)).toHaveText("Live");
  await expect(page.getByTestId("ask-finding")).toContainText("E2E-RAG-ANSWER");
  const sources = page.getByTestId("ask-citations");
  await expect(sources).toContainText("Sources (1)");
  await expect(sources).toContainText("best match 80%");
  await sources.locator("summary").click();
  await expect(sources).toContainText("e2e-maintenance-manual.pdf");
  await expect(page.getByTestId("ask-notice")).toHaveCount(0);

  // Answered by the (fake) RAG service, not by the model in Settings → AI.
  const after = await fakeLlmStats();
  expect(after.rag ?? 0).toBe((before.rag ?? 0) + 1);
  expect(after.chat).toBe(before.chat);
});

test("nothing relevant retrieved: the answer is labelled No source", async ({ page }) => {
  const body = await ask(page, "zzqx purple volcano tax");
  expect(body.mode).toBe("no_source");
  await expect(chip(page)).toHaveAttribute("data-mode", "no_source");
  await expect(chip(page)).toHaveText("No source");
  await expect(page.getByTestId("ask-citations")).toHaveCount(0);
});

test("Ask does not depend on the Settings model: Live with the model switched on or off", async ({ page }) => {
  await setModel(true);
  const before = await fakeLlmStats();
  const on = await ask(page, "needle breakage procedure, model on");
  expect(on.mode).toBe("live");
  await expect(chip(page).last()).toHaveText("Live");

  await setModel(false);
  const off = await ask(page, "AQL 1.5 sampling plan normal inspection, model off");
  expect(off.mode).toBe("live");
  await expect(chip(page).last()).toHaveText("Live");

  const after = await fakeLlmStats();
  expect(after.chat).toBe(before.chat); // the Settings model is never called by Ask
});

test("when the RAG service fails, Ask shows the error and no made-up answer", async ({ page }) => {
  const before = await fakeLlmStats();
  const failed = page.waitForResponse((r) => r.url().endsWith("/api/ask") && r.request().method() === "POST");
  await page.getByTestId("ask-input").fill(`needle breakage ${env.forceRagFailure}`);
  await page.getByTestId("ask-input").press("Enter");
  expect((await failed).status()).toBe(503);
  await expect(page.getByText("The RAG service is unavailable")).toBeVisible();
  await expect(page.getByRole("button", { name: "Retry" })).toBeVisible();
  await expect(page.getByTestId("ask-finding")).toHaveCount(0);
  await expect(chip(page)).toHaveCount(0);

  const after = await fakeLlmStats();
  expect(after.ragFailures ?? 0).toBeGreaterThan(before.ragFailures ?? 0);
  expect(after.chat).toBe(before.chat);
});
