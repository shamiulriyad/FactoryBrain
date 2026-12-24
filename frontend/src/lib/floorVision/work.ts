// Video test: from per-frame pose detections to tracked people, a work state
// per person, and signals. Pure (no browser APIs), so the same rules run in
// the page and in scripts/test-floor-vision.mjs. All times are VIDEO seconds,
// so results don't depend on how fast this computer plays the video.
//
// The state is a rule on what is visible, not a trained "is working" model:
//   working (hands)  — the area around the hands keeps changing;
//   working (steady) — little movement, but the head is bent down over the
//                      work and the hands are in view: sewing a seam looks
//                      like this, so "not moving" alone must not mean idle;
//   no movement      — neither, for idleSeconds: worth a look in person;
//   walking          — the upper body travels across the picture;
//   unclear          — too far away, hands hidden, or just appeared.
// Tracks are temporary numbers, never identities.

export type Keypoint = [x: number, y: number, score: number];
/** One person in one frame. Coordinates are fractions of the frame; keypoints in COCO order. */
export type Detection = {
  x: number; y: number; w: number; h: number;
  score: number;
  keypoints: Keypoint[];
  /** Share of changed pixels since the previous analysed frame (0–1): around the visible hands (null = no hand visible) and in the whole box. */
  handMotion: number | null;
  bodyMotion: number;
};

export type WorkState = "WORKING" | "NO_WORK_MOVEMENT" | "WALKING" | "UNCLEAR";
export type Why = "hands" | "steady" | "still" | "walking" | "new" | "far" | "hidden" | "settling";

export type Person = {
  id: number;
  box: Detection;
  /** Seen in the latest frame (false: briefly hidden, kept for a moment). */
  visible: boolean;
  state: WorkState;
  why: Why;
  /** Video seconds the person has gone without work movement. */
  stillFor: number;
  seconds: Record<WorkState, number>;
  firstAt: number;
};

export type Signal = {
  seq: number;
  kind: "PERSON_DETECTED" | "PERSON_LOST" | "WORK_STATE";
  personId: number;
  state?: Exclude<WorkState, "UNCLEAR">;
  previousState?: Exclude<WorkState, "UNCLEAR">;
  why?: Why;
  confidence: number;
  at: number;
};

export const RULES = {
  matchIou: 0.3,
  /** A new person needs a clearer detection than one already followed. */
  newScore: 0.45,
  confirmHits: 3,
  lostAfter: 2.5,
  window: 2,
  minHistory: 1.2,
  handMoving: 0.1,
  bodyMoving: 0.12,
  movingShare: 0.4,
  /** People shorter than this share of the picture are too small to judge. */
  minHeight: 0.22,
  keypoint: 0.3,
  /** Head bent: nose this far below the ears, and at most this far above the shoulders (both in shoulder widths). */
  bentNoseBelowEars: 0.28,
  bentNoseAboveShoulders: 0.2,
  /** A bent head without any movement counts as steady work only this long. */
  steadyMax: 20,
  walkDistance: 0.35,
  stateHold: 0.6
} as const;

type Sample = { t: number; moving: boolean; hands: boolean; bent: boolean; ux: number; uy: number };
type Track = {
  id: number; det: Detection; hits: number; confirmed: boolean; firstAt: number; lastAt: number; stillSince: number | null;
  samples: Sample[]; state: WorkState; why: Why; pending: { state: WorkState; since: number } | null;
  reported: Exclude<WorkState, "UNCLEAR"> | null; seconds: Record<WorkState, number>;
};

export function iou(a: Detection, b: Detection): number {
  const w = Math.min(a.x + a.w, b.x + b.w) - Math.max(a.x, b.x);
  const h = Math.min(a.y + a.h, b.y + b.h) - Math.max(a.y, b.y);
  if (w <= 0 || h <= 0) return 0;
  return (w * h) / (a.w * a.h + b.w * b.h - w * h);
}

