"use client";

import { useEffect, useState } from "react";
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
    card: {
      head: "Proposal · medium risk",
      rows: [
        ["Do", "Move 1 operator from line 6"],
        ["Approved by", "Factory Manager, 10:08"],
        ["Line 4 at 11:00", "118 / 120 pcs"],
        ["Record", "Audit log, cannot be edited"],
      ],
    },
  },
];

/** A floor plan: eight lines of sixteen machines, line 4 highlighted. */
function FloorPlan({ step }: { step: number }) {
  return (
    <svg viewBox="0 0 480 300" className="h-auto w-full" aria-hidden>
      <rect width="480" height="300" fill="#0C0C0C" />
      {Array.from({ length: 9 }, (_, i) => (
        <line key={`v${i}`} x1={i * 60} y1="0" x2={i * 60} y2="300" stroke="#FFFFFF" strokeOpacity="0.05" />
      ))}
      {Array.from({ length: 8 }, (_, l) => (
        <g key={l} transform={`translate(28 ${26 + l * 33})`}>
          <text x="0" y="9" fontSize="8" fill={l === 3 ? "#CFDC5A" : "#FFFFFF"} fillOpacity={l === 3 ? 1 : 0.35} fontFamily="var(--font-plex-mono), monospace">
            L{l + 1}
          </text>
          {Array.from({ length: 16 }, (_, m) => {
            const hot = l === 3;
            const stopped = hot && m === 9 && step === 0;
            const bottleneck = hot && (m === 6 || m === 7) && step >= 1;
            return (
              <rect
                key={m}
                x={24 + m * 25}
                y="0"
                width="16"
                height="11"
                fill={stopped ? "#F87171" : bottleneck ? "#CFDC5A" : "#FFFFFF"}
                fillOpacity={stopped || bottleneck ? 1 : hot ? 0.55 : 0.16}
              />
            );
          })}
        </g>
      ))}
      <rect x="44" y="119" width="406" height="21" fill="none" stroke="#CFDC5A" strokeWidth="1" />
      {step === 2 && <path d="M180 210 C 180 170, 200 150, 210 140" fill="none" stroke="#CFDC5A" strokeDasharray="3 4" className="v2-flow" />}
    </svg>
  );
}

export function HowSteps() {
  const [active, setActive] = useState(0);
  const [paused, setPaused] = useState(false);

  useEffect(() => {
    if (paused || window.matchMedia("(prefers-reduced-motion: reduce)").matches) return;
    const t = window.setTimeout(() => setActive((a) => (a + 1) % STEPS.length), 6000);
    return () => window.clearTimeout(t);
  }, [active, paused]);

  const card = STEPS[active].card;
  return (
    <div className="mt-16 grid items-start gap-12 lg:grid-cols-[minmax(0,0.85fr)_minmax(0,1.15fr)] lg:gap-20" onMouseEnter={() => setPaused(true)} onMouseLeave={() => setPaused(false)} onFocus={() => setPaused(true)} onBlur={() => setPaused(false)}>
      <ol className="space-y-2">
        {STEPS.map((s, i) => {
          const on = i === active;
          return (
            <li key={s.title}>
              <button type="button" onClick={() => setActive(i)} aria-pressed={on} className="w-full py-4 text-left">
                <span className="flex items-center gap-5">
                  <span className={cn("v2-mono inline-flex h-5 w-6 items-center justify-center text-[0.6rem]", on ? "v2-bg-lime" : "text-black/40")}>{String(i + 1).padStart(2, "0")}</span>
                  <span className={cn("text-[1.5rem] font-light tracking-[-0.01em]", on ? "text-black" : "text-black/40")}>{s.title}</span>
                </span>
              </button>
              {on && (
                <div className="pb-4 pl-11">
                  <p className="max-w-[26rem] text-[0.92rem] leading-relaxed text-black/60">{s.body}</p>
                  <div className="mt-5 h-px max-w-[26rem] bg-black/10">
                    <div key={`${active}-${paused}`} className="h-px bg-black" style={{ width: paused ? "100%" : undefined, animation: paused ? undefined : "v2-progress 6s linear forwards" }} />
                  </div>
                </div>
              )}
            </li>
          );
        })}
      </ol>

      <figure>
        <div className="relative">
          <div className="border border-black/10 bg-[rgb(var(--v2-ink))] p-2">
            <FloorPlan step={active} />
          </div>
          <div className="absolute right-3 top-3 w-[min(17rem,60%)] border border-white/10 bg-[rgb(var(--v2-ink))]/95 p-4 text-white shadow-2xl sm:right-6 sm:top-6">
            <Corners />
            <p className="v2-mono text-[0.58rem] text-white/50">{card.head}</p>
            <p className="v2-mono v2-bg-lime mt-2 inline-block px-1.5 py-0.5 text-[0.55rem]">• {STEPS[active].title}</p>
            <dl className="mt-3 space-y-1.5 text-[0.75rem]">
              {card.rows.map(([k, v]) => (
                <div key={k} className="flex justify-between gap-4 border-b border-white/5 pb-1.5">
                  <dt className="text-white/50">{k}</dt>
                  <dd className="text-right">{v}</dd>
                </div>
              ))}
            </dl>
          </div>
        </div>
        <figcaption className="v2-mono mt-3 text-[0.58rem] text-black/45">Fig. 01 · One signal becomes one decision, shown on a sample sewing floor</figcaption>
      </figure>
    </div>
  );
}
