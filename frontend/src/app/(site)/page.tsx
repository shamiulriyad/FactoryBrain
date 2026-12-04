import Link from "next/link";
import {
  AlertTriangle,
  ArrowRight,
  BadgeCheck,
  Box,
  CheckCircle2,
  Clock3,
  FileSpreadsheet,
  HeartPulse,
  Landmark,
  Lock,
  MonitorSmartphone,
  PlayCircle,
  ScrollText,
  ShieldCheck,
  Users2,
  Workflow,
} from "lucide-react";
import { ButtonLink, Card, CheckList, Container, CtaBand, Eyebrow, IconTile, Section, SectionHeader, StatusBadge } from "@/components/site/ui";
import { FaqList, PlatformDiagram, ScreenFrame, Steps } from "@/components/site/visuals";
import { HeroProduct } from "@/components/site/HeroProduct";
import { DemoVideo } from "@/components/site/DemoVideo";
import { getDemoVideo } from "@/lib/site/demoVideo";
import { FAQS } from "@/content/site/faqs";
import { MARKET, PLATFORM, ROLE_GROUPS } from "@/content/site/facts";
import { MODULES, type IconName } from "@/content/site/modules";
import { SOLUTIONS } from "@/content/site/solutions";
import { pageMeta } from "@/lib/site/seo";

export const metadata = pageMeta({
  title: "Home",
  description:
    "BunonBrain is the operations and documentation system for Bangladesh's garment factories: production planning, live floor and machine monitoring, quality, merchandising, 71 factory documents with LC and bank checks, compliance, procurement and accounts, the factory email inbox, approvals, workforce records and the factory medical centre in one role-based platform.",
  path: "/",
});

/** "Explore demo": the interactive demo's sign-in on this same site (its data lives in a separate demo database). */
const EXPLORE_DEMO_URL = "/explore-demo";

const FACTS = [
  { icon: Users2, title: `${PLATFORM.roles} roles`, body: "One for every desk of the plant, from Super Admin to Worker, scoped by factory and line." },
  { icon: ScrollText, title: "Every decision audited", body: "Approvals, documents and access changes go to an append-only log." },
  { icon: Box, title: "Starts with your records", body: "Documents, mail, output files and photos. Sensors and cameras when you are ready." },
  { icon: MonitorSmartphone, title: "Runs in a browser", body: "Nothing to install for the office or the floor." },
];

const CHALLENGES = [
  { title: "Information arrives after the hour is lost", body: "A stopped machine or a pile of bundles is noticed on a floor walk and reported at the end of the shift." },
  { title: "Plans drift from the floor", body: "Plans live in spreadsheets and are compared with actual output days later, when it is too late to rebalance." },
  { title: "The same data typed ten times", body: "Style, PO, quantity and colour breakdown are retyped from the PO into the BOM, booking, plan, invoice and packing list." },
  { title: "Hours lost in the inbox", body: "Buyer, supplier and bank mail is read, its attachments opened and copied into spreadsheets by hand, every day." },
  { title: "Small mismatches stop payments", body: "An invoice that disagrees with the LC, or documents presented late, and the bank raises a discrepancy." },
  { title: "Decisions and deadlines leave no record", body: "Approvals happen verbally, licenses lapse unnoticed, and nobody can say later who decided and why." },
];

const LIVE: { icon: IconName; title: string; body: string; href: string }[] = [
  { icon: "layers", title: "Live floor map", body: "Every production floor with its people, machines, open alerts and an OK / Watch / Act status.", href: "/product/floor-map-brain" },
  { icon: "camera", title: "Monitoring room & camera AI", body: "Cameras, devices and alerts as they happen; camera frames checked for people, helmets and vests.", href: "/product/monitoring-camera-ai" },
  { icon: "cpu", title: "Machines over MQTT", body: "Sensors and piece counters show each machine running, idle, stopped or in error, with real counts.", href: "/product/machine-monitoring" },
  { icon: "brain", title: "Factory Brain", body: "Floors, lines, machines, orders, buyers and risks drawn as one connected map.", href: "/product/floor-map-brain" },
];

/** The paperwork modules: where small mistakes become real costs. */
const PAPERWORK: { icon: IconName; title: string; body: string; href: string }[] = [
  { icon: "bank", title: "Commercial, LC & banking", body: "Invoices, shipments, BTB LCs and bills of exchange checked against the LC as amended, before the bank sees them.", href: "/product/commercial-lc" },
  { icon: "mail", title: "Email inbox & AI replies", body: "Mail read for you; an attachment becomes a draft document in one click; replies drafted for a person to send.", href: "/product/email-inbox" },
  { icon: "receipt", title: "Procurement, store & accounts", body: "Approved suppliers, supplier POs, goods received and bills matched three ways before payment.", href: "/product/procurement-accounts" },
  { icon: "badge", title: "Compliance & licenses", body: "Reminders 30, 15 and 7 days before a license expires; fire drills, audits and training on record.", href: "/product/compliance-licenses" },
];

