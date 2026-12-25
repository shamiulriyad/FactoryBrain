import Image from "next/image";
import type { ReactNode } from "react";
import { cn } from "@/lib/cn";
import { slugify } from "@/content/site/blocks";

/** A real product screenshot in a light browser frame, labelled as demo data. */
export function ScreenFrame({
  src,
  alt,
  caption = "BunonBrain product interface · simulated demo data",
  priority = false,
  className,
}: {
  src: string;
  alt: string;
  caption?: string;
  priority?: boolean;
  className?: string;
}) {
  return (
    <figure className={cn("relative", className)}>
      <div className="group overflow-hidden border border-site-fg/10 bg-site-card">
        <div aria-hidden className="flex h-8 items-center gap-1.5 border-b border-site-fg/10 px-3">
          <span className="size-1.5 bg-[#CFDC5A]" />
          <span className="size-1.5 bg-site-fg/20" />
          <span className="size-1.5 bg-site-fg/20" />
          <span className="ml-3 h-3 w-48 max-w-[40%] bg-site-fg/[0.05]" />
        </div>
        {/* Greyed like the homepage footage; full colour on hover. */}
        <Image src={src} alt={alt} width={1440} height={800} priority={priority} sizes="(min-width: 1024px) 720px, 100vw" className="h-auto w-full grayscale brightness-[0.8] contrast-[1.08] transition-[filter] duration-500 group-hover:filter-none" />
      </div>
      {caption && <figcaption className="mt-3 text-center font-plexmono text-[0.62rem] uppercase tracking-[0.08em] text-site-fg/45">{caption}</figcaption>}
    </figure>
  );
}

/**
 * How BunonBrain sits in a plant: the data the factory already has, the
 * platform's modules, and the people who act on it. Pure SVG, scales with
 * its container, readable at phone width.
 */
export function PlatformDiagram({ className }: { className?: string }) {
  const sources = ["Output records & imports", "Machine, energy & RFID readings", "POs, tech packs, spec sheets", "Garment inspection photos", "Manuals & policies"];
  const modules = ["Production planning", "Line board & alerts", "Quality inspection", "Merchandising", "Ask & knowledge", "Agents & approvals"];
  const people = ["Factory Manager", "Production Supervisor", "QC Inspector", "Merchandiser", "HR Officer", "Worker"];
  const rowY = (i: number, n: number) => 40 + i * (300 / (n - 1 || 1));
  return (
    <figure className={className}>
      <svg viewBox="0 0 960 400" role="img" aria-labelledby="pd-title pd-desc" className="h-auto w-full">
        <title id="pd-title">How BunonBrain connects factory data, modules and people</title>
        <desc id="pd-desc">
          Five kinds of factory data flow into the BunonBrain platform, which runs six modules under role-based access and an audit log, and serves six roles on the floor and in the office.
        </desc>
        <defs>
          <linearGradient id="pd-core" x1="0" y1="0" x2="1" y2="1">
            <stop offset="0" stopColor="#1C1C1C" className="light:[stop-color:#FFFFFF]" />
            <stop offset="1" stopColor="#111111" className="light:[stop-color:#F4F4F2]" />
          </linearGradient>
        </defs>
        {/* flows */}
        {sources.map((_, i) => (
          <path key={`s${i}`} d={`M232 ${rowY(i, 5)} C 300 ${rowY(i, 5)}, 300 200, 352 200`} fill="none" stroke="var(--chart-1)" strokeOpacity="0.4" strokeWidth="1.6" />
        ))}
        {people.map((_, i) => (
          <path key={`p${i}`} d={`M608 200 C 660 200, 660 ${rowY(i, 6)}, 728 ${rowY(i, 6)}`} fill="none" stroke="rgb(var(--site-fg))" strokeOpacity="0.18" strokeWidth="1.6" />
        ))}
        {/* sources */}
        {sources.map((s, i) => (
          <g key={s} transform={`translate(0 ${rowY(i, 5) - 18})`}>
            <rect width="232" height="36" fill="rgb(var(--site-card))" stroke="rgb(var(--site-fg))" strokeOpacity="0.14" />
            <rect x="15" y="15" width="6" height="6" fill="#CFDC5A" />
            <text x="32" y="23" fontSize="13" fill="#D6D6D2" className="light:fill-[#0C0C0C]" fontFamily="var(--font-v2), sans-serif">{s}</text>
          </g>
        ))}
        {/* core */}
        <rect x="352" y="40" width="256" height="320" fill="url(#pd-core)" stroke="var(--chart-1)" strokeOpacity="0.5" />
        <text x="480" y="74" textAnchor="middle" fontSize="15" fontWeight="400" fill="rgb(var(--site-fg))" fontFamily="var(--font-v2), sans-serif">BunonBrain platform</text>
        {modules.map((m, i) => (
          <g key={m} transform={`translate(372 ${92 + i * 36})`}>
            <rect width="216" height="28" fill="rgb(var(--site-fg))" fillOpacity="0.06" stroke="rgb(var(--site-fg))" strokeOpacity="0.12" />
            <text x="12" y="19" fontSize="12.5" fill="rgb(var(--site-fg))" fillOpacity="0.9" fontFamily="var(--font-v2), sans-serif">{m}</text>
          </g>
        ))}
        <text x="480" y="340" textAnchor="middle" fontSize="11" fill="rgb(var(--site-accent))" fontFamily="var(--font-plex-mono), monospace" letterSpacing="1">ROLE-BASED ACCESS · AUDIT LOG</text>
        {/* people */}
        {people.map((p, i) => (
          <g key={p} transform={`translate(728 ${rowY(i, 6) - 18})`}>
            <rect width="232" height="36" fill="rgb(var(--site-card))" stroke="rgb(var(--site-fg))" strokeOpacity="0.14" />
            <text x="16" y="23" fontSize="13" fill="var(--fg-primary)" fontWeight="400" fontFamily="var(--font-v2), sans-serif">{p}</text>
          </g>
        ))}
      </svg>
      <figcaption className="sr-only">Factory data on the left, the BunonBrain platform in the middle, roles on the right.</figcaption>
    </figure>
  );
}

