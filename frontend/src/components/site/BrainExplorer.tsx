"use client";

import { useId, useRef, useState, type KeyboardEvent } from "react";
import { ArrowRight } from "lucide-react";
import { LAYERS, PARTS, type LayerId } from "@/content/site/brain";
import { BrainNetwork } from "./BrainNetwork";
import { cn } from "@/lib/cn";
import { markColor } from "@/lib/markColor";

/**
 * The brain, layer by layer: pick a layer and its parts light up on the
 * network while their jobs are listed beside it. Tabs follow the ARIA tabs
 * pattern (arrow keys move between layers).
 */
export function BrainExplorer({ detailed = false }: { detailed?: boolean }) {
  const [active, setActive] = useState<LayerId>("senses");
  const baseId = useId();
  const tabs = useRef<(HTMLButtonElement | null)[]>([]);
  const layer = LAYERS.find((l) => l.id === active)!;
  const parts = PARTS.filter((p) => p.layer === active);

  const onKey = (e: KeyboardEvent<HTMLButtonElement>, i: number) => {
    const next = e.key === "ArrowRight" || e.key === "ArrowDown" ? i + 1 : e.key === "ArrowLeft" || e.key === "ArrowUp" ? i - 1 : null;
    if (next === null) return;
    e.preventDefault();
    const j = (next + LAYERS.length) % LAYERS.length;
    setActive(LAYERS[j].id);
    tabs.current[j]?.focus();
  };

  return (
    <div className="grid items-start gap-8 lg:grid-cols-[minmax(0,1.05fr)_minmax(0,0.95fr)] lg:gap-12">
      <div className="site-on-dark relative overflow-hidden rounded-3xl p-3 sm:p-6 lg:sticky lg:top-24">
        <div aria-hidden className="site-hero-grid pointer-events-none absolute inset-0 opacity-60" />
        <BrainNetwork active={active} showRoles={detailed} className="relative" title={`BunonBrain's ${layer.name} layer highlighted on the brain map`} />
      </div>

      <div>
        <div role="tablist" aria-label="Layers of the brain" className="flex flex-wrap gap-2">
          {LAYERS.map((l, i) => {
            const selected = l.id === active;
            return (
              <button
                key={l.id}
                ref={(el) => {
                  tabs.current[i] = el;
                }}
                type="button"
                role="tab"
                id={`${baseId}-tab-${l.id}`}
                aria-selected={selected}
                aria-controls={`${baseId}-panel`}
                tabIndex={selected ? 0 : -1}
                onClick={() => setActive(l.id)}
                onKeyDown={(e) => onKey(e, i)}
                className={cn(
                  "inline-flex min-h-11 items-center gap-2 rounded-full border px-3.5 text-[0.92rem] font-medium transition-colors",
                  selected ? "border-brand-navy bg-brand-navy text-white" : "border-brand-border bg-white text-brand-body hover:border-brand-navy/30 hover:text-brand-text",
                )}
              >
                <span aria-hidden className="size-2.5 rounded-full" style={{ background: markColor(l.color) }} />
                {l.name}
              </button>
            );
          })}
        </div>

        <div role="tabpanel" id={`${baseId}-panel`} aria-labelledby={`${baseId}-tab-${active}`} className="mt-7">
          <p className="font-plexmono text-[0.72rem] uppercase tracking-[0.14em] text-brand-marigold-ink">{layer.tagline}</p>
          <p className="mt-2 text-[1.05rem] leading-relaxed text-brand-body">{layer.body}</p>
          <ul className="mt-6 divide-y divide-brand-border rounded-2xl border border-brand-border bg-white">
            {parts.map((p) => (
              <li key={p.id} className="p-5">
                <div className="flex flex-wrap items-baseline justify-between gap-x-4 gap-y-1">
                  <h3 className="font-heading text-[1.05rem] font-semibold text-brand-text">{p.name}</h3>
                  <span className="font-plexmono text-[0.68rem] uppercase tracking-[0.12em] text-brand-muted">{p.role}</span>
                </div>
                <p className="mt-1.5 text-[0.94rem] leading-relaxed text-brand-body">{p.does}</p>
                {detailed && (
                  <p className="mt-3 flex flex-wrap items-center gap-2 text-[0.82rem] text-brand-muted">
                    <span className="rounded-md bg-brand-offwhite px-2 py-0.5">{p.in}</span>
                    <ArrowRight size={13} aria-label="becomes" />
                    <span className="rounded-md bg-brand-emerald-light/60 px-2 py-0.5 text-brand-emerald-ink">{p.out}</span>
                  </p>
                )}
              </li>
            ))}
          </ul>
        </div>
      </div>
    </div>
  );
}
