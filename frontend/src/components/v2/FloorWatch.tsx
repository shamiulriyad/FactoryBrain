"use client";

import Image from "next/image";
import { useCallback, useEffect, useRef, useState, type RefObject } from "react";
import { Pause, Play } from "lucide-react";
import { cn } from "@/lib/cn";
import { Corners, Tag } from "./ui";

// The footage and what the monitoring room's Video test found in it. floor.json
// is the recorded output of that model and its rules (lib/floorVision) on this
// clip, so the homepage doesn't have to load the 12 MB detector.
const VIDEO = "/v2/floor.mp4";
const DATA = "/v2/floor.json";
const POSTER = "/v2/floor-poster.webp";
/** Video seconds between two readings in floor.json. */
const STEP = 0.2;
/** The moment the poster shows, in video seconds. */
const POSTER_AT = 6;
/** Longest gap (in steps) a briefly hidden person's box is carried across. */
const BRIDGE = 5;

/** [state, x, y, w, h, then x,y of both shoulders, elbows and wrists (-1 = not seen)] in thousandths; 0 = not seen. */
type Row = number[] | 0;
type Track = { id: number; from: number; frames: Row[] };
type Found = "seen" | "left" | "WORKING" | "WALKING" | "NO_WORK_MOVEMENT";
type Data = { count: number; people: Track[]; signals: [at: number, person: number, what: Found, why: string][] };

const WORKING = 1;
const STILL = 3;
/** Shoulder to shoulder, then each arm down to its wrist. */
const BONES = [[0, 1], [0, 2], [2, 4], [1, 3], [3, 5]];

const SAYS: Record<Found, string> = {
  seen: "came into view",
  left: "left the view",
  WORKING: "working",
  WALKING: "walking",
  NO_WORK_MOVEMENT: "no work movement",
};
const WHY: Record<string, string> = { hands: "Hands are moving", steady: "Head bent over the seam" };

/** A person's row at a (fractional) step: between two readings, and across short gaps. */
function rowAt(track: Track, step: number): number[] | null {
  const pos = step - track.from;
  const i = Math.floor(pos);
  if (i < 0 || i >= track.frames.length) return null;
  let a = i;
  while (a > 0 && !track.frames[a] && i - a < BRIDGE) a--;
  const from = track.frames[a];
  if (!from) return null;
  let b = i + 1;
  while (b < track.frames.length && !track.frames[b]) b++;
  if (b >= track.frames.length) return from;
  const to = track.frames[b] as number[];
  if (b - a > BRIDGE) return a === i ? from : null;
  const f = (pos - a) / (b - a);
  return from.map((v, k) => (k === 0 || v < 0 || to[k] === undefined || to[k] < 0 ? v : v + (to[k] - v) * f));
}

