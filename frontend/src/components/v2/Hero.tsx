"use client";

import { useEffect, useRef, useState } from "react";
import { LogoSymbol } from "@/components/brand/Logo";
import { BracketLink, Corners, LimeButton, Tag } from "./ui";

const VIDEO = "/v2/sewing.mp4";
const POSTER = "/v2/sewing-poster.webp";
/** The footage's aspect ratio (4096 × 2160). */
const RATIO = 4096 / 2160;
/** Where the needle sits in the footage, as fractions of the frame: the camera box. */
const BOX = { left: 0.455, top: 0.1, width: 0.215, height: 0.58 };

/**
 * Full-screen hero: the sewing footage in grayscale, and inside the camera box
 * the same footage in colour, as if BunonBrain's QC camera were reading it.
 * Two <video> elements on the same file, kept in step. A stage with the
 * footage's own aspect ratio covers the hero, so the box stays on the needle
 * at every screen size.
 */
export function Hero() {
  const base = useRef<HTMLVideoElement>(null);
  const lens = useRef<HTMLVideoElement>(null);
  const [reading, setReading] = useState(0);

  // Keep the colour copy in step with the grayscale one.
  useEffect(() => {
    const a = base.current;
    const b = lens.current;
    if (!a || !b) return;
    const sync = () => {
      if (Math.abs(a.currentTime - b.currentTime) > 0.12) b.currentTime = a.currentTime;
      if (a.paused !== b.paused) (a.paused ? b.pause() : b.play().catch(() => {}));
    };
    a.addEventListener("timeupdate", sync);
    a.addEventListener("play", sync);
    a.addEventListener("pause", sync);
    return () => {
      a.removeEventListener("timeupdate", sync);
      a.removeEventListener("play", sync);
      a.removeEventListener("pause", sync);
    };
  }, []);

  // The intro counter ("READING 0–100%"); the overlay itself fades out in CSS.
  useEffect(() => {
    try {
      sessionStorage.setItem("v2-intro", "1");
    } catch {}
    const start = performance.now();
    let raf = 0;
    const tick = (t: number) => {
      const p = Math.min(1, (t - start) / 1400);
      setReading(Math.round(p * 100));
      if (p < 1) raf = requestAnimationFrame(tick);
    };
    raf = requestAnimationFrame(tick);
    return () => cancelAnimationFrame(raf);
  }, []);

  const pct = (n: number) => `${n * 100}%`;
  const clip = `inset(${pct(BOX.top)} ${pct(1 - BOX.left - BOX.width)} ${pct(1 - BOX.top - BOX.height)} ${pct(BOX.left)})`;

  return (
    <section aria-labelledby="v2-hero-title" className="relative h-[100svh] min-h-[640px] overflow-hidden bg-[rgb(var(--v2-ink))]">
      {/* Intro: the mark in a framed box while the page "reads" the factory. */}
      <div aria-hidden className="v2-intro fixed inset-0 z-50 flex items-center justify-center bg-[rgb(var(--v2-ink))]">
        <p className="v2-mono absolute left-6 top-6 text-[0.62rem] text-white/50">• BunonBrain</p>
        <p className="v2-mono absolute right-6 top-6 text-[0.62rem] text-white/40">The brain of a garment factory</p>
        <div className="relative border border-[rgb(var(--v2-lime))]/40 px-10 py-7 text-white">
          <Corners />
          <LogoSymbol size={48} tone="mono" />
        </div>
        <p className="v2-mono absolute bottom-6 left-6 text-[0.62rem] text-white/50">• Built for Bangladesh RMG</p>
        <p className="v2-mono absolute bottom-6 right-6 text-[0.62rem] text-white/50">
          Reading <span className="v2-lime">{String(reading).padStart(3, "0")}%</span>
        </p>
      </div>

      {/* Footage stage */}
      <div
        className="absolute left-1/2 top-1/2 -translate-x-1/2 -translate-y-1/2"
        style={{ width: `max(100%, calc(max(100svh, 640px) * ${RATIO}))`, aspectRatio: `${RATIO}` }}
      >
        <video ref={base} className="v2-gray absolute inset-0 h-full w-full object-cover" src={VIDEO} poster={POSTER} autoPlay muted loop playsInline preload="auto" aria-hidden />
        <video
          ref={lens}
          className="absolute inset-0 h-full w-full object-cover"
          style={{ clipPath: clip, filter: "contrast(1.05) saturate(0.9)" }}
          src={VIDEO}
          poster={POSTER}
          autoPlay
          muted
          loop
          playsInline
          preload="auto"
          aria-hidden
        />
        {/* The camera box on the needle */}
        <div className="absolute border border-[rgb(var(--v2-lime))]" style={{ left: pct(BOX.left), top: pct(BOX.top), width: pct(BOX.width), height: pct(BOX.height) }}>
          <Corners />
          <span aria-hidden className="v2-scan absolute inset-x-0 h-px bg-[rgb(var(--v2-lime))]/80 shadow-[0_0_12px_rgb(var(--v2-lime))]" />
          <Tag className="absolute -top-6 left-0">L01 · QC camera</Tag>
          <p className="v2-mono absolute -bottom-[22px] right-0 whitespace-nowrap bg-[rgb(var(--v2-ink))]/80 px-1.5 py-0.5 text-[0.6rem] text-[rgb(var(--v2-lime))]">
            Seam · no defect · <span className="v2-blink">0.97</span>
          </p>
        </div>
      </div>

      {/* Shade so the type reads */}
      <div aria-hidden className="pointer-events-none absolute inset-0 bg-gradient-to-t from-[rgb(var(--v2-ink))] via-[rgb(var(--v2-ink))]/20 to-[rgb(var(--v2-ink))]/60" />
      <div aria-hidden className="pointer-events-none absolute inset-0 bg-gradient-to-r from-[rgb(var(--v2-ink))]/70 via-transparent to-transparent" />

      {/* Text */}
      <div className="relative mx-auto flex h-full max-w-[1440px] flex-col px-6 pb-8 pt-24 md:pt-32 lg:px-10">
        <div className="v2-mono flex justify-between text-[0.62rem] text-white/60">
          <p className="flex items-center gap-2">
            <span aria-hidden className="size-1 bg-[rgb(var(--v2-lime))]" />
            Built for Bangladesh RMG
          </p>
          <p className="hidden sm:block">Dhaka · live demo, no password</p>
        </div>

        <div className="mt-auto grid items-end gap-10 lg:grid-cols-[minmax(0,1fr)_minmax(0,0.55fr)]">
          <div>
            <h1 id="v2-hero-title" className="relative inline-block border border-[rgb(var(--v2-lime))]/50 px-4 py-3 text-[2.6rem] font-light leading-[1.02] tracking-[-0.03em] sm:text-[3.6rem] xl:text-[4.6rem]">
              <Corners />
              The Brain of a
              <span className="v2-lime block">Garment Factory.</span>
            </h1>
          </div>
          <div className="max-w-[26rem] lg:justify-self-end">
            <p className="text-[0.98rem] leading-relaxed text-white/75">
              BunonBrain turns a factory&apos;s cameras, machines, records and documents into decisions, and brings each one to the person
              who can act on it. People approve; every decision is recorded.
            </p>
            <div className="mt-6 flex flex-wrap items-center gap-4">
              <LimeButton href="/explore-demo">Explore Judge Demo</LimeButton>
              <BracketLink href="#how">See how it works</BracketLink>
            </div>
          </div>
        </div>

        <div className="v2-mono mt-8 flex justify-between gap-4 border-t border-white/10 pt-4 text-[0.58rem] text-white/45">
          <p>Sample footage · the QC camera reads garments, never faces</p>
          <p className="hidden md:block">Scroll</p>
        </div>
      </div>
    </section>
  );
}
