// Video test: reading the pose model's output and measuring movement. Pure
// (typed arrays in, numbers out); used by the web worker and by the tests.

import type { Detection, Keypoint } from "./work";

/** The exported model's fixed input (yolo11n-pose, 16:9 plus padding). */
export const INPUT_W = 960;
export const INPUT_H = 544;
/** Movement is measured on a half-size grey picture. */
export const GREY_W = INPUT_W / 2;
export const GREY_H = INPUT_H / 2;
const MIN_SCORE = 0.25;
const NMS_IOU = 0.5;
const MAX_PEOPLE = 40;
/** Grey-level change that counts as movement (above video noise). */
const CHANGE = 14;

/** Where the video sits inside the padded model input. */
export type Letterbox = { x: number; y: number; w: number; h: number };

export function letterbox(vw: number, vh: number): Letterbox {
  const s = Math.min(INPUT_W / vw, INPUT_H / vh);
  const w = Math.round(vw * s), h = Math.round(vh * s);
  return { x: Math.floor((INPUT_W - w) / 2), y: Math.floor((INPUT_H - h) / 2), w, h };
}

/** RGBA pixels → the model's planar 0–1 RGB and the grey picture. */
export function prepare(rgba: Uint8ClampedArray, input: Float32Array, grey: Uint8Array) {
  const n = INPUT_W * INPUT_H;
  for (let i = 0, p = 0; i < n; i++, p += 4) {
    input[i] = rgba[p] / 255;
    input[n + i] = rgba[p + 1] / 255;
    input[2 * n + i] = rgba[p + 2] / 255;
  }
  const lum = (p: number) => rgba[p] * 0.299 + rgba[p + 1] * 0.587 + rgba[p + 2] * 0.114;
  for (let y = 0, o = 0; y < GREY_H; y++)
    for (let x = 0; x < GREY_W; x++, o++) {
      const p = (y * 2 * INPUT_W + x * 2) * 4;
      grey[o] = (lum(p) + lum(p + 4) + lum(p + INPUT_W * 4) + lum(p + INPUT_W * 4 + 4)) / 4;
    }
}

/** Share of pixels that changed inside a rectangle given in model-input pixels. */
export function changedShare(a: Uint8Array, b: Uint8Array, x0: number, y0: number, x1: number, y1: number): number {
  const l = Math.max(0, Math.floor(x0 / 2)), t = Math.max(0, Math.floor(y0 / 2));
  const r = Math.min(GREY_W, Math.ceil(x1 / 2)), d = Math.min(GREY_H, Math.ceil(y1 / 2));
  if (r <= l || d <= t) return 0;
  let changed = 0;
  for (let y = t; y < d; y++)
    for (let i = y * GREY_W + l, e = y * GREY_W + r; i < e; i++) if (Math.abs(a[i] - b[i]) > CHANGE) changed++;
  return changed / ((r - l) * (d - t));
}

/**
 * Model output [56 × anchors] (centre box, score, 17 keypoints; model-input
 * pixels) → people as fractions of the video frame, overlapping duplicates
 * removed, with their movement since the previous grey picture.
 */
export function decode(out: Float32Array, anchors: number, box: Letterbox, grey: Uint8Array, previous: Uint8Array | null): Detection[] {
  const cand: number[] = [];
  for (let i = 0; i < anchors; i++) if (out[4 * anchors + i] >= MIN_SCORE) cand.push(i);
  cand.sort((a, b) => out[4 * anchors + b] - out[4 * anchors + a]);
  const at = (row: number, i: number) => out[row * anchors + i];
  const kept: { x0: number; y0: number; x1: number; y1: number; i: number }[] = [];
  for (const i of cand) {
    const w = at(2, i), h = at(3, i), x0 = at(0, i) - w / 2, y0 = at(1, i) - h / 2, x1 = x0 + w, y1 = y0 + h;
    const dup = kept.some((k) => {
      const iw = Math.min(k.x1, x1) - Math.max(k.x0, x0), ih = Math.min(k.y1, y1) - Math.max(k.y0, y0);
      if (iw <= 0 || ih <= 0) return false;
      const inter = iw * ih;
      return inter / ((k.x1 - k.x0) * (k.y1 - k.y0) + w * h - inter) > NMS_IOU;
    });
    if (!dup) kept.push({ x0, y0, x1, y1, i });
    if (kept.length >= MAX_PEOPLE) break;
  }
  const fx = (x: number) => (x - box.x) / box.w, fy = (y: number) => (y - box.y) / box.h;
  return kept.map(({ x0, y0, x1, y1, i }) => {
    const keypoints: Keypoint[] = [];
    for (let k = 0; k < 17; k++) keypoints.push([fx(at(5 + k * 3, i)), fy(at(6 + k * 3, i)), at(7 + k * 3, i)]);
    // Around each visible wrist, a square sized to the person.
    const r = 0.22 * Math.max(x1 - x0, (y1 - y0) / 2);
    let hand: number | null = null;
    for (const k of [9, 10]) {
      if (at(7 + k * 3, i) < 0.3) continue;
      const x = at(5 + k * 3, i), y = at(6 + k * 3, i);
      if (x < box.x || y < box.y || x > box.x + box.w || y > box.y + box.h) continue;   // guessed outside the picture
      hand = Math.max(hand ?? 0, previous ? changedShare(grey, previous, x - r, y - r, x + r, y + r) : 0);
    }
    const x = Math.max(0, fx(x0)), y = Math.max(0, fy(y0));
    return {
      x, y, w: Math.min(1, fx(x1)) - x, h: Math.min(1, fy(y1)) - y, score: at(4, i), keypoints,
      handMotion: hand, bodyMotion: previous ? changedShare(grey, previous, x0, y0, x1, y1) : 0
    };
  }).filter((d) => d.w > 0 && d.h > 0);
}