/** Head bent down over the work, from nose, ears and shoulders. `aspect` = frame width / height. */
export function headBent(d: Detection, aspect: number): boolean {
  const k = d.keypoints, ok = (i: number) => k[i] && k[i][2] >= RULES.keypoint;
  const ears = [3, 4].filter(ok).map((i) => k[i][1]);
  if (!ok(0) || ears.length === 0 || !ok(5) || !ok(6)) return false;
  // In units of frame height, so x and y compare.
  const shoulders = Math.max(Math.abs(k[5][0] - k[6][0]) * aspect, 0.35 * d.w * aspect);
  if (shoulders <= 0) return false;
  const ear = ears.reduce((a, b) => a + b, 0) / ears.length;
  const below = (k[0][1] - ear) / shoulders;
  const above = ((k[5][1] + k[6][1]) / 2 - k[0][1]) / shoulders;
  return below >= RULES.bentNoseBelowEars && above <= RULES.bentNoseAboveShoulders;
}

function upperBody(d: Detection): [number, number] {
  const pts = [5, 6].map((i) => d.keypoints[i]).filter((p) => p && p[2] >= RULES.keypoint);
  if (pts.length === 2) return [(pts[0][0] + pts[1][0]) / 2, (pts[0][1] + pts[1][1]) / 2];
  return [d.x + d.w / 2, d.y + d.h * 0.3];
}

const mean = (v: number[]) => v.reduce((a, b) => a + b, 0) / v.length;

export class FloorTracker {
  private tracks: Track[] = [];
  private nextId = 1;
  private seq = 0;
  private lastT: number | null = null;

  private readonly aspect: number;
  private readonly idleSeconds: number;

  constructor(aspect: number, idleSeconds = 5) {
    this.aspect = aspect;
    this.idleSeconds = idleSeconds;
  }

  /** Feeds one analysed frame (t = video seconds, increasing) and returns the signals it raised. */
  update(detections: Detection[], t: number): Signal[] {
    const signals: Signal[] = [];
    const dt = this.lastT === null ? 0 : Math.min(1, Math.max(0, t - this.lastT));
    this.lastT = t;

    // Greedy matching, best overlap first.
    const pairs: [number, Track, number][] = [];
    for (const tr of this.tracks)
      detections.forEach((d, i) => { const o = iou(tr.det, d); if (o >= RULES.matchIou) pairs.push([o, tr, i]); });
    pairs.sort((a, b) => b[0] - a[0]);
    const usedT = new Set<Track>(), usedD = new Set<number>();
    for (const [, tr, i] of pairs) {
      if (usedT.has(tr) || usedD.has(i)) continue;
      usedT.add(tr); usedD.add(i);
      tr.det = detections[i]; tr.hits++; tr.lastAt = t;
    }
    detections.forEach((d, i) => {
      if (usedD.has(i) || d.score < RULES.newScore) return;
      const tr: Track = {
        id: 0, det: d, hits: 1, confirmed: false, firstAt: t, lastAt: t, stillSince: null, samples: [], state: "UNCLEAR", why: "new", pending: null, reported: null,
        seconds: { WORKING: 0, NO_WORK_MOVEMENT: 0, WALKING: 0, UNCLEAR: 0 }
      };
      this.tracks.push(tr); usedT.add(tr);
    });

    const keep: Track[] = [];
    for (const tr of this.tracks) {
      if (!usedT.has(tr)) {
        if (t - tr.lastAt <= (tr.confirmed ? RULES.lostAfter : 0.6)) keep.push(tr);
        else if (tr.confirmed) signals.push(this.signal("PERSON_LOST", tr, t, tr.det.score));
        continue;
      }
      keep.push(tr);
      if (!tr.confirmed && tr.hits >= RULES.confirmHits) {
        tr.confirmed = true;
        tr.id = this.nextId++;
        signals.push(this.signal("PERSON_DETECTED", tr, t, tr.det.score));
      }
      this.sample(tr, t);
      const { state, why, confidence } = this.judge(tr, t);
      this.settle(tr, state, why, t);
      if (!tr.confirmed) continue;
      tr.seconds[tr.state] += dt;
      if (tr.state !== "UNCLEAR" && tr.state !== tr.reported) {
        signals.push({ ...this.signal("WORK_STATE", tr, t, confidence), state: tr.state, why: tr.why, ...(tr.reported ? { previousState: tr.reported } : {}) });
        tr.reported = tr.state;
      }
    }
    this.tracks = keep;
    return signals;
  }

