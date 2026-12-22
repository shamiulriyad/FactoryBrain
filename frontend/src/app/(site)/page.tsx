import Link from "next/link";
import {
  ArrowRight,
  BadgeCheck,
  Bot,
  Building2,
  Calculator,
  CheckCircle2,
  EyeOff,
  FileCheck2,
  HeartPulse,
  Lock,
  MessageSquareText,
  ScrollText,
  ShieldCheck,
  Users2,
  Workflow,
  X,
} from "lucide-react";
import { ButtonLink, Container, CtaBand, Eyebrow, Section, SectionHeader } from "@/components/site/ui";
import { FaqList, ScreenFrame } from "@/components/site/visuals";
import { BrainNetwork, LayerLegend } from "@/components/site/BrainNetwork";
import { BrainExplorer } from "@/components/site/BrainExplorer";
import { JourneyTabs } from "@/components/site/JourneyTabs";
import { DemoVideo } from "@/components/site/DemoVideo";
import { getDemoVideo } from "@/lib/site/demoVideo";
import { FAQS } from "@/content/site/faqs";
import { MARKET, PLATFORM, ROLE_GROUPS } from "@/content/site/facts";
import { OUTCOMES, PARTS } from "@/content/site/brain";
import { pageMeta } from "@/lib/site/seo";

export const metadata = pageMeta({
  title: "Home",
  description:
    "BunonBrain is the brain of a garment factory. It sees the floor through cameras, sensors and card readers, remembers every document, thinks with eight AI agents and tells the right person what to do, while people make every decision that matters. Built for Bangladesh's RMG factories.",
  path: "/",
});

/** "Explore Judge Demo": the demo company, open without a password (/explore-demo). */
const EXPLORE_DEMO_URL = "/explore-demo";

const AGENT_COUNT = 8;

const ERP_VS_BRAIN: { topic: string; erp: string; brain: string }[] = [
  { topic: "When you find out", erp: "At the end of the day, in a report", brain: "During the shift, as an alert" },
  { topic: "Who notices", erp: "Whoever reads the report", brain: "The supervisor of that line, at once" },
  { topic: "What you get", erp: "Numbers to interpret", brain: "A proposed fix, its risk and who must approve it" },
  { topic: "Documents", erp: "Typed in, again and again", brain: "Read from mail and records, checked against each other" },
  { topic: "Know-how", erp: "In folders and in seniors' heads", brain: "Ask in Bangla or English, answered with sources" },
  { topic: "Decisions", erp: "Verbal, then forgotten", brain: "Approved by an accountable person, logged for good" },
];

const TRUST = [
  { icon: Workflow, title: "People decide", body: "AI proposes. An authorised person approves, and rejection needs a reason." },
  { icon: FileCheck2, title: "Every number traceable", body: "Efficiency, DHU and stock are calculated from records. Nothing is guessed." },
  { icon: EyeOff, title: "No face recognition", body: "Cameras look at garments, workstations and safety gear, never at faces." },
  { icon: HeartPulse, title: "Health stays private", body: "Clinical records open to the medical team only. Management sees counts." },
  { icon: Building2, title: "Each company apart", body: "Every record belongs to one company, and no other company can ever open it." },
  { icon: ScrollText, title: "Every decision logged", body: "Approvals and access changes go to a log that cannot be edited." },
];

const WHY_NOW = [
  { title: "Price alone won't win", body: "As Bangladesh leaves LDC status, duty-free access to key markets narrows. Factories compete on speed, quality and proof." },
  { title: "Wages are rising", body: "Higher minimum wages mean every worker-hour must produce more. Lost hours on a slow line cost more than ever." },
  { title: "Buyers want evidence", body: "Due-diligence rules and the EU's coming digital product passport ask for traceable, digital records of every order." },
];

