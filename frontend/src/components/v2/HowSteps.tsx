"use client";

import { useEffect, useRef, useState, type CSSProperties } from "react";
import { Pause, Play } from "lucide-react";
import { cn } from "@/lib/cn";
import { Corners } from "./ui";

const STEPS = [
  {
    title: "Sense",
    body: "Cameras, machine sensors, card readers, hourly output and documents tell the brain what is happening on the floor right now.",
    card: {
      head: "Line 4 · sewing floor 2",
      rows: [
        ["Output, 10:00", "92 / 120 pcs"],
        ["Machines", "15 running · 1 stopped"],
        ["Operators", "18 checked in"],
        ["Order", "PO-2231 · ex-factory 28 Dec"],
      ],
    },
  },
  {
    title: "Think",
    body: "Production analysis compares output with the plan, finds the bottleneck and checks the order's ship date, while the shift is still running.",
    card: {
      head: "Analysis · line 4",
      rows: [
        ["Below plan", "2 hours in a row"],
        ["Bottleneck", "Collar attach"],
        ["Order at risk", "PO-2231"],
        ["Agent", "Line Efficiency"],
      ],
    },
  },
  {
    title: "Act",
    body: "The supervisor is alerted, the agent proposes a fix with its risk, and the factory manager approves it. The decision is written to the audit log.",
    card: null,
  },
] as const;

const BRIEF = [
  { k: "Answer", v: "Collar attach on line 4 is one skilled operator short." },
  { k: "Evidence", v: "92 / 120 pcs for two hours, machine 10 stopped 14 min, 3 absences." },
  { k: "Proposal", v: "Move one operator from line 6. Risk: medium." },
  { k: "Decision", v: "Approved by the factory manager at 10:08. Logged." },
];

/** Delay helper for the staggered animations. */
const delay = (ms: number): CSSProperties => ({ animationDelay: `${ms}ms` });

/** A floor plan: eight lines of sixteen machines, with work moving along each line. */
function FloorPlan({ step }: { step: number }) {
  return (
    <svg viewBox="0 0 480 300" preserveAspectRatio="xMidYMid slice" className="absolute inset-0 h-full w-full" aria-hidden>
      <rect width="480" height="300" fill="rgb(var(--site-bg))" />
      {Array.from({ length: 9 }, (_, i) => (
        <line key={`v${i}`} x1={i * 60} y1="0" x2={i * 60} y2="300" stroke="rgb(var(--site-fg))" strokeOpacity="0.05" />
      ))}
      {Array.from({ length: 8 }, (_, l) => {
        const hot = l === 3;
        return (
          <g key={l} transform={`translate(28 ${26 + l * 33})`} opacity={step === 1 && !hot ? 0.45 : 1} style={{ transition: "opacity 0.6s" }}>
            <text x="0" y="9" fontSize="8" fill={hot ? "rgb(var(--site-accent))" : "rgb(var(--site-fg))"} fillOpacity={hot ? 1 : "calc(0.35 * var(--site-text-boost))"} fontFamily="var(--font-plex-mono), monospace">
              L{l + 1}
            </text>
            {Array.from({ length: 16 }, (_, m) => {
              const stopped = hot && m === 9 && step === 0;
              const bottleneck = hot && (m === 6 || m === 7) && step >= 1;
              return (
                <rect
                  key={m}
                  x={24 + m * 25}
                  y="0"
                  width="16"
                  height="11"
                  fill={stopped ? "#F87171" : bottleneck ? "#CFDC5A" : "rgb(var(--site-fg))"}
                  fillOpacity={stopped || bottleneck ? 1 : hot ? 0.55 : 0.16}
                  className={stopped || bottleneck ? "v2-pulse" : undefined}
                />
              );
            })}
            {/* Work in progress travelling down the line. On line 4 it piles up at the trouble spot. */}
            {[0, 1].map((d) => {
              const end = hot ? (step === 0 ? 24 + 9 * 25 - 6 : 24 + 6 * 25 - 6 - d * 6) : 24 + 16 * 25;
              return (
                <circle
                  key={d}
                  cx="24"
                  cy="5.5"
                  r="2.2"
                  fill={hot ? "var(--chart-1)" : "rgb(var(--site-fg))"}
                  fillOpacity={hot ? 0.95 : 0.55}
                  className="v2-travel"
                  style={{ "--to": `${end - 24}px`, animationDuration: `${hot ? 3.2 : 5 + ((l * 7) % 5)}s`, animationDelay: `${-((l * 1.3 + d * 2.6) % 5)}s` } as CSSProperties}
                />
              );
            })}
          </g>
        );
      })}
      <rect x="44" y="119" width="406" height="21" fill="none" stroke="var(--chart-1)" strokeWidth="1" pathLength="100" strokeDasharray="100" className="v2-draw" />
      {/* Sense: the cameras sweep the floor. */}
      {step === 0 && <rect x="0" y="0" width="1.5" height="300" fill="var(--chart-1)" fillOpacity="0.55" className="v2-sweep" />}
    </svg>
  );
}

