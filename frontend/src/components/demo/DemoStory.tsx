"use client";

// The way into the story (/one-day) from the demo's role list: a small card
// beside the page's introduction, so the roles stay on the first screen.

import Link from "next/link";
import { ArrowRight } from "lucide-react";
import { FactoryCutaway } from "@/components/story/FactoryCutaway";
import { SCENES } from "@/content/site/dayStory";

const SHOWN = Math.max(0, SCENES.findIndex((s) => s.id === "machine-shakes"));

export function DemoStory() {
  return (
    <section
      aria-labelledby="demo-story-title"
      data-testid="demo-story"
      className="v2-root relative grid items-center gap-5 border border-site-fg/15 px-4 py-2 sm:grid-cols-[9.5rem_minmax(0,1fr)]"
    >
      {/* Too small here for the rooms' names. */}
      <FactoryCutaway scenes={SCENES} index={SHOWN} lang="en" className="hidden h-auto w-full sm:block [&_.story-label]:!hidden" />
      <div>
        <h2 id="demo-story-title" className="text-[1.15rem] font-normal leading-[1.2] tracking-[-0.02em] text-fg-primary">
          New here? See one day in the factory
        </h2>
        <p className="mt-1 text-[0.9rem] leading-normal text-fg-secondary">
          Follow one order from the gate opening to the truck leaving, and see what each role does.
        </p>
        <div className="flex flex-wrap items-center gap-x-5">
          <Link href="/one-day" className="group inline-flex min-h-11 items-center gap-1.5 text-[0.95rem] font-medium text-accent underline-offset-4 hover:underline">
            Read the story
            <ArrowRight size={15} aria-hidden className="motion-safe:transition-transform motion-safe:group-hover:translate-x-0.5" />
          </Link>
          <Link href="/one-day?lang=bn" lang="bn" className="inline-flex min-h-11 items-center text-[0.98rem] text-accent underline-offset-4 hover:underline">
            বাংলায় পড়ুন
          </Link>
        </div>
      </div>
    </section>
  );
}
