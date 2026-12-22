"use client";

import { useId, useState, type KeyboardEvent } from "react";
import { JOURNEYS, PARTS } from "@/content/site/brain";
import { cn } from "@/lib/cn";
import { Corners } from "./ui";

const PART_NAME = Object.fromEntries(PARTS.map((p) => [p.id, p.name]));

/** One signal through the factory, step by step, on light ground. Sample times and names. */
export function Journeys({ ids }: { ids: string[] }) {
  const list = ids.map((id) => JOURNEYS.find((j) => j.id === id)).filter((j): j is (typeof JOURNEYS)[number] => Boolean(j));
  const [tab, setTab] = useState(0);
  const id = useId();
  const j = list[tab];

  const onKey = (e: KeyboardEvent<HTMLButtonElement>, i: number) => {
    const step = e.key === "ArrowDown" || e.key === "ArrowRight" ? 1 : e.key === "ArrowUp" || e.key === "ArrowLeft" ? -1 : 0;
    if (!step) return;
    e.preventDefault();
    const next = (i + step + list.length) % list.length;
    setTab(next);
    document.getElementById(`${id}-t${next}`)?.focus();
  };

  return (
    <div className="grid grid-cols-1 gap-10 lg:grid-cols-[minmax(0,0.7fr)_minmax(0,1.3fr)]">
      <div role="tablist" aria-label="Journeys" aria-orientation="vertical" className="divide-y divide-black/10 border-y border-black/10">
        {list.map((x, i) => (
          <button
            key={x.id}
            id={`${id}-t${i}`}
            type="button"
            role="tab"
            aria-selected={tab === i}
            aria-controls={`${id}-p`}
            tabIndex={tab === i ? 0 : -1}
            onClick={() => setTab(i)}
            onKeyDown={(e) => onKey(e, i)}
            className="flex w-full items-start gap-4 py-4 text-left"
          >
            <span className={cn("v2-mono mt-1 inline-flex h-5 w-6 shrink-0 items-center justify-center text-[0.58rem]", tab === i ? "v2-bg-lime" : "text-black/40")}>
              {String(i + 1).padStart(2, "0")}
            </span>
            <span>
              <span className={cn("block text-[1.15rem] font-light", tab === i ? "text-black" : "text-black/45")}>{x.title}</span>
              <span className="mt-0.5 block text-[0.8rem] text-black/50">{x.short}</span>
            </span>
          </button>
        ))}
      </div>

      <div role="tabpanel" id={`${id}-p`} aria-labelledby={`${id}-t${tab}`} className="relative border border-black/10 bg-white p-5 sm:p-7">
        <Corners />
        <div className="flex items-center justify-between gap-4">
          <p className="v2-mono text-[0.58rem] text-black/45">Journey · {j.title}</p>
          <p className="v2-mono border border-black/15 px-1.5 py-0.5 text-[0.52rem] text-black/55">• Sample</p>
        </div>
        <ol key={j.id} className="mt-5">
          {j.steps.map((s, i) => (
            <li key={i} className="v2-row-in relative grid grid-cols-[3.6rem_minmax(0,1fr)] gap-4 pb-5 last:pb-0" style={{ animationDelay: `${i * 90}ms` }}>
              {i < j.steps.length - 1 && <span aria-hidden className="absolute left-[1.05rem] top-6 h-[calc(100%-0.5rem)] w-px bg-black/10" />}
              <span className="v2-mono relative z-[1] mt-0.5 w-fit bg-[rgb(var(--v2-ink))] px-1.5 py-0.5 text-[0.55rem] text-white">{s.time}</span>
              <div>
                <p className="text-[0.92rem] leading-relaxed text-black/80">{s.text}</p>
                <p className="v2-mono mt-1.5 text-[0.52rem] text-black/45">{s.parts.map((p) => PART_NAME[p] ?? p).join(" · ")}</p>
              </div>
            </li>
          ))}
        </ol>
        <p className="mt-6 border-t border-black/10 pt-4 text-[0.92rem]">
          <span className="v2-mono mr-2 bg-[rgb(var(--v2-lime))] px-1.5 py-0.5 text-[0.55rem] text-[rgb(var(--v2-ink))]">Result</span>
          {j.result}
        </p>
      </div>
    </div>
  );
}
