/** One accelerometer sample: seconds and m/s² per axis (gravity may be included; it is removed). */
export type MotionSample = { t: number; x: number; y: number; z: number };

export const MIN_SAMPLES = 20;

/**
 * Vibration velocity (RMS, mm/s) over a window of samples: each axis loses its
 * mean (gravity and sensor offset), is integrated to velocity, loses the slow
 * drift that integration adds, and the three axes are combined. Null when the
 * window is too short to say anything.
 */
export function vibrationMmS(samples: readonly MotionSample[]): number | null {
  const n = samples.length;
  if (n < MIN_SAMPLES) return null;
  const span = samples[n - 1].t - samples[0].t;
  if (!(span > 0.5)) return null;
  let sum = 0;
  for (const axis of ["x", "y", "z"] as const) {
    let mean = 0;
    for (let i = 1; i < n; i++) mean += ((samples[i][axis] + samples[i - 1][axis]) / 2) * (samples[i].t - samples[i - 1].t);
    mean /= span;
    const v = [0];
    for (let i = 1; i < n; i++) v.push(v[i - 1] + ((samples[i][axis] + samples[i - 1][axis]) / 2 - mean) * (samples[i].t - samples[i - 1].t));
    const [a, b] = line(samples.map((s) => s.t), v);
    for (let i = 0; i < n; i++) sum += (v[i] - a - b * samples[i].t) ** 2;
  }
  return Math.sqrt(sum / n) * 1000;
}

/** Least-squares line through (t, v): intercept and slope. */
function line(t: number[], v: number[]): [number, number] {
  const n = t.length;
  const mt = t.reduce((s, x) => s + x, 0) / n;
  const mv = v.reduce((s, x) => s + x, 0) / n;
  let up = 0;
  let down = 0;
  for (let i = 0; i < n; i++) {
    up += (t[i] - mt) * (v[i] - mv);
    down += (t[i] - mt) ** 2;
  }
  const b = down > 0 ? up / down : 0;
  return [mv - b * mt, b];
}