/** The factory floor in grayscale; whoever the camera reads as working is shown in colour. */
export function FloorWatch() {
  const frame = useRef<HTMLDivElement>(null);
  const base = useRef<HTMLVideoElement>(null);
  const colour = useRef<HTMLVideoElement>(null);
  const lens = useRef<HTMLDivElement>(null);
  const bones = useRef<SVGPathElement>(null);
  const joints = useRef<SVGPathElement>(null);
  const boxes = useRef(new Map<number, HTMLDivElement>());
  /** How far each person's colour has opened, 0 to 1. */
  const opened = useRef(new Map<number, number>());
  const started = useRef(false);

  const [data, setData] = useState<Data | null>(null);
  const [near, setNear] = useState(false);
  const [inView, setInView] = useState(false);
  const [wanted, setWanted] = useState(false);
  const [step, setStep] = useState(POSTER_AT / STEP);

  // Load a little before it scrolls into view; play only while it is visible.
  useEffect(() => {
    const el = frame.current;
    if (!el) return;
    setWanted(!window.matchMedia("(prefers-reduced-motion: reduce)").matches);
    const load = new IntersectionObserver(
      ([e]) => {
        if (e.isIntersecting) {
          setNear(true);
          load.disconnect();
        }
      },
      { rootMargin: "500px 0px" },
    );
    const view = new IntersectionObserver(([e]) => setInView(e.isIntersecting), { threshold: 0.2 });
    load.observe(el);
    view.observe(el);
    return () => {
      load.disconnect();
      view.disconnect();
    };
  }, []);

  useEffect(() => {
    if (!near) return;
    const stop = new AbortController();
    fetch(DATA, { signal: stop.signal })
      .then((r) => (r.ok ? r.json() : null))
      .then((d: Data | null) => {
        if (d) setData(d);
      })
      .catch(() => {}); // without it the footage simply plays
    return () => stop.abort();
  }, [near]);

  const paint = useCallback((d: Data, t: number, dt: number) => {
    const at = Math.min(d.count - 1, t / STEP);
    const cut: string[] = [];
    let lines = "";
    let dots = "";
    for (const p of d.people) {
      const el = boxes.current.get(p.id);
      if (!el) continue;
      const row = rowAt(p, at);
      if (!row) {
        el.style.opacity = "0";
        opened.current.set(p.id, 0);
        continue;
      }
      const [state, x, y, w, h] = row.map((v, k) => (k > 0 && k < 5 ? v / 10 : v));
      el.style.opacity = "1";
      el.dataset.state = String(state);
      el.style.left = `${x}%`;
      el.style.top = `${y}%`;
      el.style.width = `${w}%`;
      el.style.height = `${h}%`;
      const o = state === WORKING ? Math.min(1, (opened.current.get(p.id) ?? 0) + dt / 0.45) : 0;
      opened.current.set(p.id, o);
      if (state !== WORKING) continue;
      // Colour opens from the top of the box downwards.
      const b = y + h * (1 - (1 - o) ** 3);
      cut.push(`0% 0%,${x}% ${y}%,${x + w}% ${y}%,${x + w}% ${b}%,${x}% ${b}%,${x}% ${y}%`);
      const joint = (j: number) => ((row[5 + j * 2] ?? -1) < 0 ? null : `${row[5 + j * 2].toFixed(1)} ${row[6 + j * 2].toFixed(1)}`);
      for (const [i, j] of BONES) {
        const m = joint(i);
        const n = joint(j);
        if (m && n) lines += `M${m}L${n}`;
      }
      for (let j = 0; j < 6; j++) {
        const m = joint(j);
        if (m) dots += `M${m}h0.01`;
      }
    }
    if (lens.current) lens.current.style.clipPath = cut.length ? `polygon(${cut.join(",")},0% 0%)` : "inset(100%)";
    bones.current?.setAttribute("d", lines);
    joints.current?.setAttribute("d", dots);
    setStep(Math.floor(at + 1e-6));
  }, []);

  // A still picture until the video runs (and for good when motion is reduced).
  useEffect(() => {
    if (data && !started.current) paint(data, POSTER_AT, 1);
  }, [data, paint]);

  const playing = wanted && inView && near;
  useEffect(() => {
    const a = base.current;
    const b = colour.current;
    if (!a || !b || !playing) return;
    a.play().catch(() => {});
    b.play().catch(() => {});
    let last = performance.now();
    let raf = 0;
    const tick = (now: number) => {
      const dt = Math.min(0.1, (now - last) / 1000);
      last = now;
      if (a.readyState >= 2 && !a.paused) {
        if (!started.current) {
          started.current = true;
          a.style.opacity = b.style.opacity = "1";
        }
        if (Math.abs(a.currentTime - b.currentTime) > 0.08 && !b.seeking) b.currentTime = a.currentTime;
        if (data) paint(data, a.currentTime, dt);
      }
      raf = requestAnimationFrame(tick);
    };
    raf = requestAnimationFrame(tick);
    return () => {
      cancelAnimationFrame(raf);
      a.pause();
      b.pause();
    };
  }, [playing, data, paint]);

  const states = data ? data.people.flatMap((p) => rowAt(p, step)?.[0] ?? []) : [];
  const feed = data ? data.signals.filter((s) => s[0] <= step * STEP + 1e-6).reverse() : [];
  const two = (v: number) => (data ? String(v).padStart(2, "0") : "--");

  // The videos stay hidden until they run: their first frame is not the moment the poster and boxes show.
  const media = (ref: RefObject<HTMLVideoElement>) => (
    <>
      <Image src={POSTER} alt="" fill sizes="(min-width: 1024px) 70vw, 135vw" className="object-cover" />
      <video ref={ref} className="absolute inset-0 h-full w-full object-cover" src={near ? VIDEO : undefined} style={{ opacity: 0 }} muted loop playsInline preload={wanted ? "auto" : "none"} aria-hidden tabIndex={-1} />
    </>
  );

  return (
    <div className="relative border border-site-fg/10 lg:grid lg:grid-cols-[minmax(0,1fr)_19rem] xl:grid-cols-[minmax(0,1fr)_22rem]">
      <Corners />
      <div ref={frame} className="relative aspect-[4/3] overflow-hidden bg-black sm:aspect-video" data-testid="floor-watch">
        {/* The stage keeps the footage's shape; phones crop its empty right side. */}
        <div
          role="img"
          aria-label="Sewing floor footage. Each person has a numbered box, and the people read as working are shown in colour."
          className="absolute inset-y-0 left-0 aspect-video h-full"
        >
          <div className="v2-gray absolute inset-0">{media(base)}</div>
          <div ref={lens} className="absolute inset-0" style={{ clipPath: "inset(100%)" }}>
            {media(colour)}
          </div>
          <svg aria-hidden viewBox="0 0 1000 1000" preserveAspectRatio="none" className="absolute inset-0 h-full w-full" fill="none" stroke="rgb(var(--v2-lime))">
            <path ref={bones} strokeWidth="1.25" strokeOpacity="0.85" vectorEffect="non-scaling-stroke" />
            <path ref={joints} strokeWidth="5" strokeLinecap="square" vectorEffect="non-scaling-stroke" />
          </svg>
          {data?.people.map((p) => (
            <div
              key={p.id}
              aria-hidden
              ref={(el) => {
                if (el) boxes.current.set(p.id, el);
                else boxes.current.delete(p.id);
              }}
              className="group absolute border border-white/35 opacity-0 transition-[border-color,opacity] duration-300 data-[state='1']:border-[rgb(var(--v2-lime))]"
            >
              <span className="v2-mono absolute left-0 top-0 whitespace-nowrap bg-black/60 px-1 py-px text-[0.5rem] text-white/75 transition-colors duration-300 group-data-[state='1']:bg-[rgb(var(--v2-lime))] group-data-[state='1']:text-[rgb(var(--v2-ink))] sm:text-[0.58rem]">
                {String(p.id).padStart(2, "0")}
                <span className="hidden group-data-[state='1']:sm:inline"> · Working</span>
              </span>
            </div>
          ))}
        </div>
        <div aria-hidden className="pointer-events-none absolute inset-x-0 bottom-0 h-24 bg-gradient-to-t from-black/70 to-transparent" />
        <Tag className="absolute right-3 top-3 hidden sm:inline-flex">L01 · Floor camera</Tag>
        <div className="absolute inset-x-3 bottom-3 flex items-end justify-between gap-3">
          <p className="v2-mono text-[0.55rem] text-white/75">Sample footage · recorded result</p>
          <button
            type="button"
            onClick={() => setWanted((v) => !v)}
            aria-label={wanted ? "Pause the footage" : "Play the footage"}
            className="flex size-11 shrink-0 items-center justify-center border border-white/25 bg-black/50 text-white transition-colors hover:border-[rgb(var(--v2-lime))] hover:text-[rgb(var(--v2-lime))]"
          >
            {wanted ? <Pause size={14} aria-hidden /> : <Play size={14} aria-hidden />}
          </button>
        </div>
      </div>

      <div className="flex min-w-0 flex-col border-t border-site-fg/10 lg:border-l lg:border-t-0">
        <dl className="grid grid-cols-3 border-b border-site-fg/10">
          {[
            { label: "In view", value: states.length },
            { label: "Working", value: states.filter((s) => s === WORKING).length, lime: true },
            { label: "No movement", value: states.filter((s) => s === STILL).length },
          ].map((s, i) => (
            <div key={s.label} className={cn("flex flex-col justify-between gap-2 px-4 py-4", i > 0 && "border-l border-site-fg/10")}>
              <dt className="v2-mono text-[0.52rem] leading-snug text-site-fg/55">{s.label}</dt>
              <dd className={cn("text-[2rem] font-light tabular-nums leading-none tracking-[-0.03em]", s.lime && "v2-lime")}>{two(s.value)}</dd>
            </div>
          ))}
        </dl>
        <p className="v2-mono flex items-center justify-between gap-3 px-4 pb-3 pt-4 text-[0.55rem] text-site-fg/55">
          <span>Signals to the monitoring room</span>
          <span className="shrink-0 tabular-nums">{(step * STEP).toFixed(1)} s</span>
        </p>
        {/* Out of the flow, so a longer list never stretches the footage. */}
        <div className="relative h-56 overflow-hidden lg:h-auto lg:flex-1">
          <ol className="absolute inset-x-0 top-0 px-4">
            {feed.map(([at, id, what, why]) => (
              <li key={`${at}-${id}-${what}`} className="v2-row-in flex items-start gap-3 border-t border-site-fg/10 py-2.5">
                <span aria-hidden className={cn("mt-[0.4rem] size-1.5 shrink-0", what === "WORKING" ? "bg-[rgb(var(--v2-lime))]" : "bg-site-fg/30")} />
                <span className="min-w-0 flex-1 text-[0.82rem] leading-snug">
                  <span className={what === "WORKING" ? "text-site-fg" : "text-site-fg/60"}>
                    Person {id} {SAYS[what]}
                  </span>
                  {WHY[why] && <span className="block text-[0.72rem] text-site-fg/50">{WHY[why]}</span>}
                </span>
                <span className="v2-mono shrink-0 pt-0.5 text-[0.55rem] tabular-nums text-site-fg/50">{at.toFixed(1)} s</span>
              </li>
            ))}
          </ol>
          <div aria-hidden className="pointer-events-none absolute inset-x-0 bottom-0 h-16 bg-gradient-to-t from-site-bg to-transparent" />
        </div>
      </div>
    </div>
  );
}
