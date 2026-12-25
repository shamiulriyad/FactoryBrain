import { expect, test, type Page } from "@playwright/test";

// The phone sensor page with a mocked API and made-up motion: needs only the web server.

const PATH = "/sensor#id=11111111-2222-3333-4444-555555555555&key=test-key";

/** 10 Hz vibration of 12 mm/s RMS with gravity, as a phone lying on a machine reports it. */
async function shake(page: Page) {
  await page.evaluate(() => {
    const amplitude = Math.SQRT2 * 0.012 * 2 * Math.PI * 10;
    window.setInterval(() => {
      const t = performance.now() / 1000;
      window.dispatchEvent(new DeviceMotionEvent("devicemotion", {
        accelerationIncludingGravity: { x: 0, y: 0, z: 9.81 + amplitude * Math.cos(2 * Math.PI * 10 * t) },
      }));
    }, 16);
  });
}

test.use({ permissions: ["accelerometer", "gyroscope"] });

test("the link fills in the device, the key leaves the address bar and vibration is sent", async ({ page }) => {
  const sent: { headers: Record<string, string>; body: { messageId: string; vibrationMmS: number } }[] = [];
  await page.route("**/api/iot/device/telemetry", async (route) => {
    sent.push({ headers: route.request().headers(), body: route.request().postDataJSON() });
    await route.fulfill({ status: 201, json: {} });
  });
  await page.goto(PATH);
  await expect(page.getByLabel("Device id")).toHaveValue("11111111-2222-3333-4444-555555555555");
  expect(page.url()).not.toContain("test-key");

  await shake(page);
  await page.getByRole("button", { name: "Start sending" }).click();
  await expect(page.getByText(/2 readings received/)).toBeVisible({ timeout: 15_000 });

  const last = sent[sent.length - 1];
  expect(last.headers["x-device-id"]).toBe("11111111-2222-3333-4444-555555555555");
  expect(last.headers["x-device-key"]).toBe("test-key");
  expect(last.body.vibrationMmS).toBeGreaterThan(9);
  expect(last.body.vibrationMmS).toBeLessThan(15);
  expect(new Set(sent.map((s) => s.body.messageId)).size).toBe(sent.length);
});

test("a refused key stops sending and says why", async ({ page }) => {
  await page.route("**/api/iot/device/telemetry", (route) => route.fulfill({ status: 401, json: { detail: "Send the device's id and its key." } }));
  await page.goto(PATH);
  await shake(page);
  await page.getByRole("button", { name: "Start sending" }).click();
  await expect(page.getByText("Send the device's id and its key.")).toBeVisible({ timeout: 15_000 });
  await expect(page.getByRole("button", { name: "Start sending" })).toBeVisible();
});

test("without a motion sensor nothing is sent", async ({ page }) => {
  let calls = 0;
  await page.route("**/api/iot/device/telemetry", (route) => { calls++; return route.fulfill({ status: 201, json: {} }); });
  await page.goto(PATH);
  await page.getByRole("button", { name: "Start sending" }).click();
  await expect(page.getByText(/No motion readings yet/)).toBeVisible({ timeout: 15_000 });
  expect(calls).toBe(0);
});

test.describe("motion access refused", () => {
  test.use({ permissions: [] });
  test("says so and doesn't start", async ({ page }) => {
    await page.goto(PATH);
    await page.getByRole("button", { name: "Start sending" }).click();
    await expect(page.getByText(/Motion access was refused/)).toBeVisible();
    await expect(page.getByRole("button", { name: "Start sending" })).toBeVisible();
  });
});
