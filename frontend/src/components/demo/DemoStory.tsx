"use client";

// The way into the story (/one-day) from the demo's role list: the factory
// drawing and a few moments of the day. Pointing at a moment lights its room;
// opening it goes to that scene. The scenes come from content/site/dayStory.ts.

import Link from "next/link";
import { useState } from "react";
import { ArrowRight } from "lucide-react";
import { FactoryCutaway } from "@/components/story/FactoryCutaway";
import { SCENES } from "@/content/site/dayStory";

const MOMENTS = ["gate-opens", "machine-shakes", "someone-dizzy", "behind-plan", "open-seam", "gate-count"]
  .map((id) => SCENES.findIndex((s) => s.id === id))
  .filter((i) => i >= 0);

export function DemoStory() {
  const [index, setIndex] = useState(MOMENTS[1]);

  return (
    <section
      aria-labelledby="demo-story-title"
      data-testid="demo-story"
      className="v2-root relative mt-8 grid items-center gap-x-10 gap-y-6 border border-site-fg/15 p-5 sm:p-7 lg:grid-cols-[minmax(0,0.8fr)_minmax(0,1fr)]"
    >
      <FactoryCutaway scenes={SCENES} index={index} lang="en" className="mx-auto h-auto w-full max-w-[24rem] lg:max-w-none" />
      <div>
        <h2 id="demo-story-title" className="text-[1.6rem] font-light leading-[1.15] tracking-[-0.025em] text-fg-primary sm:text-[1.9rem]">
          New here? Read one day in a factory first
        </h2>
        <p className="mt-3 max-w-[34rem] text-[0.98rem] leading-relaxed text-fg-secondary">
          An order has to leave tonight. Follow it from the gate opening to the truck driving out, and see what each role does along the way. Then
          come back and open one yourself.
        </p>
        <ul className="mt-5 grid border-t border-site-fg/10 sm:grid-cols-2 sm:gap-x-6">
          {MOMENTS.map((i) => (
            <li key={SCENES[i].id} className="border-b border-site-fg/10">
              <Link
                href={`/one-day#${SCENES[i].id}`}
                onMouseEnter={() => setIndex(i)}
                onFocus={() => setIndex(i)}
                className="flex min-h-11 items-baseline gap-3 py-2.5 text-[0.92rem] text-fg-primary hover:text-accent"
              >
                <span className="w-11 shrink-0 tabular-nums text-accent">{SCENES[i].time}</span>
                <span>{SCENES[i].title.en}</span>
              </Link>
            </li>
          ))}
        </ul>
        <div className="mt-6 flex flex-wrap items-center gap-x-6 gap-y-3">
          <Link href="/one-day" className="v2-bg-lime group inline-flex min-h-11 items-center gap-2 px-5 text-[0.95rem] font-medium hover:bg-site-lime-hover">
            Read the story
            <ArrowRight size={16} aria-hidden className="motion-safe:transition-transform motion-safe:group-hover:translate-x-0.5" />
          </Link>
          <Link href="/one-day?lang=bn" lang="bn" className="inline-flex min-h-11 items-center text-[1rem] text-accent underline-offset-4 hover:underline">
            বাংলায় পড়ুন
          </Link>
        </div>
      </div>
    </section>
  );
}