  people(): Person[] {
    const t = this.lastT ?? 0;
    return this.tracks.filter((x) => x.confirmed).sort((a, b) => a.id - b.id).map((x) => ({
      id: x.id, box: x.det, visible: x.lastAt === t, state: x.state, why: x.why, stillFor: x.stillSince === null ? 0 : t - x.stillSince,
      seconds: { ...x.seconds }, firstAt: x.firstAt
    }));
  }

  private signal(kind: Signal["kind"], tr: Track, t: number, confidence: number): Signal {
    return { seq: ++this.seq, kind, personId: tr.id, confidence: Math.round(Math.min(1, Math.max(0, confidence)) * 100) / 100, at: t };
  }

  private sample(tr: Track, t: number) {
    const d = tr.det;
    const moving = d.handMotion !== null ? d.handMotion >= RULES.handMoving : d.bodyMotion >= RULES.bodyMoving;
    const [ux, uy] = upperBody(d);
    tr.samples.push({ t, moving, hands: d.handMotion !== null, bent: headBent(d, this.aspect), ux, uy });
    while (tr.samples.length > 1 && t - tr.samples[0].t > RULES.window) tr.samples.shift();
  }

  private judge(tr: Track, t: number): { state: WorkState; why: Why; confidence: number } {
    const s = tr.samples;
    if (tr.det.h < RULES.minHeight) { tr.stillSince = null; return { state: "UNCLEAR", why: "far", confidence: 0 }; }
    if (t - tr.firstAt < RULES.minHistory || s.length < 3) return { state: "UNCLEAR", why: "new", confidence: 0 };

    // Walking: the upper body travels steadily. Halfway through the window it must be about halfway there;
    // a pose that jumps (someone passing in front, leaning over) is not walking.
    const n = Math.max(1, Math.floor(s.length / 3)), m = Math.floor((s.length - n) / 2);
    const at = (p: Sample[]) => [mean(p.map((x) => x.ux)) * this.aspect, mean(p.map((x) => x.uy))];
    const a = at(s.slice(0, n)), mid = at(s.slice(m, m + n)), b = at(s.slice(-n));
    const dx = b[0] - a[0], dy = b[1] - a[1], dist = Math.hypot(dx, dy);
    const halfway = dist > 0 ? ((mid[0] - a[0]) * dx + (mid[1] - a[1]) * dy) / (dist * dist) : 0;
    if (dist >= RULES.walkDistance * tr.det.h && halfway > 0.25 && halfway < 0.75) { tr.stillSince = null; return { state: "WALKING", why: "walking", confidence: tr.det.score }; }

    const share = s.filter((x) => x.moving).length / s.length;
    if (share >= RULES.movingShare) { tr.stillSince = null; return { state: "WORKING", why: "hands", confidence: share }; }

    tr.stillSince ??= s[0].t;
    const still = t - tr.stillSince;
    const hands = s.filter((x) => x.hands).length / s.length, bent = s.filter((x) => x.bent).length / s.length;
    if (hands >= 0.5 && bent >= 0.5 && still < RULES.steadyMax) return { state: "WORKING", why: "steady", confidence: bent };
    if (hands < 0.5) return { state: "UNCLEAR", why: "hidden", confidence: 0 };
    if (still >= this.idleSeconds) return { state: "NO_WORK_MOVEMENT", why: "still", confidence: 1 - share };
    // Not still for long enough yet: keep what was known.
    return { state: tr.state === "NO_WORK_MOVEMENT" || tr.state === "WALKING" ? "UNCLEAR" : tr.state, why: "settling", confidence: 1 - share };
  }

  /** A new state must hold for a moment before it replaces the old one. */
  private settle(tr: Track, state: WorkState, why: Why, t: number) {
    if (state === tr.state) { tr.why = why; tr.pending = null; return; }
    if (tr.pending?.state !== state) tr.pending = { state, since: t };
    if (t - tr.pending.since >= RULES.stateHold) { tr.state = state; tr.why = why; tr.pending = null; }
  }
}