/** The card over the floor plan, for Sense and Think. */
function FloorCard({ step }: { step: 0 | 1 }) {
  const card = STEPS[step].card;
  return (
    <div className="v2-card-in absolute right-3 top-3 w-[min(17rem,62%)] border border-site-fg/10 bg-site-bg/95 p-3 text-site-fg shadow-2xl sm:right-6 sm:top-6 sm:p-4" style={delay(380)}>
      <Corners />
      <p className="v2-mono text-[0.55rem] text-site-fg/50 sm:text-[0.58rem]">{card.head}</p>
      <p className="v2-mono v2-bg-lime mt-2 inline-block px-1.5 py-0.5 text-[0.55rem]">• {STEPS[step].title}</p>
      <dl className="mt-3 space-y-1.5 text-[0.68rem] sm:text-[0.75rem]">
        {card.rows.map(([k, v], i) => (
          <div key={k} className="v2-row-in flex justify-between gap-4 border-b border-site-fg/5 pb-1.5" style={delay(560 + i * 130)}>
            <dt className="text-site-fg/50">{k}</dt>
            <dd className="text-right">{v}</dd>
          </div>
        ))}
      </dl>
    </div>
  );
}

/** Act: the proposal comes back in four parts, like every decision in BunonBrain. */
function BriefPanel() {
  return (
    <div className="v2-wipe-down absolute inset-3 flex flex-col border border-site-fg/10 bg-site-alt p-3 text-site-fg sm:inset-x-[12%] sm:inset-y-5 sm:p-4">
      <Corners />
      <div className="v2-row-in flex items-center justify-between" style={delay(450)}>
        <p className="v2-mono text-[0.55rem] text-site-fg/60">BunonBrain · proposal</p>
        <p className="v2-mono border border-site-fg/20 px-1.5 py-0.5 text-[0.5rem] text-site-fg/70">• Sample</p>
      </div>
      <p className="v2-row-in mt-2 border-b border-site-fg/10 pb-2 text-[0.8rem] sm:text-[0.95rem]" style={delay(600)}>
        Why is line 4 behind plan?
      </p>
      <ol className="mt-1 flex-1 divide-y divide-site-fg/10 overflow-hidden">
        {BRIEF.map((r, i) => (
          <li key={r.k} className="v2-row-in flex gap-2.5 py-1.5 sm:py-2" style={delay(800 + i * 260)}>
            <span className="v2-mono v2-bg-lime mt-0.5 inline-flex h-4 w-5 shrink-0 items-center justify-center text-[0.5rem]">{String(i + 1).padStart(2, "0")}</span>
            <span className="min-w-0">
              <span className="v2-mono block text-[0.5rem] text-site-fg/45">{r.k}</span>
              <span className="block text-[0.66rem] leading-snug text-site-fg/85 sm:text-[0.72rem]">{r.v}</span>
            </span>
          </li>
        ))}
      </ol>
    </div>
  );
}