/** Numbered steps on a connecting rail. */
export function Steps({ items, tone = "light" }: { items: { title: string; body: ReactNode }[]; tone?: "light" | "dark" }) {
  return (
    <ol className={cn("grid gap-6", items.length >= 4 ? "md:grid-cols-2 lg:grid-cols-4" : "md:grid-cols-3")}>
      {items.map((s, i) => (
        <li key={s.title} className="relative">
          <div className="flex items-center gap-3">
            <span
              className={cn(
                "inline-flex size-9 shrink-0 items-center justify-center rounded-full font-plexmono text-[0.8rem] font-medium",
                tone === "light" ? "bg-[#CFDC5A] text-[#0C0C0C]" : "bg-site-fg/10 text-brand-marigold-on-dark ring-1 ring-site-fg/15",
              )}
            >
              {String(i + 1).padStart(2, "0")}
            </span>
            <span aria-hidden className={cn("h-px flex-1 bg-gradient-to-r", tone === "light" ? "from-brand-marigold/50 to-brand-border" : "from-brand-marigold-on-dark/40 to-site-fg/15", i === items.length - 1 && "lg:hidden")} />
          </div>
          <h3 className={cn("mt-5 font-heading text-[1.2rem] font-semibold", tone === "light" ? "text-brand-text" : "text-site-fg")}>{s.title}</h3>
          <p className={cn("mt-2 leading-relaxed", tone === "light" ? "text-brand-body" : "text-site-fg/70")}>{s.body}</p>
        </li>
      ))}
    </ol>
  );
}

export function FaqList({ items }: { items: { q: string; a: ReactNode }[] }) {
  return (
    <div className="divide-y divide-brand-border rounded-2xl border border-brand-border bg-white">
      {items.map((f) => (
        <details key={f.q} id={slugify(f.q)} className="group scroll-mt-28 px-6 py-1 [&_summary::-webkit-details-marker]:hidden">
          <summary className="flex min-h-16 cursor-pointer list-none items-center justify-between gap-6 py-4 font-heading text-[1.08rem] font-medium text-brand-text">
            {f.q}
            <span aria-hidden className="relative size-5 shrink-0">
              <span className="absolute left-0 top-1/2 h-px w-5 bg-[#CFDC5A]" />
              <span className="absolute left-1/2 top-0 h-5 w-px bg-[#CFDC5A] transition-transform group-open:scale-y-0" />
            </span>
          </summary>
          <div className="pb-6 pr-10 leading-relaxed text-brand-body">{f.a}</div>
        </details>
      ))}
    </div>
  );
}
