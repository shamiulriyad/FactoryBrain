// node --test scripts/test-vibration.mjs
// The phone sensor's vibration figure against signals with a known answer.
import test from "node:test";
import assert from "node:assert/strict";
import { vibrationMmS } from "../src/lib/vibration.ts";

const signal = (hz, mmS, { rate = 60, seconds = 3, gravity = 9.81 } = {}) =>
  Array.from({ length: rate * seconds + 1 }, (_, i) => {
    const t = i / rate;
    // velocity RMS → acceleration amplitude = √2 · v · 2πf
    return { t, x: 0, y: 0, z: gravity + ((Math.SQRT2 * mmS) / 1000) * 2 * Math.PI * hz * Math.cos(2 * Math.PI * hz * t) };
  });

for (const [hz, mm] of [[2, 20], [5, 4], [10, 12]]) {
  test(`${mm} mm/s at ${hz} Hz`, () => {
    const v = vibrationMmS(signal(hz, mm));
    assert.ok(Math.abs(v - mm) / mm < 0.12, `got ${v}`);
  });
}

test("a phone lying still measures nothing, whatever gravity is", () => assert.ok(vibrationMmS(signal(5, 0)) < 0.01));

test("too few readings give no figure", () => {
  assert.equal(vibrationMmS([]), null);
  assert.equal(vibrationMmS(signal(5, 4).slice(0, 10)), null);
});
