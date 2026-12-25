"use client";

// The first thing on the judge demo page: one button into the live machine
// screen (/app/fault-to-repair), signed in as the company's Factory Manager.

import { ArrowRight } from "lucide-react";

const STEPS = ["A sensor on the machine feels a fault", "The system raises an alert", "The agent finds the repair steps in the manual", "The manager approves the repair"];

export function DemoLive({ busy, disabled, onOpen }: { busy: boolean; disabled: boolean; onOpen: () => void }) {
  return (
    <section aria-labelledby="demo-live-title" data-testid="demo-live" className="v2-root mt-8 border border-accent bg-accent/5 p-5 sm:p-7">
      <div className="flex flex-wrap items-end justify-between gap-x-10 gap-y-5">
        <div className="max-w-2xl">
          <h2 id="demo-live-title" className="text-[1.7rem] font-light leading-[1.15] tracking-[-0.025em] text-fg-primary sm:text-[2.1rem]">
            Watch a machine fault turn into a repair
          </h2>
          <p className="mt-3 text-[1rem] leading-relaxed text-fg-secondary">
            The whole chain is on one screen, and it updates by itself while the sensor sends.
          </p>
        </div>
        <button type="button" onClick={onOpen} disabled={disabled} data-testid="demo-live-open"
          className="v2-bg-lime group inline-flex min-h-12 items-center gap-2 px-6 text-[1rem] font-medium hover:bg-site-lime-hover disabled:opacity-60">
          {busy ? "Opening…" : "Open the live screen"}
          <ArrowRight size={17} aria-hidden className="motion-safe:transition-transform motion-safe:group-hover:translate-x-0.5" />
        </button>
      </div>
      <ol className="mt-6 grid gap-x-6 border-t border-site-fg/15 sm:grid-cols-2 lg:grid-cols-4">
        {STEPS.map((s, i) => (
          <li key={s} className="flex items-baseline gap-3 pt-4 text-[0.95rem] text-fg-primary">
            <span className="tabular-nums text-accent">{i + 1}</span>{s}
          </li>
        ))}
      </ol>
    </section>
  );
}
