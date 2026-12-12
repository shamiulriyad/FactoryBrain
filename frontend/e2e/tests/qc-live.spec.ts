import { expect, test } from "@playwright/test";
import { login, prepare } from "./helpers";

// The live QC camera on /app/vision: Chromium's built-in fake camera stands in
// for the webcam at the inspection table. "Check now" takes a picture from the
// live video and sends it as a normal QC inspection with no product type; the
// harness's TEST detector analyses it and names the garment, and the result
// shows on the same page without any upload.
test.use({
  launchOptions: { args: ["--use-fake-device-for-media-stream", "--use-fake-ui-for-media-stream"] },
  permissions: ["camera"]
});

test.beforeEach(async ({ page }) => {
  await prepare(page);
});

test("an Operator checks a garment from the live camera without uploading a photo", async ({ page }) => {
  await login(page, "operator", "/app/vision");
  await expect(page.getByTestId("qc-live")).toBeVisible();   // live camera is the default

  // Nobody types the product type: the model identifies the garment.
  await page.getByTestId("qc-live-camera-on").click();
  await expect(page.getByTestId("qc-live-video")).toBeVisible();
  await expect(page.getByTestId("qc-product")).toHaveValue("");
  await page.getByTestId("qc-line").fill("line-2");
  const created = page.waitForResponse((r) => r.url().endsWith("/api/qc/inspections") && r.request().method() === "POST");
  await page.getByTestId("qc-live-now").click();
  const res = await created;
  expect(res.status()).toBe(201);
  expect((await res.json()).productType).toBe("auto");

  const result = page.getByTestId("qc-live-result").first();
  await expect(result).toContainText(/QC-/);
  // The page follows the analysis until it is done.
  await expect(result).toContainText(/No defect found|defect/, { timeout: 30_000 });
  // The harness's TEST detector names the piece "Polo shirt"; it becomes the product type.
  await expect(result.getByTestId("qc-live-garment")).toHaveText("Polo shirt");
  await expect(page.getByTestId("qc-live-by-garment")).toContainText("Polo shirt × 1");
  await page.getByTestId("qc-live-camera-off").click();
  await expect(page.getByTestId("qc-live-video")).toBeHidden();
});
