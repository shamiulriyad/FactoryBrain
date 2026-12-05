import Image from "next/image";
import Link from "next/link";
import type { ReactNode } from "react";
import { AlertTriangle, ArrowRight, BadgeCheck, CheckCircle2, HeartPulse, Landmark, PlayCircle, ShieldCheck } from "lucide-react";
import { ButtonLink, Container } from "@/components/site/ui";
import { PLATFORM } from "@/content/site/facts";

/*
 * An alternative homepage hero, kept for later and not used on the site today
 * (the homepage renders HeroProduct). Deep navy with emerald and marigold
 * light, a centred headline, a marigold call to action and one product screen
 * with two floating cards. Styles: .site-hero-dark, .site-hero-grid,
 * .site-hero-accent, .site-hero-stage / .site-hero-screen in globals.css, and
 * the "accent" ButtonLink variant. To use it, render <HeroModern /> in place
 * of the hero <section> in app/(site)/page.tsx.
 */

/** "Explore demo": the interactive demo on this same site. */
const EXPLORE_DEMO_URL = "/explore-demo";

/** A white card floating over the product screen. */
function FloatCard({ children, className = "" }: { children: ReactNode; className?: string }) {
  return (
    <div className={`rounded-2xl border border-white/70 bg-white/95 p-4 text-left shadow-[0_30px_70px_-24px_rgba(5,15,28,0.85)] backdrop-blur-md ${className}`}>{children}</div>
  );
}

/**
 * Visual of HeroModern: one real BunonBrain screen (sample factory data) in an
 * application window, laid back slightly on large screens, with two cards from
 * the product floating at its edges. Decorative only: nothing here is live.
 */
function HeroModernVisual() {
  return (
    <figure className="site-hero-stage relative mx-auto max-w-[70rem]">
      {/* Light behind the screen: emerald in the middle, marigold at the edge. */}
      <div aria-hidden className="pointer-events-none absolute inset-x-[6%] -top-10 bottom-[10%] rounded-[50%] bg-brand-emerald/25 blur-[90px]" />
      <div aria-hidden className="pointer-events-none absolute -right-10 top-1/3 h-56 w-56 rounded-full bg-brand-marigold/25 blur-[80px]" />

      <div className="site-hero-screen relative rounded-[1.25rem] bg-gradient-to-b from-white/35 via-white/10 to-white/[0.03] p-px shadow-[0_60px_140px_-40px_rgba(0,0,0,0.75)]">
        <div className="overflow-hidden rounded-[calc(1.25rem-1px)] bg-brand-navy-deep">
          <div className="flex items-center gap-2 border-b border-white/10 bg-white/[0.04] px-4 py-3">
            <span aria-hidden className="size-2.5 rounded-full bg-white/20" />
            <span aria-hidden className="size-2.5 rounded-full bg-white/20" />
            <span aria-hidden className="size-2.5 rounded-full bg-white/20" />
            <span className="mx-auto inline-flex min-w-0 items-center gap-2 rounded-md bg-white/[0.06] px-3 py-1 font-plexmono text-[0.7rem] text-white/60">
              <ShieldCheck size={12} aria-hidden className="shrink-0 text-[rgb(var(--brand-emerald-on-dark))]" />
              <span className="truncate">BunonBrain · Floor overview</span>
            </span>
            <span aria-hidden className="w-[3.25rem]" />
          </div>
          <Image
            src="/site/screens/overview.jpg"
            alt="BunonBrain floor overview for a garment factory: floor status, lines below target, line efficiency, machines down, pending decisions, the line status board and the morning brief"
            width={1440}
            height={800}
            priority
            sizes="(min-width: 1280px) 1120px, 100vw"
            className="block h-auto w-full"
          />
        </div>
      </div>

      {/* Medical centre: an emergency answered live. */}
      <div className="absolute -right-3 top-[18%] hidden md:block xl:-right-12">
        <FloatCard className="site-float w-[15.5rem]">
          <div className="flex items-center justify-between gap-2">
            <p className="flex items-center gap-2 font-heading text-[0.9rem] font-semibold text-brand-text">
              <HeartPulse size={16} aria-hidden className="text-brand-error" /> Emergency
            </p>
            <span className="inline-flex items-center gap-1.5 rounded-full bg-brand-emerald-light px-2 py-0.5 text-[0.66rem] font-semibold text-[rgb(var(--brand-success-ink))]">
              <span aria-hidden className="size-1.5 rounded-full bg-brand-emerald" /> On scene
            </span>
          </div>
          <p className="mt-2 text-[0.8rem] leading-snug text-brand-body">Sewing floor 2, line 3 · nurse arrived in 4 minutes</p>
          <p className="mt-3 flex items-start gap-1.5 text-[0.72rem] leading-snug text-brand-muted">
            <ShieldCheck size={13} aria-hidden className="mt-px shrink-0 text-brand-emerald" /> Clinical notes stay with the medical team
          </p>
        </FloatCard>
      </div>

      {/* Commercial: an LC check before the bank sees it. */}
      <div className="absolute -left-3 bottom-[14%] hidden sm:block xl:-left-12">
        <FloatCard className="site-float site-float-2 w-[15.5rem]">
          <p className="flex items-center gap-2 font-heading text-[0.9rem] font-semibold text-brand-text">
            <Landmark size={15} aria-hidden className="text-brand-marigold-ink" /> LC check · before the bank
          </p>
          <ul className="mt-3 space-y-1.5 text-[0.78rem] text-brand-body">
            <li className="flex items-center gap-2"><CheckCircle2 size={13} aria-hidden className="shrink-0 text-brand-emerald" /> Currency and buyer match</li>
            <li className="flex items-center gap-2"><CheckCircle2 size={13} aria-hidden className="shrink-0 text-brand-emerald" /> Value within LC + 5%</li>
            <li className="flex items-center gap-2 rounded-md bg-brand-warning/10 px-1.5 py-0.5 text-[rgb(var(--brand-warning-ink))]">
              <AlertTriangle size={13} aria-hidden className="shrink-0" /> Latest shipment date passed
            </li>
          </ul>
        </FloatCard>
      </div>

      <figcaption className="mt-6 text-center font-plexmono text-[0.7rem] text-white/50 lg:mt-14">Floor overview · simulated plant data</figcaption>
    </figure>
  );
}