export default async function HomePage() {
  // The demo video is a setting (Administration → Website), not code.
  const video = await getDemoVideo();
  const otherRoles = ROLE_GROUPS.filter((g) => g.group !== "Administration");
  const otherRoleCount = otherRoles.reduce((n, g) => n + g.roles.length, 0);

  return (
    <>
      {/* 1 · Hero */}
      <section aria-labelledby="hero-title" className="site-hero-dark site-on-dark relative overflow-hidden text-white">
        <div aria-hidden className="site-hero-grid pointer-events-none absolute inset-0" />
        <Container wide className="relative grid items-center gap-12 pb-16 pt-14 md:pt-20 lg:grid-cols-[minmax(0,0.92fr)_minmax(0,1.08fr)] lg:gap-8 lg:pb-24">
          <div className="site-rise">
            <p className="inline-flex items-center gap-2 rounded-full border border-white/15 bg-white/[0.06] px-3 py-1 font-plexmono text-[0.72rem] uppercase tracking-[0.14em] text-white/80">
              <span aria-hidden className="size-1.5 rounded-full bg-[rgb(var(--brand-emerald-on-dark))]" />
              Built for Bangladesh&apos;s garment factories
            </p>
            <h1 id="hero-title" className="mt-6 font-heading text-[2.7rem] font-semibold leading-[1.02] tracking-[-0.03em] sm:text-[3.5rem] xl:text-[4.1rem]">
              The brain of a <span className="site-hero-accent">garment factory.</span>
            </h1>
            <p className="mt-6 max-w-[34rem] text-[1.1rem] leading-[1.7] text-white/75 md:text-[1.2rem]">
              BunonBrain sees the floor, remembers every document, thinks with {AGENT_COUNT} AI agents and tells the right
              person what to do, while people make every decision that matters.
            </p>
            <div className="mt-9 flex flex-wrap items-center gap-3">
              <ButtonLink href={EXPLORE_DEMO_URL} size="lg" variant="accent" arrow>
                Explore Judge Demo
              </ButtonLink>
              <ButtonLink href="/demo" size="lg" variant="onDark">
                Request a demo
              </ButtonLink>
            </div>
            <p className="mt-4 text-[0.88rem] text-white/55">The live demo opens a real factory on sample data. No password needed.</p>
          </div>
          <div className="site-rise site-rise-2">
            <BrainNetwork crossWires={false} />
            <LayerLegend className="mt-2 justify-center" />
          </div>
        </Container>
      </section>

      {/* 2 · In numbers */}
      <section aria-label="BunonBrain in numbers" className="border-b border-brand-border bg-white">
        <Container wide>
          <dl className="grid grid-cols-2 lg:grid-cols-4">
            {[
              { value: String(PARTS.length), label: "connected parts", note: "senses, memory, thinking, actions, guard" },
              { value: String(AGENT_COUNT), label: "AI agents", note: "each proposing, none acting alone" },
              { value: String(PLATFORM.documentTypes), label: "factory documents", note: `across ${PLATFORM.documentDepartments} departments` },
              { value: String(PLATFORM.roles), label: "roles", note: "one for every desk of the plant" },
            ].map((s, i) => (
              <div key={s.label} className={`px-2 py-9 sm:px-6 ${i % 2 === 1 ? "border-l border-brand-border" : ""} ${i === 2 ? "lg:border-l" : ""} ${i >= 2 ? "border-t border-brand-border lg:border-t-0" : ""}`}>
                <dt className="sr-only">{s.label}</dt>
                <dd>
                  <span className="font-heading text-[2.6rem] font-semibold leading-none tracking-[-0.03em] text-brand-text md:text-[3rem]">{s.value}</span>
                  <span className="mt-2 block font-heading text-[1.02rem] font-semibold text-brand-text">{s.label}</span>
                  <span className="mt-0.5 block text-[0.88rem] text-brand-muted">{s.note}</span>
                </dd>
              </div>
            ))}
          </dl>
        </Container>
      </section>

      {/* 3 · Not another ERP */}
      <Section label="erp-title">
        <Container wide className="grid gap-12 lg:grid-cols-[minmax(0,0.8fr)_minmax(0,1.2fr)] lg:gap-16">
          <div>
            <SectionHeader
              id="erp-title"
              eyebrow="Not another ERP"
              title="An ERP records what happened. BunonBrain notices what is happening."
              lead="Most factory software is a filing cabinet: people type, managers read reports the next day. BunonBrain is connected end to end, so a signal on the floor becomes a decision in minutes."
            />
            <ButtonLink href="/why-bunonbrain" variant="link" arrow className="mt-6">
              Why it&apos;s different
            </ButtonLink>
          </div>
          <div className="overflow-hidden rounded-3xl border border-brand-border">
            <div className="grid grid-cols-2 border-b border-brand-border bg-brand-offwhite text-[0.78rem] font-medium uppercase tracking-[0.08em] sm:grid-cols-[minmax(0,0.7fr)_minmax(0,1fr)_minmax(0,1fr)]">
              <span className="hidden px-4 py-3 text-brand-muted sm:block sm:px-5" />
              <span className="px-4 py-3 text-brand-muted sm:px-5">Typical ERP</span>
              <span className="bg-brand-navy px-4 py-3 text-white sm:px-5">BunonBrain</span>
            </div>
            <dl>
              {ERP_VS_BRAIN.map((r) => (
                <div key={r.topic} className="grid grid-cols-2 border-b border-brand-border text-[0.93rem] last:border-0 sm:grid-cols-[minmax(0,0.7fr)_minmax(0,1fr)_minmax(0,1fr)]">
                  <dt className="col-span-2 px-4 pb-0 pt-4 font-heading font-semibold text-brand-text sm:col-span-1 sm:px-5 sm:pb-4">{r.topic}</dt>
                  <dd className="flex gap-2 px-4 py-4 text-brand-muted sm:px-5">
                    <X size={15} aria-hidden className="mt-1 hidden shrink-0 text-brand-muted/70 sm:block" />
                    <span>
                      <span className="sr-only">Typical ERP: </span>
                      {r.erp}
                    </span>
                  </dd>
                  <dd className="flex gap-2 bg-brand-emerald-light/30 px-4 py-4 font-medium text-brand-text sm:px-5">
                    <CheckCircle2 size={15} aria-hidden className="mt-1 hidden shrink-0 text-brand-emerald-ink sm:block" />
                    <span>
                      <span className="sr-only">BunonBrain: </span>
                      {r.brain}
                    </span>
                  </dd>
                </div>
              ))}
            </dl>
          </div>
        </Container>
      </Section>

      {/* 4 · The brain, layer by layer */}
      <Section tone="off" label="brain-title">
        <Container wide>
          <div className="flex flex-wrap items-end justify-between gap-6">
            <SectionHeader
              id="brain-title"
              eyebrow="How it thinks"
              title={`One brain. Five layers. ${PARTS.length} connected parts.`}
              lead="Every part feeds the same core, so what the camera sees, what the machines report and what the documents say are understood together."
            />
            <ButtonLink href="/platform" variant="secondary" arrow>
              Explore the Factory Brain
            </ButtonLink>
          </div>
          <div className="mt-12">
            <BrainExplorer />
          </div>
        </Container>
      </Section>

      {/* 5 · Outcomes */}
      <Section label="outcomes-title">
        <Container wide>
          <SectionHeader
            id="outcomes-title"
            eyebrow="What a factory gets"
            title="Three results owners care about."
            lead="Everything in BunonBrain points at the same three things: shipping on time, making it right the first time and spending less time on paper."
            align="center"
          />
          <div className="mt-14 grid gap-5 lg:grid-cols-3">
            {OUTCOMES.map((o, i) => (
              <article key={o.title} className="flex flex-col rounded-3xl border border-brand-border bg-white p-7 md:p-8">
                <span className="font-plexmono text-[0.78rem] text-brand-marigold-ink">{String(i + 1).padStart(2, "0")}</span>
                <h3 className="mt-3 font-heading text-[1.6rem] font-semibold tracking-[-0.01em] text-brand-text">{o.title}</h3>
                <p className="mt-3 leading-relaxed text-brand-body">{o.lead}</p>
                <ul className="mt-6 flex-1 space-y-2.5">
                  {o.points.map((p) => (
                    <li key={p} className="flex gap-2.5 text-[0.95rem] text-brand-text">
                      <CheckCircle2 size={17} aria-hidden className="mt-0.5 shrink-0 text-brand-emerald" />
                      {p}
                    </li>
                  ))}
                </ul>
                <p className="mt-7 rounded-2xl bg-brand-offwhite px-4 py-3 text-[0.88rem] text-brand-body">
                  <span className="font-medium text-brand-text">Less of: </span>
                  {o.reduces}
                </p>
              </article>
            ))}
          </div>
          <div className="mt-10 text-center">
            <ButtonLink href="/impact" variant="link" arrow>
              See the impact, department by department
            </ButtonLink>
          </div>
        </Container>
      </Section>

      {/* 6 · Journeys */}
      <Section tone="off" label="journey-title">
        <Container wide>
          <SectionHeader
            id="journey-title"
            eyebrow="Connected end to end"
            title="Follow one signal through the factory."
            lead="This is what connected means: a reading on the floor travels through analysis, an alert and a decision, and leaves a record behind."
          />
          <div className="mt-12">
            <JourneyTabs ids={["line", "defect", "machine", "ask"]} />
          </div>
        </Container>
      </Section>

      {/* 7 · AI that shows its work */}
      <Section tone="navy" label="ai-title" className="overflow-hidden">
        <div aria-hidden className="site-weave pointer-events-none absolute inset-0 opacity-40" />
        <Container wide className="relative">
          <div className="max-w-[46rem]">
            <Eyebrow>AI that shows its work</Eyebrow>
            <h2 id="ai-title" className="mt-3 font-heading text-[2rem] font-semibold leading-[1.1] tracking-[-0.02em] sm:text-[2.5rem] md:text-[2.85rem]">
              Answers with sources. Numbers that are checked. Proposals someone approves.
            </h2>
            <p className="mt-5 text-[1.08rem] leading-relaxed text-white/70">
              Factories can&apos;t run on a black box. Every piece of AI in BunonBrain says where its answer came from, and nothing
              risky happens without a person.
            </p>
          </div>

          <div className="mt-14 grid gap-5 lg:grid-cols-3">
            {/* Ask */}
            <figure className="flex flex-col rounded-3xl border border-white/10 bg-white/[0.04] p-6">
              <p className="flex items-center gap-2 font-heading text-[1.05rem] font-semibold">
                <MessageSquareText size={18} aria-hidden className="text-[rgb(var(--brand-emerald-on-dark))]" /> Ask BunonBrain
              </p>
              <div className="mt-5 flex-1 space-y-3 text-[0.9rem]">
                <p lang="bn" className="ml-auto w-fit max-w-[90%] rounded-2xl rounded-br-md bg-white/10 px-3.5 py-2 text-white">
                  সুই ভাঙলে কী করতে হবে?
                </p>
                <div className="max-w-[95%] rounded-2xl rounded-bl-md bg-white px-3.5 py-3 text-brand-text">
                  <p>Stop the machine, collect every broken piece and match them on the needle-control card before restarting.</p>
                  <p className="mt-2 inline-flex items-center gap-1.5 rounded-md bg-brand-emerald-light px-2 py-0.5 text-[0.75rem] font-medium text-brand-emerald-ink">
                    <FileCheck2 size={12} aria-hidden /> Needle policy · page 3
                  </p>
                </div>
              </div>
              <figcaption className="mt-5 text-[0.9rem] leading-relaxed text-white/65">
                Ask in Bangla or English. Answers come from your own documents, with the page cited.
              </figcaption>
            </figure>

            {/* Excel AI */}
            <figure className="flex flex-col rounded-3xl border border-white/10 bg-white/[0.04] p-6">
              <p className="flex items-center gap-2 font-heading text-[1.05rem] font-semibold">
                <Calculator size={18} aria-hidden className="text-[rgb(var(--brand-marigold-on-dark))]" /> Excel AI analyst
              </p>
              <div className="mt-5 flex-1 rounded-2xl bg-white p-4 text-brand-text">
                <p className="text-[0.82rem] text-brand-muted">Which orders are at risk this week?</p>
                <p className="mt-2 font-heading text-[2rem] font-semibold leading-none">3 orders</p>
                <p className="mt-1 text-[0.85rem] text-brand-body">12,400 pieces short of the plan</p>
                <p className="mt-3 inline-flex items-center gap-1.5 rounded-md bg-brand-emerald-light px-2 py-0.5 text-[0.75rem] font-medium text-brand-emerald-ink">
                  <BadgeCheck size={12} aria-hidden /> Verified by the delay-risk tool
                </p>
              </div>
              <figcaption className="mt-5 text-[0.9rem] leading-relaxed text-white/65">
                The model never does the arithmetic. Verified tools calculate, and every number is checked before it is shown.
              </figcaption>
            </figure>

            {/* Agents */}
            <figure className="flex flex-col rounded-3xl border border-white/10 bg-white/[0.04] p-6">
              <p className="flex items-center gap-2 font-heading text-[1.05rem] font-semibold">
                <Bot size={18} aria-hidden className="text-[#F9A8D4]" /> {AGENT_COUNT} AI agents
              </p>
              <div className="mt-5 flex-1 rounded-2xl bg-white p-4 text-brand-text">
                <div className="flex items-center justify-between gap-2">
                  <p className="text-[0.82rem] text-brand-muted">Line Efficiency agent</p>
                  <span className="rounded-full bg-brand-warning/15 px-2 py-0.5 text-[0.7rem] font-semibold text-[rgb(var(--brand-warning-ink))]">Medium risk</span>
                </div>
                <p className="mt-2 text-[0.95rem] font-medium leading-snug">Move one operator from line 6 to collar attach on line 4.</p>
                <div className="mt-4 flex gap-2 text-[0.8rem] font-medium">
                  <span className="rounded-lg bg-brand-emerald-ink px-3 py-1.5 text-white">Approve</span>
                  <span className="rounded-lg border border-brand-border px-3 py-1.5 text-brand-body">Reject with reason</span>
                </div>
              </div>
              <figcaption className="mt-5 text-[0.9rem] leading-relaxed text-white/65">
                Line, maintenance, planning, quality, store, workforce, Excel analytics and a manager agent. They propose; people decide.
              </figcaption>
            </figure>
          </div>
          <p className="mt-8 text-[0.88rem] text-white/55">
            Illustrations with sample data. Administrators choose OpenAI, Google Gemini or Anthropic Claude, and AI usage is counted per company.
          </p>
        </Container>
      </Section>

      {/* 8 · Fits your company */}
      <Section label="fit-title">
        <Container wide className="grid gap-12 lg:grid-cols-[minmax(0,0.85fr)_minmax(0,1.15fr)] lg:gap-16">
          <div>
            <SectionHeader
              id="fit-title"
              eyebrow="Fits your organisation"
              title="Every desk gets its own home page."
              lead="We set up your company. Your Factory Admin invites the team. Each person sees and does what their job needs, and nobody approves their own work."
            />
            <ButtonLink href="/how-it-works" variant="link" arrow className="mt-6">
              How a factory gets started
            </ButtonLink>
          </div>
          <div>
            <ol className="grid gap-3 sm:grid-cols-3">
              {[
                { icon: ShieldCheck, who: "Super Admin", what: "BunonBrain sets up your company and its first administrator." },
                { icon: Building2, who: "Factory Admin", what: "Your administrator adds floors, lines and people." },
                { icon: Users2, who: `${otherRoleCount} roles`, what: "From the floor to accounts, each with its own menu." },
              ].map((s, i) => (
                <li key={s.who} className="relative rounded-2xl border border-brand-border bg-brand-offwhite p-5">
                  <span className="font-plexmono text-[0.7rem] text-brand-muted">{String(i + 1).padStart(2, "0")}</span>
                  <s.icon size={20} aria-hidden className="mt-2 text-brand-emerald-ink" />
                  <p className="mt-2 font-heading text-[1.05rem] font-semibold text-brand-text">{s.who}</p>
                  <p className="mt-1 text-[0.88rem] leading-relaxed text-brand-body">{s.what}</p>
                  {i < 2 && <ArrowRight size={16} aria-hidden className="absolute -right-3 top-1/2 z-10 hidden -translate-y-1/2 rounded-full bg-white text-brand-muted sm:block" />}
                </li>
              ))}
            </ol>
            <div className="mt-6 grid gap-3 sm:grid-cols-2">
              {otherRoles.map((g) => (
                <div key={g.group} className="rounded-2xl border border-brand-border p-4">
                  <p className="font-plexmono text-[0.68rem] uppercase tracking-[0.14em] text-brand-emerald-ink">{g.group}</p>
                  <p className="mt-1.5 text-[0.9rem] leading-relaxed text-brand-body">{g.roles.join(" · ")}</p>
                </div>
              ))}
            </div>
          </div>
        </Container>
      </Section>

      {/* 9 · See it */}
      <Section tone="off" label="video-title" id="demo-video">
        <Container wide>
          <SectionHeader
            id="video-title"
            eyebrow="See it running"
            title="Real screens, on a working sample factory."
            lead="Open the live demo, or watch a short walkthrough of planning, the floor, quality and documents."
            align="center"
          />
          <div className="relative mx-auto mt-12 max-w-[60rem]">
            <div className="relative rounded-[1.25rem] border border-brand-border bg-white p-2 shadow-[0_30px_80px_-30px_rgba(16,38,61,0.45)] sm:p-3">
              <DemoVideo videoId={video?.videoId} title={video?.title} />
            </div>
          </div>
          <div className="mt-14 grid gap-8 md:grid-cols-3">
            {[
              { src: "/site/screens/floor-board.jpg", alt: "Floor board: output against target, attendance, machines, approvals waiting and line efficiency", title: "Floor board" },
              { src: "/site/screens/brain.jpg", alt: "Factory Brain map linking floors, lines, machines, orders and buyers", title: "Factory Brain" },
              { src: "/site/screens/qc.jpg", alt: "Quality inspections with model predictions next to inspectors' verified outcomes", title: "Quality inspections" },
            ].map((s) => (
              <div key={s.title}>
                <ScreenFrame src={s.src} alt={s.alt} caption="" />
                <p className="mt-4 text-center font-heading text-[1.05rem] font-semibold text-brand-text">{s.title}</p>
              </div>
            ))}
          </div>
          <div className="mt-12 flex flex-wrap justify-center gap-3">
            <ButtonLink href={EXPLORE_DEMO_URL} arrow>
              Explore Judge Demo
            </ButtonLink>
            <ButtonLink href="/product" variant="secondary">
              All modules
            </ButtonLink>
          </div>
        </Container>
      </Section>

      {/* 10 · Trust */}
      <Section label="trust-title">
        <Container wide>
          <SectionHeader id="trust-title" eyebrow="Built to be trusted" title="Smart, and safe to put on a production floor." align="center" />
          <ul className="mt-14 grid gap-px overflow-hidden rounded-3xl border border-brand-border bg-brand-border sm:grid-cols-2 lg:grid-cols-3">
            {TRUST.map((t) => (
              <li key={t.title} className="flex gap-4 bg-white p-6 md:p-7">
                <span aria-hidden className="inline-flex size-10 shrink-0 items-center justify-center rounded-xl bg-brand-navy text-[rgb(var(--brand-marigold-on-dark))]">
                  <t.icon size={19} strokeWidth={1.8} />
                </span>
                <div>
                  <h3 className="font-heading text-[1.08rem] font-semibold text-brand-text">{t.title}</h3>
                  <p className="mt-1 text-[0.93rem] leading-relaxed text-brand-body">{t.body}</p>
                </div>
              </li>
            ))}
          </ul>
        </Container>
      </Section>

      {/* 11 · Why now */}
      <Section tone="warm" label="now-title">
        <Container wide className="grid items-start gap-12 lg:grid-cols-[minmax(0,1fr)_minmax(0,1fr)] lg:gap-16">
          <div>
            <SectionHeader
              id="now-title"
              eyebrow="Why now"
              title="Bangladesh's biggest industry has to win on speed and proof."
              lead="Garments earn about four of every five export dollars. The next decade will reward the factories that know what is happening on their floor, and can show it."
            />
            <ul className="mt-8 space-y-5">
              {WHY_NOW.map((w) => (
                <li key={w.title} className="flex gap-4">
                  <span aria-hidden className="mt-2 h-px w-6 shrink-0 bg-brand-marigold" />
                  <div>
                    <h3 className="font-heading text-[1.08rem] font-semibold text-brand-text">{w.title}</h3>
                    <p className="mt-1 leading-relaxed text-brand-body">{w.body}</p>
                  </div>
                </li>
              ))}
            </ul>
          </div>
          <div>
            <dl className="grid grid-cols-2 gap-4">
              {MARKET.map((m) => (
                <div key={m.label} className="rounded-2xl border border-brand-marigold/20 bg-white/90 p-6">
                  <dt className="sr-only">{m.label}</dt>
                  <dd>
                    <span className="font-heading text-[2.1rem] font-semibold leading-none tracking-[-0.02em] text-brand-marigold-ink">{m.value}</span>
                    <span className="mt-2 block font-heading text-[0.98rem] font-semibold text-brand-text">{m.label}</span>
                    <span className="mt-1 block text-[0.84rem] text-brand-muted">{m.note}</span>
                  </dd>
                </div>
              ))}
            </dl>
            <Link href="/about#market" className="mt-5 inline-flex items-center gap-1 text-[0.9rem] font-medium text-brand-emerald-ink underline-offset-4 hover:underline">
              The market and our sources <ArrowRight size={14} aria-hidden />
            </Link>
          </div>
        </Container>
      </Section>

      {/* 12 · FAQ */}
      <Section label="faq-title">
        <Container className="grid gap-12 lg:grid-cols-[minmax(0,0.75fr)_minmax(0,1.25fr)]">
          <div>
            <SectionHeader id="faq-title" eyebrow="FAQ" title="Questions we hear often." />
            <ButtonLink href="/faq" variant="link" arrow className="mt-6">
              All questions
            </ButtonLink>
            <p className="mt-8 flex items-start gap-2 text-[0.9rem] text-brand-muted">
              <Lock size={15} aria-hidden className="mt-0.5 shrink-0" />
              Your data stays your company&apos;s. Each factory&apos;s records and documents are kept apart.
            </p>
          </div>
          <FaqList items={FAQS.slice(0, 5).map((f) => ({ q: f.q, a: f.a }))} />
        </Container>
      </Section>

      {/* 13 · Next step */}
      <CtaBand
        title="Give your factory a brain."
        body="See BunonBrain on a running sample factory, then talk to us about your own lines, documents and people."
        primary={{ label: "Request a demo", href: "/demo" }}
        secondary={{ label: "Explore Judge Demo", href: EXPLORE_DEMO_URL }}
      />
    </>
  );
}
