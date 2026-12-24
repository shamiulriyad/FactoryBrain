// Rules of the video test (src/lib/floorVision): run with `npm run test:floor-vision`.
// Needs Node 22.18+ / 24, which runs TypeScript files directly.

import assert from "node:assert/strict";
import { test } from "node:test";
import { FloorTracker, headBent } from "../src/lib/floorVision/work.ts";
import { GREY_H, GREY_W, changedShare, decode, letterbox } from "../src/lib/floorVision/frame.ts";

const ASPECT = 16 / 9;

/** A person; bent = head down over the work (nose under the ears, near shoulder height). */
function person({ x = 0.4, y = 0.3, w = 0.15, h = 0.4, score = 0.8, hand = 0, body = 0, bent = false } = {}) {
  const shoulderY = y + 0.15, half = 0.05, sw = 2 * half * ASPECT;
  const ear = bent ? shoulderY - 0.25 * sw : shoulderY - 0.6 * sw;
  const nose = bent ? ear + 0.35 * sw : ear + 0.12 * sw;
  const k = Array.from({ length: 17 }, () => [0, 0, 0]);
  const c = x + w / 2;
  k[0] = [c, nose, 0.9]; k[3] = [c - 0.02, ear, 0.9]; k[4] = [c + 0.02, ear, 0.9];
  k[5] = [c - half, shoulderY, 0.9]; k[6] = [c + half, shoulderY, 0.9];
  return { x, y, w, h, score, keypoints: k, handMotion: hand, bodyMotion: body };
}

/** Runs the tracker at 5 pictures a second; `at(t)` gives the detections. */
function play(at, seconds, idle = 5) {
  const tr = new FloorTracker(ASPECT, idle), signals = [];
  for (let i = 0; i <= seconds * 5; i++) signals.push(...tr.update(at(i / 5), i / 5));
  return { signals, people: tr.people() };
}
const states = (signals) => signals.filter((s) => s.kind === "WORK_STATE").map((s) => s.state);

test("moving hands are work, reported once", () => {
  const { signals, people } = play(() => [person({ hand: 0.4 })], 8);
  assert.deepEqual(signals.map((s) => s.kind), ["PERSON_DETECTED", "WORK_STATE"]);
  assert.equal(people[0].state, "WORKING");
  assert.equal(people[0].why, "hands");
});

test("a person who stops is signalled after the chosen time, not before", () => {
  const at = (t) => [person({ hand: t < 5 ? 0.4 : 0 })];
  assert.deepEqual(states(play(at, 9).signals), ["WORKING"]);
  const { signals } = play(at, 13);
  assert.deepEqual(states(signals), ["WORKING", "NO_WORK_MOVEMENT"]);
  const s = signals.at(-1);
  assert.equal(s.previousState, "WORKING");
  assert.ok(s.at >= 10 && s.at <= 12, `at ${s.at}`);
});

test("and is working again when the hands move again", () => {
  const { signals } = play((t) => [person({ hand: t < 9 ? 0 : 0.4 })], 13);
  assert.deepEqual(states(signals), ["NO_WORK_MOVEMENT", "WORKING"]);
});

test("sewing with the head down and almost no movement is work, but not for ever", () => {
  const at = () => [person({ hand: 0.02, bent: true })];
  const { signals, people } = play(at, 12);
  assert.deepEqual(states(signals), ["WORKING"]);
  assert.equal(people[0].why, "steady");
  assert.deepEqual(states(play(at, 24).signals), ["WORKING", "NO_WORK_MOVEMENT"]);
  assert.equal(headBent(person({ bent: false }), ASPECT), false);
});

test("no verdict about people who are far away or whose hands are hidden", () => {
  assert.deepEqual(states(play(() => [person({ h: 0.15, hand: 0 })], 12).signals), []);
  const hidden = play(() => [person({ hand: null, body: 0.01 })], 12);
  assert.deepEqual(states(hidden.signals), []);
  assert.equal(hidden.people[0].why, "hidden");
});

test("walking is walking", () => {
  const { signals } = play((t) => [person({ x: 0.05 + t * 0.08, hand: 0.5 })], 8);
  assert.ok(states(signals).includes("WALKING"));
  // A box that jumps sideways once (someone passing in front) is not.
  const jump = play((t) => [person({ x: t < 4 ? 0.4 : 0.46, w: 0.2, h: 0.23, hand: 0.5 })], 8);
  assert.deepEqual(states(jump.signals), ["WORKING"]);
});

test("numbers stay with their person through a short gap; leaving is signalled", () => {
  const two = (t) => [person({ x: 0.1, hand: 0.3 }), ...(t > 3 && t < 4.5 ? [] : [person({ x: 0.6, hand: 0.3 })])];
  const a = play(two, 8);
  assert.deepEqual(a.people.map((p) => p.id), [1, 2]);
  assert.ok(!a.signals.some((s) => s.kind === "PERSON_LOST"));
  const b = play((t) => (t < 3 ? [person({ hand: 0.3 })] : []), 8);
  assert.deepEqual(b.signals.map((s) => s.kind), ["PERSON_DETECTED", "WORK_STATE", "PERSON_LOST"]);
  assert.equal(b.people.length, 0);
});

test("one flicker of a detection is nobody", () => {
  assert.equal(play((t) => (t === 1 ? [person()] : []), 4).signals.length, 0);
});

test("signal numbers are 1, 2, 3 …", () => {
  const { signals } = play((t) => [person({ hand: t < 5 ? 0.4 : 0 })], 13);
  assert.deepEqual(signals.map((s) => s.seq), signals.map((_, i) => i + 1));
});

test("model output: duplicates merged, coordinates relative to the video, movement measured at the hand", () => {
  const box = letterbox(1920, 1080);
  assert.deepEqual(box, { x: 0, y: 2, w: 960, h: 540 });
  const n = 3, out = new Float32Array(56 * n);
  const set = (i, cx, cy, w, h, score) => {
    [cx, cy, w, h, score].forEach((v, r) => { out[r * n + i] = v; });
    out[(5 + 27) * n + i] = 480; out[(6 + 27) * n + i] = 272; out[(7 + 27) * n + i] = 0.9;   // left wrist
  };
  set(0, 480, 272, 96, 270, 0.9); set(1, 484, 274, 96, 270, 0.6); set(2, 100, 100, 50, 50, 0.1);
  const before = new Uint8Array(GREY_W * GREY_H), after = new Uint8Array(GREY_W * GREY_H);
  for (let y = 126; y < 146; y++) for (let x = 230; x < 250; x++) after[y * GREY_W + x] = 200;
  const people = decode(out, n, box, after, before);
  assert.equal(people.length, 1);
  assert.ok(Math.abs(people[0].x - 0.45) < 1e-6 && Math.abs(people[0].h - 0.5) < 1e-6);
  assert.ok(people[0].handMotion > 0.3 && people[0].bodyMotion < 0.1);
  assert.equal(changedShare(after, after, 0, 0, 960, 544), 0);
});