/** An illustration of an emergency handled in the medical centre (sample data, not a live record). */
const EMERGENCY: { time: string; text: string }[] = [
  { time: "10:42", text: "Reported by the line 3 supervisor: a worker fainted at the machine" },
  { time: "10:43", text: "Acknowledged by the nurse on duty" },
  { time: "10:47", text: "Nurse on scene; vital signs recorded" },
  { time: "11:05", text: "Treated on site; resting at the medical centre" },
  { time: "11:06", text: "Closed with a note and a follow-up visit tomorrow" },
];

/** An illustration of a pre-submission check (sample data, not a live result). */
const CHECKS: { ok: boolean; text: string }[] = [
  { ok: true, text: "Currency matches the LC (USD)" },
  { ok: true, text: "Buyer matches the LC applicant" },
  { ok: true, text: "Value within the LC + 5% tolerance, amendment 01 applied" },
  { ok: true, text: "Packing list total matches the invoice" },
  { ok: false, text: "Shipped after the latest shipment date: amend the LC before presenting" },
];

const WHY = [
  { icon: Workflow, title: "People decide, software proposes", body: "Agents, vision models and AI drafts recommend. An authorised person approves, and the decision is recorded." },
  { icon: ShieldCheck, title: "Access that matches the org chart", body: `${PLATFORM.roles} roles, factory and line scope enforced by the server on every request; each factory's data kept apart.` },
  { icon: HeartPulse, title: "Health records stay with the medical team", body: "Clinical records open only to medical roles, administrators included, and every opening is logged. Management sees anonymised counts." },
  { icon: ScrollText, title: "Numbers you can trace", body: "Efficiency, WIP, DHU, stock and LC positions calculated from records, with nothing estimated or filled in." },
];

const LOCAL = [
  { icon: Landmark, title: "Bangladesh's export paperwork", body: "Export and BTB LCs with the 75% limit, UD / UP, EXP, GRN, AQL and packing lists, as plants file them." },
  { icon: Clock3, title: "Dhaka time by default", body: "Work dates, lateness and overtime follow each factory's time zone." },
  { icon: FileSpreadsheet, title: "Local rules built in", body: "Minimum wage and house rent checks on appointment letters, adolescent workers flagged, license types of the sector." },
  { icon: BadgeCheck, title: "Roles of an RMG plant", body: "Merchandiser, commercial, procurement, accounts, store, QC, compliance, HR, IE, maintenance, security, the medical centre and management." },
];

