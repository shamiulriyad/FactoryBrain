"use client";

import { useId, useRef, useState, type KeyboardEvent } from "react";
import { CheckCircle2 } from "lucide-react";
import { JOURNEYS, LAYERS, PARTS } from "@/content/site/brain";
import { cn } from "@/lib/cn";

const partName = (id: string) => PARTS.find((p) => p.id === id)?.name ?? id;
const partColor = (id: string) => {
  const layer = PARTS.find((p) => p.id === id)?.layer;
  return LAYERS.find((l) => l.id === layer)?.color ?? "#94A3B8";
};

/**
 * One signal through the whole system: pick a story and follow it step by
 * step, with the brain parts each step touches. Sample times and names.
 */
export function JourneyTabs({ ids }: { ids?: string[] }) {
  const journeys = ids ? JOURNEYS.filter((j) => ids.includes(j.id)) : JOURNEYS;
  const [active, setActive] = useState(journeys[0].id);
  const baseId = useId();
  const tabs = useRef<(HTMLButtonElement | null)[]>([]);
  const journey = journeys.find((j) => j.id === active)!;

  const onKey = (e: KeyboardEvent<HTMLButtonElement>, i: number) => {
    const next = e.key === "ArrowDown" || e.key === "ArrowRight" ? i + 1 : e.key === "ArrowUp" || e.key === "ArrowLeft" ? i - 1 : null;
    if (next === null) return;
    e.preventDefault();
    const j = (next + journeys.length) % journeys.length;
    setActive(journeys[j].id);
    tabs.current[j]?.focus();
  };

  return (
    <div className="grid gap-6 lg:grid-cols-[minmax(0,0.42fr)_minmax(0,1fr)] lg:gap-10">
      <div role="tablist" aria-label="Stories" aria-orientation="vertical" className="flex gap-2 overflow-x-auto pb-1 lg:flex-col lg:overflow-visible">
        {journeys.map((j, i) => {
          const selected = j.id === active;
          return (
            <button
              key={j.id}
              ref={(el) => {
                tabs.current[i] = el;
              }}
              type="button"
              role="tab"
              id={`${baseId}-tab-${j.id}`}
              aria-selected={selected}
              aria-controls={`${baseId}-panel`}
              tabIndex={selected ? 0 : -1}
              onClick={() => setActive(j.id)}
              onKeyDown={(e) => onKey(e, i)}
              className={cn(
                "min-w-[15rem] shrink-0 rounded-2xl border p-4 text-left transition-colors lg:min-w-0",
                selected ? "border-brand-navy bg-brand-navy text-white" : "border-brand-border bg-white hover:border-brand-navy/30",
              )}
            >
              <span className={cn("block font-heading text-[1.02rem] font-semibold", selected ? "text-site-fg" : "text-brand-text")}>{j.title}</span>
              <span className={cn("mt-0.5 block text-[0.86rem]", selected ? "text-site-fg/70" : "text-brand-muted")}>{j.short}</span>
            </button>
          );
        })}
      </div>

      <div role="tabpanel" id={`${baseId}-panel`} aria-labelledby={`${baseId}-tab-${active}`} className="rounded-3xl border border-brand-border bg-white p-6 sm:p-8">
        <ol className="relative space-y-6 before:absolute before:bottom-2 before:left-[4.85rem] before:top-2 before:w-px before:bg-brand-border sm:before:left-[5.6rem]">
          {journey.steps.map((s, i) => (
            <li key={i} className="relative flex gap-4 sm:gap-5">
              <span className="w-14 shrink-0 pt-0.5 text-right font-plexmono text-[0.8rem] text-brand-muted sm:w-16">{s.time}</span>
              <span aria-hidden className="relative z-10 mt-1.5 size-3 shrink-0 rounded-full ring-4 ring-site-fg" style={{ background: partColor(s.parts[0]) }} />
              <div className="min-w-0">
                <p className="leading-relaxed text-brand-text">{s.text}</p>
                <ul className="mt-2 flex flex-wrap gap-1.5" aria-label="Parts of the brain involved">
                  {s.parts.map((p) => (
                    <li key={p} className="inline-flex items-center gap-1.5 rounded-full border border-brand-border bg-brand-offwhite px-2.5 py-0.5 text-[0.75rem] text-brand-body">
                      <span aria-hidden className="size-1.5 rounded-full" style={{ background: partColor(p) }} />
                      {partName(p)}
                    </li>
                  ))}
                </ul>
              </div>
            </li>
          ))}
        </ol>
        <p className="mt-8 flex gap-3 rounded-2xl bg-brand-emerald-light/50 p-4 font-medium text-brand-text">
          <CheckCircle2 size={20} aria-hidden className="mt-0.5 shrink-0 text-brand-emerald-ink" />
          {journey.result}
        </p>
        <p className="mt-4 font-plexmono text-[0.7rem] text-brand-muted">Illustration · sample times, lines and machines</p>
      </div>
    </div>
  );
}