export function HowSteps() {
  const [active, setActive] = useState(0);
  /** The step the figure shows; it follows `active` after a short fade. */
  const [shown, setShown] = useState(0);
  const [playing, setPlaying] = useState(true);
  const [inView, setInView] = useState(false);
  /** The figure first plays when the section is first seen, not at page load. */
  const [seen, setSeen] = useState(false);
  const root = useRef<HTMLDivElement>(null);

  // Only run while the section is on screen.
  useEffect(() => {
    const el = root.current;
    if (!el) return;
    const io = new IntersectionObserver(
      ([e]) => {
        setInView(e.isIntersecting);
        if (e.isIntersecting) setSeen(true);
      },
      { threshold: 0.35 },
    );
    io.observe(el);
    return () => io.disconnect();
  }, []);

  // Fade the old figure, then bring in the new one.
  useEffect(() => {
    if (active === shown) return;
    const reduce = window.matchMedia("(prefers-reduced-motion: reduce)").matches;
    const t = window.setTimeout(() => setShown(active), reduce ? 0 : 260);
    return () => window.clearTimeout(t);
  }, [active, shown]);

  const running = playing && inView;
  const next = () => setActive((a) => (a + 1) % STEPS.length);

  return (
    <div ref={root} className="mt-16 grid items-start gap-12 lg:grid-cols-[minmax(0,0.85fr)_minmax(0,1.15fr)] lg:gap-20">
      <div>
        <ol className="space-y-2">
          {STEPS.map((s, i) => {
            const on = i === active;
            return (
              <li key={s.title}>
                <button type="button" onClick={() => setActive(i)} aria-pressed={on} className="w-full py-4 text-left">
                  <span className="flex items-center gap-5">
                    <span className={cn("v2-mono inline-flex h-5 w-6 items-center justify-center text-[0.6rem] transition-colors", on ? "v2-bg-lime" : "text-black/40")}>
                      {String(i + 1).padStart(2, "0")}
                    </span>
                    <span className={cn("text-[1.5rem] font-light tracking-[-0.01em] transition-colors", on ? "text-black" : "text-black/40")}>{s.title}</span>
                  </span>
                </button>
                {on && (
                  <div className="pb-4 pl-11">
                    <p key={active} className="v2-row-in max-w-[26rem] text-[0.92rem] leading-relaxed text-black/60">
                      {s.body}
                    </p>
                    {/* The bar moves the steps on: when it fills, the next step starts. */}
                    <div className="mt-5 h-px max-w-[26rem] bg-black/10">
                      <div
                        key={active}
                        className="v2-progress h-px bg-black"
                        style={{ animationPlayState: running ? "running" : "paused" }}
                        onAnimationEnd={next}
                      />
                    </div>
                  </div>
                )}
              </li>
            );
          })}
        </ol>
        <button
          type="button"
          onClick={() => setPlaying((p) => !p)}
          className="v2-mono ml-11 mt-2 inline-flex min-h-9 items-center gap-2 text-[0.58rem] text-black/50 hover:text-black"
        >
          {playing ? <Pause size={11} aria-hidden /> : <Play size={11} aria-hidden />}
          {playing ? "Pause" : "Play"}
        </button>
      </div>

      <figure>
        <div className="relative aspect-[4/3] overflow-hidden border border-black/10 bg-site-bg sm:aspect-[480/300]">
          <div
            className={cn("absolute inset-0 transition-[opacity,filter] duration-300", active !== shown && "opacity-30 grayscale")}
          >
            {seen && (
              <>
                <div key={shown < 2 ? "floor" : "brief"} className={cn("absolute inset-0", shown < 2 && "v2-wipe-up")}>
                  <FloorPlan step={shown} />
                </div>
                {shown === 2 && <div className="absolute inset-0 bg-site-bg/70" />}
                {shown < 2 ? <FloorCard key={shown} step={shown as 0 | 1} /> : <BriefPanel />}
              </>
            )}
          </div>
        </div>
        <figcaption className="v2-mono mt-3 text-[0.58rem] text-black/45">
          Fig. 01 · {shown === 2 ? "The proposal comes back in four parts, always in this order" : "One signal becomes one decision, shown on a sample sewing floor"}
        </figcaption>
      </figure>
    </div>
  );
}