export default async function HomePage() {
  // The demo video is a setting (Administration → Website), not code.
  const video = await getDemoVideo();
  const available = MODULES.filter((m) => m.status === "available");
  const stats = [
    { value: String(available.length), label: "modules in production", note: "each with its status on its page" },
    { value: String(PLATFORM.roles), label: "roles", note: "one for every desk of the plant" },
    { value: String(PLATFORM.documentTypes), label: "factory documents", note: "generated or checked from your records" },
    { value: String(PLATFORM.documentDepartments), label: "departments covered", note: "from production to commercial and accounts" },
  ];

  return (
    <>
      {/* 1 · Hero */}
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
            <HeroProduct />
          </div>
        </Container>
      </section>

      {/* 2 · Numbers */}
      <section aria-label="BunonBrain in numbers" className="border-b border-brand-border bg-white">
        <Container wide>
          <dl className="grid grid-cols-2 divide-brand-border lg:grid-cols-4 lg:divide-x">
            {stats.map((s, i) => (
              <div key={s.label} className={`px-2 py-9 sm:px-6 ${i % 2 === 1 ? "border-l border-brand-border lg:border-l-0" : ""} ${i >= 2 ? "border-t border-brand-border lg:border-t-0" : ""}`}>
                <dt className="sr-only">{s.label}</dt>
                <dd>
                  <span className="font-heading text-[2.6rem] font-semibold leading-none tracking-[-0.03em] text-brand-marigold-ink md:text-[3.1rem]">{s.value}</span>
                  <span className="mt-2 block font-heading text-[1.02rem] font-semibold text-brand-text">{s.label}</span>
                  <span className="mt-0.5 block text-[0.88rem] text-brand-muted">{s.note}</span>
                </dd>
              </div>
            ))}
          </dl>
        </Container>
      </section>

      {/* 3 · The market */}
      <section aria-labelledby="market-title" className="site-on-dark relative overflow-hidden bg-brand-navy-deep py-16 text-white md:py-20">
        <div aria-hidden className="site-weave pointer-events-none absolute inset-0 opacity-40" />
        <Container wide className="relative grid items-center gap-12 lg:grid-cols-[minmax(0,0.9fr)_minmax(0,1.1fr)]">
          <div>
            <Eyebrow>The industry we build for</Eyebrow>
            <h2 id="market-title" className="mt-3 font-heading text-[2rem] font-semibold leading-[1.1] tracking-[-0.02em] sm:text-[2.4rem]">
              Bangladesh&apos;s biggest industry still runs on spreadsheets and email.
            </h2>
            <p className="mt-5 max-w-[34rem] text-[1.05rem] leading-relaxed text-white/75">
              Garments earn four of every five export dollars, yet digital adoption across the sector remains low. Every
              factory moves tens of millions of dollars a year through documents where one small mistake is costly.
            </p>
            <Link href="/about#market" className="mt-6 inline-flex items-center gap-1 text-[0.92rem] font-medium text-[rgb(var(--brand-emerald-on-dark))] underline-offset-4 hover:underline">
              The market and our sources <ArrowRight size={14} aria-hidden />
            </Link>
          </div>
          <dl className="grid grid-cols-2 gap-4">
            {MARKET.map((m) => (
              <div key={m.label} className="rounded-2xl border border-white/10 bg-white/[0.04] p-6">
                <dt className="sr-only">{m.label}</dt>
                <dd>
                  <span className="font-heading text-[2.2rem] font-semibold leading-none tracking-[-0.02em] text-brand-marigold-on-dark">{m.value}</span>
                  <span className="mt-2 block font-heading text-[1rem] font-semibold">{m.label}</span>
                  <span className="mt-1 block text-[0.85rem] text-white/60">{m.note}</span>
                </dd>
              </div>
            ))}
          </dl>
        </Container>
      </section>

      {/* 4 · Demo video (set under Administration → Website) */}
      <section id="demo-video" aria-labelledby="video-title" className="relative overflow-hidden border-b border-brand-border bg-brand-offwhite py-20 md:py-24">
        <div aria-hidden className="site-grid pointer-events-none absolute inset-0 opacity-70" />
        <Container wide className="relative">
          <SectionHeader
            id="video-title"
            eyebrow="Product demo"
            title="See BunonBrain at work."
            lead="A short walkthrough of BunonBrain on a running garment plant: planning, the floor, quality, documents and the people who run them, in one system."
            align="center"
          />
          <div className="relative mx-auto mt-12 max-w-[60rem]">
            <div aria-hidden className="absolute -inset-4 -z-0 rounded-[1.75rem] bg-gradient-to-br from-brand-emerald-light/80 via-transparent to-brand-marigold-light blur-xl" />
            <div className="relative rounded-[1.25rem] border border-brand-border bg-white p-2 shadow-[0_30px_80px_-30px_rgba(16,38,61,0.45)] sm:p-3">
              <DemoVideo videoId={video?.videoId} title={video?.title} />
            </div>
          </div>
          <div className="mt-10 flex flex-wrap justify-center gap-3">
            <ButtonLink href="/demo" arrow>
              Request a live demo
            </ButtonLink>
            <ButtonLink href="/how-it-works" variant="secondary">
              How it works
            </ButtonLink>
          </div>
        </Container>
      </section>

      {/* 5 · Introduction */}
      <section aria-labelledby="intro-title" className="border-b border-brand-border bg-white py-16 md:py-20">
        <Container wide className="grid gap-12 lg:grid-cols-[minmax(0,1fr)_minmax(0,1.6fr)]">
          <div>
            <Eyebrow>Introducing BunonBrain</Eyebrow>
            <h2 id="intro-title" className="mt-3 font-heading text-[1.9rem] font-semibold leading-tight tracking-[-0.02em] text-brand-text md:text-[2.3rem]">
              Built around how a Bangladeshi garment plant actually works.
            </h2>
            <div aria-hidden className="site-thread mt-7 w-20" />
          </div>
          <div>
            <p className="text-[1.08rem] leading-[1.8] text-brand-body">
              From the buyer&apos;s first email to the bank&apos;s last payment, a plant generates the information it needs to
              run well, but it rarely reaches the right person in time, and the same figures are typed again and again.
              BunonBrain is one system for that information: orders, lines, machines, inspections, documents, suppliers,
              mail, people and their health care, each visible to the roles responsible for them.
            </p>
            <ul className="mt-10 grid gap-6 sm:grid-cols-2">
              {FACTS.map((f, i) => (
                <li key={f.title} className="flex gap-4">
                  <span
                    aria-hidden
                    className={`inline-flex size-10 shrink-0 items-center justify-center rounded-lg ring-1 ${i % 2 === 0 ? "bg-brand-offwhite text-brand-navy ring-brand-border" : "bg-brand-marigold-light text-brand-marigold-ink ring-brand-marigold/20"}`}
                  >
                    <f.icon size={19} strokeWidth={1.8} />
                  </span>
                  <div>
                    <p className="font-heading text-[1.05rem] font-semibold text-brand-text">{f.title}</p>
                    <p className="mt-1 text-[0.95rem] leading-relaxed text-brand-body">{f.body}</p>
                  </div>
                </li>
              ))}
            </ul>
          </div>
        </Container>
      </section>

      {/* 6 · Challenges */}
      <Section tone="off" label="challenges-title">
        <Container wide>
          <SectionHeader
            id="challenges-title"
            eyebrow="The challenge"
            title="Garment factories run on information that arrives late, and is typed twice."
            lead="Bangladesh's RMG plants work to tight buyer deadlines with thin margins. The problems below are common, and each one costs output, quality, money or a shipment date."
          />
          <div className="mt-14 grid gap-5 md:grid-cols-2 lg:grid-cols-3">
            {CHALLENGES.map((c, i) => (
              <div key={c.title} className="relative flex gap-5 overflow-hidden rounded-2xl border border-brand-border bg-white p-7">
                <span aria-hidden className="absolute inset-y-0 left-0 w-1 bg-gradient-to-b from-brand-marigold to-brand-marigold/0" />
                <span className="font-heading text-[1.6rem] font-semibold leading-none text-brand-marigold-ink">{String(i + 1).padStart(2, "0")}</span>
                <div>
                  <h3 className="font-heading text-[1.15rem] font-semibold leading-snug text-brand-text">{c.title}</h3>
                  <p className="mt-2 leading-relaxed text-brand-body">{c.body}</p>
                </div>
              </div>
            ))}
          </div>
        </Container>
      </Section>

      {/* 7 · Paperwork that costs money */}
      <Section label="paper-title" className="overflow-hidden">
        <Container wide>
          <div className="grid items-center gap-14 lg:grid-cols-[minmax(0,1fr)_minmax(0,1fr)]">
            <div>
              <SectionHeader
                id="paper-title"
                eyebrow="Documents, commercial & compliance"
                title="Catch the mistake in the factory, not at the bank."
                lead={`${PLATFORM.documentTypes} factory documents in ${PLATFORM.documentDepartments} departments, checked against each other while they can still be fixed.`}
              />
              <CheckList
                className="mt-8"
                items={[
                  "Invoice, packing list and shipment checked against the LC and its accepted amendments",
                  "Supplier bill matched to the supplier PO and the goods received before payment",
                  "Salary sheet checked against the approved payroll input",
                  "Goods at the gate checked against an approved gate pass",
                  "Reminders before licenses expire and maintenance falls due",
                ]}
              />
              <div className="mt-8 flex flex-wrap gap-3">
                <ButtonLink href="/solutions/commercial-compliance" arrow>
                  Commercial & compliance
                </ButtonLink>
                <ButtonLink href="/product/document-automation" variant="secondary">
                  All documents
                </ButtonLink>
              </div>
            </div>
            <figure className="relative">
              <div aria-hidden className="absolute -inset-6 -z-0 rounded-[2rem] bg-gradient-to-br from-brand-marigold-light/90 via-white/0 to-brand-emerald-light/80 blur-2xl" />
              <div className="relative rounded-2xl border border-brand-border bg-white p-6 shadow-[0_30px_80px_-35px_rgba(16,38,61,0.45)] sm:p-7">
                <div className="flex items-start justify-between gap-4 border-b border-brand-border pb-4">
                  <div>
                    <p className="font-plexmono text-[0.7rem] uppercase tracking-[0.14em] text-brand-muted">Before submission</p>
                    <p className="mt-1 font-heading text-[1.1rem] font-semibold text-brand-text">Commercial invoice INV-2412 · LC 0457</p>
                  </div>
                  <span className="inline-flex shrink-0 items-center gap-1 rounded-full border border-brand-warning/40 bg-brand-warning/10 px-2.5 py-0.5 font-plexmono text-[0.68rem] uppercase tracking-[0.08em] text-[rgb(var(--brand-warning-ink))]">
                    1 warning
                  </span>
                </div>
                <ul className="mt-4 space-y-3">
                  {CHECKS.map((c) => (
                    <li key={c.text} className={`flex gap-3 rounded-xl px-3 py-2.5 ${c.ok ? "" : "bg-brand-warning/10"}`}>
                      {c.ok ? (
                        <CheckCircle2 size={18} aria-hidden className="mt-0.5 shrink-0 text-brand-emerald" />
                      ) : (
                        <AlertTriangle size={18} aria-hidden className="mt-0.5 shrink-0 text-[rgb(var(--brand-warning-ink))]" />
                      )}
                      <span className="text-[0.95rem] leading-snug text-brand-body">
                        <span className="sr-only">{c.ok ? "Passed: " : "Warning: "}</span>
                        {c.text}
                      </span>
                    </li>
                  ))}
                </ul>
              </div>
              <figcaption className="mt-3 text-center text-[0.82rem] text-brand-muted">Illustration with sample data · checks run every time the document is saved</figcaption>
            </figure>
          </div>
          <div className="mt-16 grid gap-4 md:grid-cols-2 lg:grid-cols-4">
            {PAPERWORK.map((p, i) => (
              <Card key={p.title} href={p.href} className="flex flex-col p-6">
                <IconTile name={p.icon} tone={i % 2 === 0 ? "warm" : "light"} />
                <h3 className="mt-5 font-heading text-[1.08rem] font-semibold text-brand-text">{p.title}</h3>
                <p className="mt-2 flex-1 text-[0.92rem] leading-relaxed text-brand-body">{p.body}</p>
                <span className="mt-5 inline-flex items-center gap-1 text-[0.88rem] font-medium text-brand-emerald-ink">
                  Learn more <ArrowRight size={14} aria-hidden className="transition-transform group-hover:translate-x-0.5" />
                </span>
              </Card>
            ))}
          </div>
        </Container>
      </Section>

      {/* 8 · Solutions */}
      <Section tone="off" label="solutions-title">
        <Container wide>
          <div className="flex flex-wrap items-end justify-between gap-6">
            <SectionHeader id="solutions-title" eyebrow="Our solutions" title={`One platform, ${SOLUTIONS.length} outcomes.`} lead="Each solution combines the modules a part of the plant needs." />
            <ButtonLink href="/solutions" variant="secondary" arrow>
              All solutions
            </ButtonLink>
          </div>
          <div className="mt-12 grid gap-5 sm:grid-cols-2 lg:grid-cols-3">
            {SOLUTIONS.map((s) => (
              <Card key={s.slug} href={`/solutions/${s.slug}`} className="flex flex-col p-6">
                <IconTile name={s.icon} />
                <h3 className="mt-5 font-heading text-[1.1rem] font-semibold leading-snug text-brand-text">{s.name}</h3>
                <p className="mt-2 flex-1 text-[0.92rem] leading-relaxed text-brand-body">{s.short}</p>
                <span className="mt-5 inline-flex items-center gap-1 text-[0.88rem] font-medium text-brand-emerald-ink">
                  Learn more <ArrowRight size={14} aria-hidden className="transition-transform group-hover:translate-x-0.5" />
                </span>
              </Card>
            ))}
          </div>
        </Container>
      </Section>

      {/* 9 · Live from the floor */}
      <Section tone="warm" label="live-title" className="overflow-hidden">
        <Container wide>
          <SectionHeader
            id="live-title"
            eyebrow="Live from the floor"
            title="See the building, the machines and the cameras in one place."
            lead="Status is rolled up from real records: alerts, machine sensors, piece counters and attendance. Simulated data is always labelled and never sets a status."
          />
          <div className="mt-14 grid items-start gap-10 lg:grid-cols-[minmax(0,1.25fr)_minmax(0,0.75fr)]">
            <ScreenFrame src="/site/screens/floor-map.jpg" alt="BunonBrain live floor map: three production floors with status, checked-in workers, machines, open alerts and cameras" caption="Live floor map · sample factory data" />
            <ul className="grid gap-4">
              {LIVE.map((l) => (
                <li key={l.title}>
                  <Link href={l.href} className="group flex gap-4 rounded-2xl border border-brand-border bg-white/90 p-5 transition-[border-color,box-shadow] hover:border-brand-marigold/40 hover:shadow-[0_12px_32px_-16px_rgba(180,83,9,0.35)]">
                    <IconTile name={l.icon} tone="warm" />
                    <div>
                      <h3 className="font-heading text-[1.05rem] font-semibold text-brand-text">{l.title}</h3>
                      <p className="mt-1 text-[0.93rem] leading-relaxed text-brand-body">{l.body}</p>
                      <span className="mt-2 inline-flex items-center gap-1 text-[0.85rem] font-medium text-brand-emerald-ink">
                        Learn more <ArrowRight size={13} aria-hidden className="transition-transform group-hover:translate-x-0.5" />
                      </span>
                    </div>
                  </Link>
                </li>
              ))}
            </ul>
          </div>
          <div className="mt-12 grid gap-8 md:grid-cols-2">
            <ScreenFrame src="/site/screens/brain.jpg" alt="Factory Brain graph linking floors, lines, machines, orders, buyers, styles and targets" caption="Factory Brain · sample factory data" />
            <ScreenFrame src="/site/screens/monitoring.jpg" alt="Monitoring room with cameras, devices, active alerts and a live event feed, simulated events labelled" caption="Monitoring room · simulated events are labelled" />
          </div>
        </Container>
      </Section>

      {/* 10 · Capabilities */}
      <Section tone="off" label="capabilities-title">
        <Container wide>
          <div className="flex flex-wrap items-end justify-between gap-6">
            <SectionHeader
              id="capabilities-title"
              eyebrow="Product capabilities"
              title="What BunonBrain does today."
              lead="Every module is labelled with its status, so you know exactly what is available and what is planned."
            />
            <ButtonLink href="/product/features" variant="secondary" arrow>
              See all features
            </ButtonLink>
          </div>
          <div className="mt-12 grid gap-4 md:grid-cols-2 lg:grid-cols-3 xl:grid-cols-4">
            {available.map((m, i) => (
              <Card key={m.slug} href={`/product/${m.slug}`} className="p-6">
                <div className="flex items-start justify-between gap-4">
                  <IconTile name={m.icon} tone={i % 4 === 3 ? "warm" : "light"} />
                  <StatusBadge status={m.status} />
                </div>
                <h3 className="mt-5 font-heading text-[1.08rem] font-semibold text-brand-text">{m.name}</h3>
                <p className="mt-2 text-[0.92rem] leading-relaxed text-brand-body">{m.short}</p>
              </Card>
            ))}
          </div>
        </Container>
      </Section>

      {/* 11 · Roles */}
      <Section tone="mint" label="roles-title">
        <Container wide>
          <div className="grid gap-12 lg:grid-cols-[minmax(0,0.8fr)_minmax(0,1.2fr)]">
            <div>
              <SectionHeader
                id="roles-title"
                eyebrow="A desk for every role"
                title={`${PLATFORM.roles} roles, each with its own menu and home page.`}
                lead="People see and do what their job requires and nothing more. Preparers prepare, approvers approve, and nobody approves their own work."
              />
              <ButtonLink href="/product/access-control" variant="link" arrow className="mt-6">
                Role-based access control
              </ButtonLink>
            </div>
            <div className="grid gap-4 sm:grid-cols-2">
              {ROLE_GROUPS.map((g) => (
                <div key={g.group} className="rounded-2xl border border-brand-emerald/15 bg-white/90 p-5">
                  <p className="font-plexmono text-[0.7rem] uppercase tracking-[0.14em] text-brand-emerald-ink">{g.group}</p>
                  <ul className="mt-3 flex flex-wrap gap-2">
                    {g.roles.map((r) => (
                      <li key={r} className="rounded-full border border-brand-border bg-brand-offwhite px-3 py-1 text-[0.85rem] text-brand-text">
                        {r}
                      </li>
                    ))}
                  </ul>
                </div>
              ))}
            </div>
          </div>
        </Container>
      </Section>

      {/* 12 · How it works */}
      <Section label="how-title">
        <Container wide>
          <SectionHeader id="how-title" eyebrow="How it works" title="From the records you keep to decisions you can stand behind." align="center" />
          <div className="mt-14 rounded-3xl border border-brand-border bg-brand-offwhite p-4 sm:p-8">
            <PlatformDiagram />
          </div>
          <div className="mt-16">
            <Steps
              items={[
                { title: "Connect", body: "Start with mail, documents, output records and inspection photos. Add sensors, counters and cameras when you are ready." },
                { title: "See", body: "Floor, line, machine, quality, order and document status are calculated from those records and shared by role." },
                { title: "Decide", body: "Checks, agents and AI drafts propose; authorised people approve or reject, by risk." },
                { title: "Record", body: "Decisions and access changes are written to an audit log that can't be edited." },
              ]}
            />
          </div>
          <div className="mt-12 text-center">
            <ButtonLink href="/how-it-works" variant="link" arrow>
              Read how BunonBrain works
            </ButtonLink>
          </div>
        </Container>
      </Section>

      {/* 13 · Workforce */}
      <Section tone="off" label="workforce-title">
        <Container wide className="grid items-center gap-14 lg:grid-cols-[minmax(0,0.9fr)_minmax(0,1.1fr)]">
          <div>
            <SectionHeader
              id="workforce-title"
              eyebrow="Workforce and attendance"
              title="People are the plant. Their records belong next to the lines they run."
              lead="Worker profiles, workstation assignments, attendance, leave, overtime and HR letters live in the same system as production, under the same access rules."
            />
            <CheckList
              className="mt-8"
              items={[
                "Worker register with employment details visible only to permitted roles",
                "RFID check-in and check-out, shifts, breaks and holidays",
                "Overtime requested and approved; leave recorded as approved documents",
                "Appointment letters, ID cards and service books filled from the register",
                "A Workforce hub with headcount, today's attendance and performance",
              ]}
            />
            <div className="mt-8 flex flex-wrap gap-3">
              <ButtonLink href="/product/workforce" arrow>
                Workforce management
              </ButtonLink>
              <ButtonLink href="/product/attendance-shifts" variant="secondary">
                Attendance & shifts
              </ButtonLink>
            </div>
          </div>
          <ScreenFrame
            src="/site/screens/workforce.jpg"
            alt="BunonBrain Workforce hub: active workers, present today, overtime awaiting approval and headcount by department and line"
            caption="Workforce hub · sample factory data"
          />
        </Container>
      </Section>

      {/* 14 · Worker health */}
      <Section label="health-title" className="overflow-hidden">
        <Container wide className="grid items-center gap-14 lg:grid-cols-[minmax(0,1fr)_minmax(0,1fr)]">
          <div>
            <SectionHeader
              id="health-title"
              eyebrow="Medical centre & worker health"
              title="A factory clinic that answers in minutes and keeps health private."
              lead={`Emergencies, visits, medicines, checkups and referrals in the same system as the floor, with ${PLATFORM.medicalRoles} medical roles and clinical records open only to the medical team.`}
            />
            <CheckList
              className="mt-8"
              items={[
                "Emergencies raised from the floor and answered live, with a manual procedure if the connection drops",
                "Visits with vital signs and triage; prescriptions with allergy warnings",
                "Medicine store dispensed first-expiry-first-out, with expiry and low-stock alerts",
                "Checkup campaigns, hospital referrals and follow-ups tracked to the end",
                "Occupational injuries, welfare complaints and Bangla-first health awareness",
                "A Bangla-first health page for every worker, and anonymised reports for management",
              ]}
            />
            <div className="mt-8 flex flex-wrap gap-3">
              <ButtonLink href="/product/medical-centre" arrow>
                Medical centre
              </ButtonLink>
              <ButtonLink href="/solutions/worker-health-safety" variant="secondary">
                Worker health & safety
              </ButtonLink>
            </div>
          </div>
          <figure className="relative">
            <div aria-hidden className="absolute -inset-6 -z-0 rounded-[2rem] bg-gradient-to-br from-brand-emerald-light/90 via-white/0 to-brand-marigold-light/70 blur-2xl" />
            <div className="relative rounded-2xl border border-brand-border bg-white p-6 shadow-[0_30px_80px_-35px_rgba(16,38,61,0.45)] sm:p-7">
              <div className="flex items-start justify-between gap-4 border-b border-brand-border pb-4">
                <div>
                  <p className="font-plexmono text-[0.7rem] uppercase tracking-[0.14em] text-brand-muted">Emergency · fainting</p>
                  <p className="mt-1 font-heading text-[1.1rem] font-semibold text-brand-text">EM-0412 · Sewing floor 2, line 3</p>
                </div>
                <span className="inline-flex shrink-0 items-center gap-1 rounded-full border border-brand-emerald/30 bg-brand-emerald-light px-2.5 py-0.5 font-plexmono text-[0.68rem] uppercase tracking-[0.08em] text-brand-emerald-ink">
                  Closed
                </span>
              </div>
              <ol className="mt-4 space-y-3">
                {EMERGENCY.map((e) => (
                  <li key={e.time} className="flex gap-3 px-1">
                    <span className="mt-0.5 w-11 shrink-0 font-plexmono text-[0.8rem] text-brand-muted">{e.time}</span>
                    <CheckCircle2 size={18} aria-hidden className="mt-0.5 shrink-0 text-brand-emerald" />
                    <span className="text-[0.95rem] leading-snug text-brand-body">{e.text}</span>
                  </li>
                ))}
              </ol>
              <p className="mt-5 flex items-center gap-2 rounded-xl bg-brand-offwhite px-3 py-2.5 text-[0.88rem] text-brand-body">
                <Lock size={15} aria-hidden className="shrink-0 text-brand-navy" />
                Clinical notes are visible to the medical team only.
              </p>
            </div>
            <figcaption className="mt-3 text-center text-[0.82rem] text-brand-muted">Illustration with sample data · the timeline follows the emergency as it is handled</figcaption>
          </figure>
        </Container>
      </Section>

      {/* 15 · Factory operations */}
      <Section tone="navy" label="ops-title" className="overflow-hidden">
        <div aria-hidden className="site-weave pointer-events-none absolute inset-0 opacity-50" />
        <Container wide className="relative grid items-center gap-14 lg:grid-cols-[minmax(0,1.1fr)_minmax(0,0.9fr)]">
          <ScreenFrame src="/site/screens/overview.jpg" alt="BunonBrain overview with floor status, key measures and the line status board" caption="" className="order-last lg:order-first" />
          <div>
            <Eyebrow>Factory operations</Eyebrow>
            <h2 id="ops-title" className="mt-3 font-heading text-[2rem] font-semibold leading-[1.1] tracking-[-0.02em] sm:text-[2.5rem]">
              Every line, every alert, one shared view.
            </h2>
            <p className="mt-5 text-[1.08rem] leading-relaxed text-white/75">
              The line board shows efficiency against target, WIP and non-productive time for each line. Alerts are stored
              by the server and pushed to every open screen, and a short morning brief ranks the day&apos;s issues.
            </p>
            <CheckList
              tone="dark"
              className="mt-8"
              items={[
                "Line status flagged on track, watch or critical",
                "Real-time floor alerts shared across the team",
                "Machine states and piece counts from sensors over MQTT",
                "Breakdowns with their cause and preventive maintenance reminders",
                "A morning brief of top issues and pending decisions",
              ]}
            />
            <div className="mt-9 flex flex-wrap gap-3">
              <ButtonLink href="/solutions/factory-operations" arrow>
                Factory operations
              </ButtonLink>
              <ButtonLink href="/how-it-works" variant="onDark">
                How it works
              </ButtonLink>
            </div>
          </div>
        </Container>
      </Section>

      {/* 16 · Made for Bangladesh */}
      <Section tone="warm" label="local-title">
        <Container wide className="grid items-center gap-12 lg:grid-cols-[minmax(0,0.85fr)_minmax(0,1.15fr)]">
          <div>
            <Eyebrow>Made for Bangladesh</Eyebrow>
            <h2 id="local-title" className="mt-3 font-heading text-[2rem] font-semibold leading-[1.1] tracking-[-0.02em] text-brand-text sm:text-[2.5rem]">
              <i>Bunon</i> means weaving.
              <span className="block text-brand-emerald-ink">The brain is the people who run the floor.</span>
            </h2>
            <p className="mt-5 max-w-[34rem] text-[1.05rem] leading-relaxed text-brand-body">
              BunonBrain is designed around a Bangladeshi export plant: knit and woven lines, cutting and finishing sections,
              a commercial desk working with banks, buyer documents and a workforce in the thousands.
            </p>
            <p className="mt-6 font-plexmono text-[0.78rem] uppercase tracking-[0.16em] text-brand-marigold-ink">Smart Workforce. Stronger RMG.</p>
          </div>
          <ul className="grid gap-4 sm:grid-cols-2">
            {LOCAL.map((l) => (
              <li key={l.title} className="rounded-2xl border border-brand-marigold/20 bg-white/90 p-6">
                <span aria-hidden className="inline-flex size-10 items-center justify-center rounded-lg bg-brand-marigold-light text-brand-marigold-ink ring-1 ring-brand-marigold/20">
                  <l.icon size={19} strokeWidth={1.8} />
                </span>
                <h3 className="mt-4 font-heading text-[1.05rem] font-semibold text-brand-text">{l.title}</h3>
                <p className="mt-1.5 text-[0.93rem] leading-relaxed text-brand-body">{l.body}</p>
              </li>
            ))}
          </ul>
        </Container>
      </Section>

      {/* 17 · Why BunonBrain */}
      <Section label="why-title">
        <Container wide>
          <div className="grid gap-12 lg:grid-cols-[minmax(0,0.8fr)_minmax(0,1.2fr)]">
            <SectionHeader
              id="why-title"
              eyebrow="Why BunonBrain"
              title="Designed to be trusted on a production floor."
              lead="Factories can't run on black boxes. These principles shape every module."
            />
            <div className="grid gap-5">
              {WHY.map((w) => (
                <div key={w.title} className="flex gap-5 rounded-2xl border border-brand-border p-6 transition-colors hover:border-brand-marigold/35">
                  <span aria-hidden className="inline-flex size-11 shrink-0 items-center justify-center rounded-xl bg-brand-navy text-brand-marigold-on-dark">
                    <w.icon size={20} strokeWidth={1.8} />
                  </span>
                  <div>
                    <h3 className="font-heading text-[1.15rem] font-semibold text-brand-text">{w.title}</h3>
                    <p className="mt-1.5 leading-relaxed text-brand-body">{w.body}</p>
                  </div>
                </div>
              ))}
              <ButtonLink href="/why-bunonbrain" variant="link" arrow className="justify-start">
                More on our approach
              </ButtonLink>
            </div>
          </div>
        </Container>
      </Section>

      {/* 18 · Interface showcase */}
      <Section tone="off" label="showcase-title">
        <Container wide>
          <SectionHeader id="showcase-title" eyebrow="Product interface" title="Clear screens for busy people." lead="Real screens from the BunonBrain application, running on sample factory data." align="center" />
          <div className="mt-14 grid gap-10 lg:grid-cols-3">
            {[
              { src: "/site/screens/approvals.jpg", alt: "Approvals queue: recommendations with reasoning, recommended actions and approve or reject buttons", title: "Approvals", body: "Recommendations with their reasoning and a clear decision for an accountable person." },
              { src: "/site/screens/qc.jpg", alt: "Quality inspections list with reference, stage, status, predictions and verified defects", title: "Quality inspections", body: "Model predictions next to inspectors' verified outcomes, inspection by inspection." },
              { src: "/site/screens/integrations.jpg", alt: "Integrations page with RFID readers, attendance card readers, machine sensors and production counters", title: "Integrations", body: "Every data source with its devices, records and when the last one arrived." },
            ].map((x) => (
              <div key={x.title}>
                <ScreenFrame src={x.src} alt={x.alt} caption="" />
                <h3 className="mt-6 font-heading text-[1.2rem] font-semibold text-brand-text">{x.title}</h3>
                <p className="mt-1.5 leading-relaxed text-brand-body">{x.body}</p>
              </div>
            ))}
          </div>
        </Container>
      </Section>

      {/* 19 · FAQ */}
      <Section label="faq-title">
        <Container className="grid gap-12 lg:grid-cols-[minmax(0,0.75fr)_minmax(0,1.25fr)]">
          <div>
            <SectionHeader id="faq-title" eyebrow="FAQ" title="Questions we hear often." />
            <ButtonLink href="/faq" variant="link" arrow className="mt-6">
              All questions
            </ButtonLink>
          </div>
          <FaqList items={FAQS.slice(0, 6).map((f) => ({ q: f.q, a: f.a }))} />
        </Container>
      </Section>

      {/* 20 · Demo CTA */}
      <CtaBand />
    </>
  );
}
