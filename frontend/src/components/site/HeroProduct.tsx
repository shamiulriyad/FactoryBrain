import Image from "next/image";
import type { ReactNode } from "react";
import { AlertTriangle, CheckCircle2, ClipboardCheck, Landmark, Layers, ShieldCheck } from "lucide-react";

/** An application window around a real product screen (sample factory data). */
function Window({ title, src, alt, width, height, priority = false, dim = false }: {
  title: string; src: string; alt: string; width: number; height: number; priority?: boolean; dim?: boolean;
}) {
  return (
    <div className={`overflow-hidden rounded-2xl border border-brand-navy/10 bg-white shadow-[0_50px_120px_-40px_rgba(16,38,61,0.6),0_0_0_1px_rgba(16,38,61,0.04)] ${dim ? "opacity-90" : ""}`}>
      <div className="flex items-center gap-2 border-b border-brand-border bg-brand-offwhite px-4 py-2.5">
        <span aria-hidden className="size-2.5 rounded-full bg-[#F87171]/80" />
        <span aria-hidden className="size-2.5 rounded-full bg-[#FBBF24]/80" />
        <span aria-hidden className="size-2.5 rounded-full bg-[#34D399]/80" />
        <span className="ml-3 inline-flex min-w-0 items-center gap-2 rounded-md border border-brand-border bg-white px-3 py-1 font-plexmono text-[0.7rem] text-brand-muted">
          <ShieldCheck size={12} aria-hidden className="shrink-0 text-brand-emerald" />
          <span className="truncate">BunonBrain · {title}</span>
        </span>
      </div>
      <Image src={src} alt={alt} width={width} height={height} priority={priority} sizes="(min-width: 1024px) 680px, 100vw" className="block h-auto w-full" />
    </div>
  );
}

/** A glass card floating in front of the screens. */
function GlassCard({ children, className = "" }: { children: ReactNode; className?: string }) {
  return (
    <div className={`rounded-xl border border-white/70 bg-white/90 p-4 shadow-[0_24px_60px_-22px_rgba(16,38,61,0.5)] backdrop-blur-md ${className}`}>{children}</div>
  );
}

/**
 * Homepage hero visual: real BunonBrain screens (sample factory data) on a
 * tilted 3D stage, with cards from the same product floating in front.
 * Pure CSS 3D (no WebGL), so it stays light; flat below the lg breakpoint.
 * Decorative only: nothing here is live.
 */
export function HeroProduct() {
  return (
    <figure className="relative">
      <div className="site-stage relative lg:h-[35rem]">
        <div aria-hidden className="pointer-events-none absolute inset-x-[8%] -bottom-6 hidden h-16 rounded-[50%] bg-brand-navy/25 blur-3xl lg:block" />
        <div className="site-tilt relative lg:h-full">
          {/* Back screen: the monitoring room */}
          <div className="site-layer-back absolute right-6 top-0 hidden w-[70%] lg:block 2xl:right-0 2xl:w-[80%]">
            <Window
              title="Monitoring room"
              src="/site/screens/monitoring.jpg"
              alt="BunonBrain monitoring room with cameras, devices, active alerts and a live event feed"
              width={1440}
              height={800}
              dim
            />
          </div>

          {/* Front screen: the floor board */}
          <div className="site-layer-front relative lg:absolute lg:bottom-4 lg:left-0 lg:w-[86%]">
            <Window
              title="Floor board"
              src="/site/screens/floor-board.jpg"
              alt="BunonBrain floor board for a garment factory: output against target, attendance, machines monitored, items waiting for approval, open alerts and line-by-line efficiency"
              width={1440}
              height={900}
              priority
            />
          </div>

          {/* Approvals */}
          <div className="site-layer-card absolute -right-2 -top-8 hidden md:block lg:right-0 lg:top-14">
            <GlassCard className="site-float w-[13.5rem]">
              <p className="flex items-center gap-2 text-[0.72rem] font-medium uppercase tracking-[0.08em] text-brand-muted">
                <ClipboardCheck size={14} aria-hidden className="text-brand-marigold" /> Approvals
              </p>
              <p className="mt-2 font-heading text-[1.6rem] font-semibold leading-none text-brand-marigold-ink">44</p>
              <p className="mt-1 text-[0.8rem] text-brand-body">overtime requests waiting for a manager</p>
              <p className="mt-3 inline-flex items-center gap-1.5 text-[0.72rem] text-brand-muted">
                <CheckCircle2 size={13} aria-hidden className="text-brand-emerald" /> Every decision is audited
              </p>
            </GlassCard>
          </div>

          {/* LC check */}
          <div className="site-layer-card-near absolute -left-6 bottom-10 hidden sm:block lg:bottom-28 lg:left-8 xl:left-6">
            <GlassCard className="site-float site-float-2 w-[15.5rem]">
              <p className="flex items-center gap-2 font-heading text-[0.9rem] font-semibold text-brand-text">
                <Landmark size={15} aria-hidden className="text-brand-emerald-ink" /> LC check · before the bank
              </p>
              <ul className="mt-3 space-y-1.5 text-[0.78rem] text-brand-body">
                <li className="flex items-center gap-2"><CheckCircle2 size={13} aria-hidden className="shrink-0 text-brand-emerald" /> Currency and buyer match</li>
                <li className="flex items-center gap-2"><CheckCircle2 size={13} aria-hidden className="shrink-0 text-brand-emerald" /> Value within LC + 5%</li>
                <li className="flex items-center gap-2 rounded-md bg-brand-warning/10 px-1.5 py-0.5 text-[rgb(var(--brand-warning-ink))]">
                  <AlertTriangle size={13} aria-hidden className="shrink-0" /> Latest shipment date passed
                </li>
              </ul>
            </GlassCard>
          </div>

          {/* Sewing floor */}
          <div className="site-layer-card absolute -bottom-2 right-8 hidden lg:block">
            <GlassCard className="site-float site-float-3 w-[14.5rem]">
              <div className="flex items-center justify-between">
                <span className="inline-flex items-center gap-2 font-heading text-[0.9rem] font-semibold text-brand-text">
                  <Layers size={15} aria-hidden className="text-brand-marigold" /> F2 · Sewing floor
                </span>
                <span className="inline-flex items-center gap-1.5 rounded-full bg-brand-emerald-light px-2 py-0.5 text-[0.68rem] font-semibold text-[rgb(var(--brand-success-ink))]">
                  <span aria-hidden className="size-1.5 rounded-full bg-brand-emerald" /> OK
                </span>
              </div>
              <div className="mt-3 grid grid-cols-3 gap-2 text-center">
                {[
                  ["4", "lines"],
                  ["48", "machines"],
                  ["54", "workers"],
                ].map(([v, l]) => (
                  <div key={l} className="rounded-lg bg-brand-offwhite px-1 py-1.5">
                    <p className="font-heading text-[1rem] font-semibold leading-none text-brand-text">{v}</p>
                    <p className="mt-1 text-[0.66rem] text-brand-muted">{l}</p>
                  </div>
                ))}
              </div>
            </GlassCard>
          </div>
        </div>
      </div>

      <figcaption className="mt-6 text-right font-plexmono text-[0.7rem] text-brand-muted">Floor board and monitoring room · sample factory data</figcaption>
    </figure>
  );
}