export function HeroModern() {
  return (
    <section aria-labelledby="hero-title" className="site-hero-dark relative isolate overflow-hidden text-white">
      <div aria-hidden className="site-hero-grid pointer-events-none absolute inset-0" />
      <div aria-hidden className="site-weave pointer-events-none absolute inset-0 opacity-25" />
      <Container wide className="relative pb-16 pt-14 md:pb-24 md:pt-20">
        <div className="site-rise mx-auto max-w-[60rem] text-center">
          <Link
            href="/product/medical-centre"
            className="group inline-flex items-center gap-2.5 rounded-full border border-white/15 bg-white/[0.06] py-1 pl-1 pr-3.5 text-[0.86rem] text-white/80 backdrop-blur transition-colors hover:border-white/30 hover:text-white"
          >
            <span className="rounded-full bg-brand-marigold-on-dark px-2.5 py-0.5 font-plexmono text-[0.66rem] font-semibold uppercase tracking-[0.12em] text-brand-navy-deep">New</span>
            Medical centre &amp; worker health
            <ArrowRight size={14} aria-hidden className="transition-transform group-hover:translate-x-0.5" />
          </Link>
          <h1 id="hero-title" className="mt-7 font-heading text-[2.7rem] font-semibold leading-[1.03] tracking-[-0.035em] sm:text-[3.6rem] lg:text-[4.4rem]">
            One operating system for the whole <span className="site-hero-accent">garment floor.</span>
          </h1>
          <p className="mx-auto mt-6 max-w-[44rem] text-[1.08rem] leading-[1.7] text-[rgb(var(--brand-body-on-dark))] md:text-[1.2rem]">
            Production, quality, merchandising, LC and bank documents, compliance, purchasing, attendance and the medical
            centre in one system, with the factory inbox and AI working alongside the people who decide.
          </p>
          <div className="mt-9 flex flex-wrap items-center justify-center gap-3">
            <ButtonLink href="/demo" size="lg" variant="accent" arrow>
              Request a demo
            </ButtonLink>
            <ButtonLink href={EXPLORE_DEMO_URL} size="lg" variant="onDark">
              Explore the live demo
            </ButtonLink>
            <Link href="#demo-video" className="inline-flex min-h-12 items-center gap-2 px-3 text-[1rem] font-medium text-white/80 transition-colors hover:text-white">
              <PlayCircle size={20} aria-hidden className="text-brand-marigold-on-dark" />
              Watch the demo
            </Link>
          </div>
          <ul className="mx-auto mt-10 flex max-w-[48rem] flex-wrap justify-center gap-x-7 gap-y-3 text-[0.9rem] text-[rgb(var(--brand-muted-on-dark))]">
            {[`${PLATFORM.roles} roles`, `${PLATFORM.documentTypes} factory documents`, "Every decision audited", "Built for Bangladesh"].map((t) => (
              <li key={t} className="inline-flex items-center gap-2 whitespace-nowrap">
                <BadgeCheck size={16} aria-hidden className="shrink-0 text-[rgb(var(--brand-emerald-on-dark))]" />
                {t}
              </li>
            ))}
          </ul>
        </div>
        <div className="site-rise site-rise-2 mt-14 md:mt-20">
          <HeroModernVisual />
        </div>
      </Container>
    </section>
  );
}
