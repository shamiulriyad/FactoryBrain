import Image from "next/image";
import Link from "next/link";
import {
  ArrowRight,
  BadgeCheck,
  BookOpen,
  Bot,
  Building2,
  Calculator,
  Check,
  Cog,
  EyeOff,
  FileCheck2,
  Gauge,
  HeartPulse,
  Lock,
  MessageSquareText,
  Plus,
  ScanSearch,
  ScrollText,
  ShieldCheck,
  Timer,
  Users2,
  Workflow,
  X,
} from "lucide-react";
import { Hero } from "@/components/v2/Hero";
import { FloorWatch } from "@/components/v2/FloorWatch";
import { HowSteps } from "@/components/v2/HowSteps";
import { DecisionFile } from "@/components/v2/DecisionFile";
import { Journeys } from "@/components/v2/Journeys";
import { RequestForm } from "@/components/v2/RequestForm";
import { Reveal } from "@/components/v2/Reveal";
import { BracketLink, Corners, Kicker, LimeButton, Tag } from "@/components/v2/ui";
import { DemoVideo } from "@/components/site/DemoVideo";
import { getDemoVideo } from "@/lib/site/demoVideo";
import { FAQS } from "@/content/site/faqs";
import { MARKET, PLATFORM, ROLE_GROUPS } from "@/content/site/facts";
import { OUTCOMES, PARTS, type LayerId } from "@/content/site/brain";
import { pageMeta } from "@/lib/site/seo";

export const metadata = pageMeta({
  title: "Home",
  description:
    "BunonBrain is the brain of a garment factory. It sees the floor through cameras, sensors and card readers, remembers every document, thinks with eight AI agents and tells the right person what to do, while people make every decision that matters. Built for Bangladesh's RMG factories.",
  path: "/",
});

const AGENT_COUNT = 8;
const EXPLORE_DEMO_URL = "/explore-demo";

/** Skip the intro on later visits in the same session, before first paint. */
const introBootstrap = `try{if(sessionStorage.getItem('v2-intro'))document.documentElement.classList.add('v2-seen')}catch(e){}`;

const ERP_VS_BRAIN: { topic: string; erp: string; brain: string }[] = [
  { topic: "When you find out", erp: "At the end of the day, in a report", brain: "During the shift, as an alert" },
  { topic: "Who notices", erp: "Whoever reads the report", brain: "The supervisor of that line, at once" },
  { topic: "What you get", erp: "Numbers to interpret", brain: "A proposed fix, its risk and who must approve it" },
  { topic: "Documents", erp: "Typed in, again and again", brain: "Read from mail and records, checked against each other" },
  { topic: "Know-how", erp: "In folders and in seniors' heads", brain: "Ask in Bangla or English, answered with sources" },
  { topic: "Decisions", erp: "Verbal, then forgotten", brain: "Approved by an accountable person, logged for good" },
];

const LAYERS: { id: string; layer: LayerId; name: string; body: string; img: string; alt: string; off: string; h: string }[] = [
  { id: "L01", layer: "senses", name: "Senses", body: "Cameras, machine sensors, card readers, hourly output and documents.", img: "/v2/layer-senses.webp", alt: "A camera under a factory ceiling", off: "lg:mt-12", h: "h-56 lg:h-64" },
  { id: "L02", layer: "memory", name: "Memory", body: "Each company's manuals, SOPs and buyer rules, and every stock movement.", img: "/v2/layer-memory.webp", alt: "Binders full of paper records, stacked", off: "lg:mt-0", h: "h-44 lg:h-52" },
  { id: "L03", layer: "thinking", name: "Thinking", body: "Eight AI agents, a verified Excel analyst, analysis and planning.", img: "/v2/layer-thinking.webp", alt: "Chips on a circuit board, close up", off: "lg:mt-24", h: "h-48 lg:h-56" },
  { id: "L04", layer: "actions", name: "Actions", body: "Approvals, alerts to the right person, and the medical centre.", img: "/v2/layer-actions.webp", alt: "An operator at work on a garment floor", off: "lg:mt-6", h: "h-52 lg:h-60" },
  { id: "L05", layer: "guard", name: "Guard", body: `${PLATFORM.roles} roles, factory and line scope, and an audit log nobody can edit.`, img: "/v2/layer-guard.webp", alt: "A closed padlock on a door", off: "lg:mt-16", h: "h-40 lg:h-48" },
];

const QUESTIONS = [
  { q: "Which line will miss today's target, and why?", tags: ["Senses", "Thinking"], icon: Gauge },
  { q: "Why do open seams keep coming back on line 3?", tags: ["Senses", "Thinking", "Actions"], icon: ScanSearch },
  { q: "Which machine stopped the most this week, and for how long?", tags: ["Senses", "Actions"], icon: Cog },
  { q: "সুই ভাঙলে কী করতে হবে? What does our needle policy say?", tags: ["Memory", "Thinking"], icon: BookOpen },
  { q: "Does this supplier bill match the PO and the goods we received?", tags: ["Memory", "Thinking", "Guard"], icon: FileCheck2 },
  { q: "Which orders are at risk before the ex-factory date?", tags: ["Thinking", "Actions"], icon: Timer },
];

const TRUST = [
  { icon: Workflow, title: "People decide", body: "AI proposes. An authorised person approves, and rejection needs a reason." },
  { icon: FileCheck2, title: "Every number traceable", body: "Efficiency, DHU and stock are calculated from records. Nothing is guessed." },
  { icon: EyeOff, title: "No face recognition", body: "Cameras look at garments, hands, workstations and safety gear, never at faces." },
  { icon: HeartPulse, title: "Health stays private", body: "Clinical records open to the medical team only. Management sees counts." },
  { icon: Building2, title: "Each company apart", body: "Every record belongs to one company, and no other company can ever open it." },
  { icon: ScrollText, title: "Every decision logged", body: "Approvals and access changes go to a log that cannot be edited." },
];

const WHY_NOW = [
  { title: "Price alone won't win", body: "As Bangladesh leaves LDC status, duty-free access to key markets narrows. Factories compete on speed, quality and proof." },
  { title: "Wages are rising", body: "Higher minimum wages mean every worker-hour must produce more. Lost hours on a slow line cost more than ever." },
  { title: "Buyers want evidence", body: "Due-diligence rules and the EU's coming digital product passport ask for traceable, digital records of every order." },
];

const FLOOR_RULES = [
  { title: "Finds each person", body: "Everyone gets a number for as long as they stay in view. The number says nothing about who they are." },
  { title: "Reads hands and posture", body: "Moving hands count as work. So does a head bent over a seam, because careful sewing can look almost still." },
  { title: "Signals the room", body: "When someone shows no work movement for the time you set, the monitoring room gets a signal and a person goes to look." },
];

/** Ellipses that all meet at the core, as in "every part, wired into one core". */
function Connected() {
  const cx = 500;
  const cy = 170;
  const radii = [90, 160, 230, 300, 370];
  const tags: { x: number; y: number; t: string }[] = [
    { x: 340, y: 170 - 160 * 0.42, t: "L01 · Senses" },
    { x: 200, y: 170 - 300 * 0.42, t: "L02 · Memory" },
    { x: 660, y: 170 - 160 * 0.42, t: "L03 · Thinking" },
    { x: 800, y: 170 - 300 * 0.42, t: "L04 · Actions" },
    { x: 270, y: 170 + 230 * 0.42, t: "L05 · Guard" },
  ];
  return (
    <svg viewBox="0 0 1000 380" className="h-auto w-full" role="img" aria-label="Every layer of BunonBrain drawn as loops that all meet at one core">
      {radii.map((r) =>
        [-1, 1].map((side) => (
          <g key={`${r}${side}`}>
            <ellipse cx={cx + side * r} cy={cy} rx={r} ry={r * 0.42} fill="none" stroke="#0C0C0C" strokeOpacity="0.28" />
            {(r === 160 || r === 300) && (
              <ellipse cx={cx + side * r} cy={cy} rx={r} ry={r * 0.42} fill="none" stroke="#9CA83A" strokeWidth="1.6" strokeDasharray="6 58" className="v2-flow" />
            )}
            <rect x={cx + side * r - 2.5} y={cy - r * 0.42 - 2.5} width="5" height="5" fill="#CFDC5A" stroke="#0C0C0C" strokeWidth="0.6" />
          </g>
        )),
      )}
      {tags.map((t) => (
        <g key={t.t} transform={`translate(${t.x - 44} ${t.y - 9})`}>
          <rect width="88" height="18" fill="#CFDC5A" />
          <text x="44" y="12.5" textAnchor="middle" fontSize="8.5" letterSpacing="0.6" fill="#0C0C0C" fontFamily="var(--font-plex-mono), monospace">
            {t.t.toUpperCase()}
          </text>
        </g>
      ))}
      <rect x={cx - 15} y={cy - 15} width="30" height="30" fill="#0C0C0C" />
      <g transform={`translate(${cx - 52} ${cy + 22})`}>
        <rect width="104" height="18" fill="#0C0C0C" />
        <text x="52" y="12.5" textAnchor="middle" fontSize="8.5" letterSpacing="0.8" fill="#FFFFFF" fontFamily="var(--font-plex-mono), monospace">
          THE CORE
        </text>
      </g>
    </svg>
  );
}

/** A section heading: kicker, title, and an optional note on the right. */
function Head({ kicker, id, title, note, dark = true, children }: { kicker: string; id: string; title: React.ReactNode; note?: string; dark?: boolean; children?: React.ReactNode }) {
  return (
    <div className="grid gap-8 lg:grid-cols-[minmax(0,1fr)_minmax(0,0.5fr)]">
      <div>
        <Kicker dark={dark}>{kicker}</Kicker>
        <h2 id={id} className="mt-5 text-[2rem] font-light leading-[1.12] tracking-[-0.02em] sm:text-[2.6rem]">
          {title}
        </h2>
      </div>
      {(note || children) && (
        <div className="lg:pt-10">
          {note && <p className={`text-[0.88rem] leading-relaxed ${dark ? "text-site-fg/55" : "text-black/55"}`}>{note}</p>}
          {children}
        </div>
      )}
    </div>
  );
}

export default async function HomePage() {
  // The demo video is a setting (Administration → Website), not code.
  const video = await getDemoVideo();
  const otherRoles = ROLE_GROUPS.filter((g) => g.group !== "Administration");
  const otherRoleCount = otherRoles.reduce((n, g) => n + g.roles.length, 0);

  return (
    <div className="v2-root">
      <script dangerouslySetInnerHTML={{ __html: introBootstrap }} />
      <Hero />

      {/* In numbers */}
      <section aria-label="BunonBrain in numbers" className="border-t border-site-fg/10">
        <dl className="mx-auto grid max-w-[1440px] grid-cols-2 px-6 lg:grid-cols-4 lg:px-10">
          {[
            { value: String(PARTS.length), label: "Connected parts", note: "Senses, memory, thinking, actions, guard" },
            { value: String(AGENT_COUNT), label: "AI agents", note: "Each proposing, none acting alone" },
            { value: String(PLATFORM.documentTypes), label: "Factory documents", note: `Across ${PLATFORM.documentDepartments} departments` },
            { value: String(PLATFORM.roles), label: "Roles", note: "One for every desk of the plant" },
          ].map((s, i) => (
            <div key={s.label} className={`relative py-10 pr-4 ${i % 2 ? "pl-6 lg:pl-8" : "lg:pl-8 lg:first:pl-0"} ${i ? "lg:border-l" : ""} ${i % 2 ? "border-l" : ""} ${i >= 2 ? "border-t lg:border-t-0" : ""} border-site-fg/10`}>
              <dt className="v2-mono text-[0.58rem] text-site-fg/45">{s.label}</dt>
              <dd>
                <span className="mt-3 block text-[3rem] font-light leading-none tracking-[-0.04em] sm:text-[3.6rem]">{s.value}</span>
                <span className="mt-2 block text-[0.8rem] text-site-fg/50">{s.note}</span>
              </dd>
            </div>
          ))}
        </dl>
      </section>

      {/* Not another ERP */}
      <section id="overview" aria-labelledby="erp-title" className="scroll-mt-24 border-t border-site-fg/10">
        <div className="mx-auto grid max-w-[1440px] grid-cols-1 gap-14 px-6 py-24 lg:grid-cols-[minmax(0,0.85fr)_minmax(0,1.15fr)] lg:px-10 lg:py-32">
          <Reveal>
            <Kicker>Not another ERP</Kicker>
            <h2 id="erp-title" className="mt-5 text-[2rem] font-light leading-[1.15] tracking-[-0.02em] sm:text-[2.6rem]">
              An ERP records what happened. <span className="v2-lime">BunonBrain notices what is happening.</span>
            </h2>
            <p className="mt-6 max-w-[34rem] text-[0.95rem] leading-relaxed text-site-fg/55">
              Most factory software is a filing cabinet: people type, managers read reports the next day. BunonBrain reads the floor, the machines,
              the people and the paperwork as one picture, so a signal on the floor becomes a decision in minutes.
            </p>
            <BracketLink href="/why-bunonbrain" className="mt-4">
              Why it&apos;s different
            </BracketLink>
          </Reveal>
          <Reveal delay={120}>
            <div className="relative border border-site-fg/10">
              <Corners />
              <div className="v2-mono grid grid-cols-2 border-b border-site-fg/10 text-[0.58rem] sm:grid-cols-[minmax(0,0.7fr)_minmax(0,1fr)_minmax(0,1fr)]">
                <span className="hidden px-4 py-3 text-site-fg/40 sm:block" />
                <span className="px-4 py-3 text-site-fg/45">Typical ERP</span>
                <span className="v2-bg-lime px-4 py-3">BunonBrain</span>
              </div>
              <dl>
                {ERP_VS_BRAIN.map((r) => (
                  <div key={r.topic} className="grid grid-cols-2 border-b border-site-fg/10 text-[0.88rem] last:border-0 sm:grid-cols-[minmax(0,0.7fr)_minmax(0,1fr)_minmax(0,1fr)]">
                    <dt className="col-span-2 px-4 pb-0 pt-4 sm:col-span-1 sm:pb-4">{r.topic}</dt>
                    <dd className="flex gap-2 px-4 py-4 text-site-fg/45">
                      <X size={14} aria-hidden className="mt-1 hidden shrink-0 sm:block" />
                      <span>
                        <span className="sr-only">Typical ERP: </span>
                        {r.erp}
                      </span>
                    </dd>
                    <dd className="flex gap-2 bg-site-fg/[0.04] px-4 py-4">
                      <Check size={14} aria-hidden className="v2-lime mt-1 hidden shrink-0 sm:block" />
                      <span>
                        <span className="sr-only">BunonBrain: </span>
                        {r.brain}
                      </span>
                    </dd>
                  </div>
                ))}
              </dl>
            </div>
          </Reveal>
        </div>
      </section>

      {/* The floor, person by person */}
      <section id="floor" aria-labelledby="floor-title" className="scroll-mt-24 border-t border-site-fg/10">
        <div className="mx-auto max-w-[1440px] px-6 py-24 lg:px-10 lg:py-32">
          <Head
            kicker="On the floor"
            id="floor-title"
            title={
              <>
                A sewing floor, read <span className="v2-lime">person by person.</span>
              </>
            }
            note="Give the monitoring room a floor video. It follows the people in it, sees whose hands are at work and tells the room when someone's are not."
          >
            <BracketLink href={EXPLORE_DEMO_URL} className="mt-2">
              Explore the demo
            </BracketLink>
          </Head>
          <Reveal className="mt-14">
            <FloorWatch />
          </Reveal>
          <ol className="mt-10 grid gap-8 md:grid-cols-3 md:gap-10">
            {FLOOR_RULES.map((r, i) => (
              <Reveal as="li" key={r.title} delay={i * 110} className="border-t border-site-fg/10 pt-5">
                <span className="v2-mono v2-lime text-[0.58rem]">{String(i + 1).padStart(2, "0")}</span>
                <h3 className="mt-3 text-[1.05rem]">{r.title}</h3>
                <p className="mt-2 text-[0.86rem] leading-relaxed text-site-fg/55">{r.body}</p>
              </Reveal>
            ))}
          </ol>
          <p className="mt-10 max-w-[46rem] text-[0.8rem] leading-relaxed text-site-fg/50">
            Works on recorded video today. It reads movement, not performance, and it can be wrong, so treat a signal as a reason to look.
          </p>
        </div>
      </section>

      {/* How it works */}
      <section id="how" aria-labelledby="how-title" className="scroll-mt-24 bg-[rgb(var(--v2-soft))] text-[rgb(var(--v2-ink))]">
        <div className="mx-auto max-w-[1440px] px-6 py-24 lg:px-10 lg:py-32">
          <Head
            kicker="How it works"
            id="how-title"
            dark={false}
            title={
              <>
                One signal in.
                <span className="block">One decision out.</span>
              </>
            }
            note="No new dashboard to learn. The brain watches the floor, works out what matters and brings it to the person responsible, with a proposal they can approve or reject."
          >
            <BracketLink href="/how-it-works" dark={false} className="mt-2">
              How a factory gets started
            </BracketLink>
          </Head>
          <HowSteps />
        </div>
      </section>

      {/* Five layers, eighteen parts */}
      <section id="layers" aria-labelledby="layers-title" className="scroll-mt-24">
        <div className="mx-auto max-w-[1440px] px-6 py-24 lg:px-10 lg:py-32">
          <Head
            kicker="How it thinks"
            id="layers-title"
            title={
              <>
                Five layers. {PARTS.length} parts. <span className="v2-lime">One brain.</span>
              </>
            }
            note="Every part feeds the same core, so what the camera sees, what the machines report and what the documents say are understood together."
          >
            <BracketLink href="/platform" className="mt-2">
              Explore the Factory Brain
            </BracketLink>
          </Head>
          <ul className="mt-14 grid grid-cols-2 gap-x-3 gap-y-10 md:grid-cols-3 lg:grid-cols-5">
            {LAYERS.map((l, i) => (
              <Reveal as="li" key={l.id} delay={i * 110}>
                <div className={`relative ${l.off}`}>
                  <div className={`relative ${l.h} overflow-hidden border border-site-fg/10`}>
                    <Image src={l.img} alt={l.alt} fill sizes="(min-width: 1024px) 18vw, 45vw" className="v2-gray object-cover object-top" />
                  </div>
                  <Tag className="absolute left-2 top-2">
                    {l.id} · {l.name}
                  </Tag>
                  <span aria-hidden className="v2-corner -left-[3px] -top-[3px]" />
                  <span aria-hidden className="v2-corner -bottom-[3px] -right-[3px]" />
                </div>
                <h3 className="mt-5 text-[1.05rem]">{l.name}</h3>
                <p className="mt-1 text-[0.8rem] leading-relaxed text-site-fg/50">{l.body}</p>
                <ul className="mt-3 space-y-1 border-t border-site-fg/10 pt-3">
                  {PARTS.filter((p) => p.layer === l.layer).map((p) => (
                    <li key={p.id} className="v2-mono flex items-center gap-2 text-[0.55rem] text-site-fg/60">
                      <span aria-hidden className="size-1 shrink-0 bg-[rgb(var(--v2-lime))]" />
                      {p.name}
                    </li>
                  ))}
                </ul>
              </Reveal>
            ))}
          </ul>
        </div>
      </section>

      {/* Connected end to end, and journeys */}
      <section aria-labelledby="con-title" className="v2-grid bg-[rgb(var(--v2-paper))] text-[rgb(var(--v2-ink))]">
        <div className="mx-auto max-w-[1440px] px-6 py-20 lg:px-10 lg:py-28">
          <Reveal className="-mx-6 overflow-hidden sm:mx-0">
            <div className="-ml-[35%] w-[170%] sm:ml-0 sm:w-full">
              <Connected />
            </div>
          </Reveal>
          <div className="mt-10">
            <Head
              kicker="Connected end to end"
              id="con-title"
              dark={false}
              title={
                <>
                  Follow one signal
                  <span className="block text-black/45">through the factory.</span>
                </>
              }
              note="A reading on the floor travels through analysis, an alert and a decision, and leaves a record behind. That is what connected means."
            >
              <BracketLink href="/one-day" dark={false} className="mt-2">
                Read one whole day as a story
              </BracketLink>
            </Head>
          </div>
          <div className="mt-12">
            <Journeys ids={["line", "defect", "machine", "ask"]} />
          </div>
        </div>
      </section>

      {/* Outcomes */}
      <section aria-labelledby="out-title">
        <div className="mx-auto max-w-[1440px] px-6 py-24 lg:px-10 lg:py-32">
          <Head
            kicker="What a factory gets"
            id="out-title"
            title={
              <>
                Three results <span className="v2-lime">owners care about.</span>
              </>
            }
            note="Everything in BunonBrain points at the same three things: shipping on time, making it right the first time and spending less time on paper."
          >
            <BracketLink href="/impact" className="mt-2">
              The impact, department by department
            </BracketLink>
          </Head>
          <ol className="mt-14 grid gap-3 lg:grid-cols-3">
            {OUTCOMES.map((o, i) => (
              <Reveal as="li" key={o.title} delay={i * 110} className="relative flex flex-col border border-site-fg/10 p-6 sm:p-7">
                <Corners />
                <span className="v2-mono v2-bg-lime w-fit px-1.5 py-0.5 text-[0.58rem]">{String(i + 1).padStart(2, "0")}</span>
                <h3 className="mt-5 text-[1.5rem] font-light">{o.title}</h3>
                <p className="mt-3 text-[0.88rem] leading-relaxed text-site-fg/55">{o.lead}</p>
                <ul className="mt-6 flex-1 space-y-2.5">
                  {o.points.map((p) => (
                    <li key={p} className="flex gap-2.5 text-[0.88rem]">
                      <Check size={15} aria-hidden className="v2-lime mt-0.5 shrink-0" />
                      {p}
                    </li>
                  ))}
                </ul>
                <p className="mt-7 border-t border-site-fg/10 pt-4 text-[0.82rem] text-site-fg/55">
                  <span className="v2-mono mr-2 text-[0.55rem] text-site-fg/40">Less of</span>
                  {o.reduces}
                </p>
              </Reveal>
            ))}
          </ol>
        </div>
      </section>

      {/* Decisions, not dashboards */}
      <section id="decision" aria-labelledby="dec-title" className="scroll-mt-24 border-t border-site-fg/10">
        <div className="mx-auto grid max-w-[1440px] grid-cols-1 items-start gap-14 px-6 py-24 lg:grid-cols-[minmax(0,0.8fr)_minmax(0,1.2fr)] lg:px-10 lg:py-32">
          <div>
            <Kicker>Inside a decision</Kicker>
            <h2 id="dec-title" className="mt-5 text-[2.2rem] font-light tracking-[-0.02em] sm:text-[2.6rem]">
              Decisions, <span className="v2-lime">not dashboards.</span>
            </h2>
            <p className="mt-4 max-w-[26rem] text-[0.86rem] leading-relaxed text-site-fg/50">
              Every proposal comes back in the same shape, so it can be read in a minute and challenged in detail.
            </p>
            <ol className="mt-10 divide-y divide-site-fg/10 border-y border-site-fg/10">
              {[
                { icon: Gauge, t: "The signal", s: "What changed, where and since when" },
                { icon: ScanSearch, t: "The evidence", s: "Records behind it, each one cited" },
                { icon: Workflow, t: "The proposal", s: "What to do, and its risk" },
                { icon: ShieldCheck, t: "The decision", s: "Who approved it, logged for good" },
              ].map((r, i) => (
                <li key={r.t} className="flex items-center gap-5 py-4">
                  <span className="v2-mono w-6 text-[0.58rem] text-site-fg/35">{String(i + 1).padStart(2, "0")}</span>
                  <r.icon size={16} aria-hidden className="v2-lime shrink-0" />
                  <div>
                    <p className="text-[0.95rem]">{r.t}</p>
                    <p className="text-[0.78rem] text-site-fg/45">{r.s}</p>
                  </div>
                </li>
              ))}
            </ol>
          </div>
          <Reveal>
            <DecisionFile />
            <p className="v2-mono mt-3 text-[0.55rem] text-site-fg/40">A sample decision, in the shape every proposal takes</p>
          </Reveal>
        </div>
      </section>

      {/* AI that shows its work */}
      <section aria-labelledby="ai-title" className="border-t border-site-fg/10 bg-site-alt">
        <div className="mx-auto max-w-[1440px] px-6 py-24 lg:px-10 lg:py-32">
          <Head
            kicker="AI that shows its work"
            id="ai-title"
            title={
              <>
                Answers with sources. Numbers that are checked. <span className="v2-lime">Proposals someone approves.</span>
              </>
            }
            note="Factories can't run on a black box. Every piece of AI in BunonBrain says where its answer came from, and nothing risky happens without a person."
          />
          <div className="mt-14 grid gap-3 lg:grid-cols-3">
            {/* Ask */}
            <Reveal className="relative flex flex-col border border-site-fg/10 bg-site-bg p-6">
              <Corners />
              <p className="flex items-center gap-2 text-[1rem]">
                <MessageSquareText size={17} aria-hidden className="v2-lime" /> Ask BunonBrain
              </p>
              <div className="mt-5 flex-1 space-y-3 text-[0.86rem]">
                <p lang="bn" className="ml-auto w-fit max-w-[90%] border border-site-fg/15 px-3 py-2">
                  সুই ভাঙলে কী করতে হবে?
                </p>
                <div className="max-w-[95%] bg-site-fg/[0.06] px-3 py-3">
                  <p className="text-site-fg/85">Stop the machine, collect every broken piece and match them on the needle-control card before restarting.</p>
                  <p className="v2-mono v2-bg-lime mt-2 inline-flex items-center gap-1.5 px-1.5 py-0.5 text-[0.52rem]">
                    <FileCheck2 size={11} aria-hidden /> Needle policy · page 3
                  </p>
                </div>
              </div>
              <p className="mt-5 border-t border-site-fg/10 pt-4 text-[0.84rem] leading-relaxed text-site-fg/55">
                Ask in Bangla or English. Answers come from your own documents, with the page cited.
              </p>
            </Reveal>
            {/* Excel AI */}
            <Reveal delay={110} className="relative flex flex-col border border-site-fg/10 bg-site-bg p-6">
              <Corners />
              <p className="flex items-center gap-2 text-[1rem]">
                <Calculator size={17} aria-hidden className="v2-lime" /> Excel AI analyst
              </p>
              <div className="mt-5 flex-1 bg-site-fg/[0.06] p-4">
                <p className="text-[0.8rem] text-site-fg/50">Which orders are at risk this week?</p>
                <p className="mt-2 text-[2rem] font-light leading-none">3 orders</p>
                <p className="mt-1 text-[0.84rem] text-site-fg/60">12,400 pieces short of the plan</p>
                <p className="v2-mono v2-bg-lime mt-3 inline-flex items-center gap-1.5 px-1.5 py-0.5 text-[0.52rem]">
                  <BadgeCheck size={11} aria-hidden /> Verified by the delay-risk tool
                </p>
              </div>
              <p className="mt-5 border-t border-site-fg/10 pt-4 text-[0.84rem] leading-relaxed text-site-fg/55">
                The model never does the arithmetic. Verified tools calculate, and every number is checked before it is shown.
              </p>
            </Reveal>
            {/* Agents */}
            <Reveal delay={220} className="relative flex flex-col border border-site-fg/10 bg-site-bg p-6">
              <Corners />
              <p className="flex items-center gap-2 text-[1rem]">
                <Bot size={17} aria-hidden className="v2-lime" /> {AGENT_COUNT} AI agents
              </p>
              <div className="mt-5 flex-1 bg-site-fg/[0.06] p-4">
                <div className="flex items-center justify-between gap-2">
                  <p className="text-[0.8rem] text-site-fg/50">Line Efficiency agent</p>
                  <span className="v2-mono border border-site-fg/20 px-1.5 py-0.5 text-[0.5rem] text-site-fg/70">Medium risk</span>
                </div>
                <p className="mt-2 text-[0.92rem] leading-snug">Move one operator from line 6 to collar attach on line 4.</p>
                <div className="mt-4 flex gap-2 text-[0.76rem]">
                  <span className="v2-bg-lime px-3 py-1.5">Approve</span>
                  <span className="border border-site-fg/20 px-3 py-1.5 text-site-fg/70">Reject with reason</span>
                </div>
              </div>
              <p className="mt-5 border-t border-site-fg/10 pt-4 text-[0.84rem] leading-relaxed text-site-fg/55">
                Line, maintenance, planning, quality, store, workforce, Excel analytics and a manager agent. They propose; people decide.
              </p>
            </Reveal>
          </div>
          <p className="v2-mono mt-6 text-[0.55rem] text-site-fg/40">
            Illustrations with sample data · administrators choose OpenAI, Google Gemini or Anthropic Claude · AI usage is counted per company
          </p>
        </div>
      </section>

      {/* A number vs the brain */}
      <section aria-labelledby="num-title" className="border-t border-site-fg/10">
        <div className="mx-auto grid max-w-[1440px] items-center gap-14 px-6 py-24 lg:grid-cols-2 lg:px-10 lg:py-32">
          <Reveal>
            <Kicker>Example · sample data</Kicker>
            <p className="v2-mono mt-10 text-[0.6rem] text-site-fg/50">Line 4 · output against plan</p>
            <p className="mt-3 flex items-center gap-5 text-[4.5rem] font-light leading-none tracking-[-0.04em] sm:text-[6.5rem]">
              <svg viewBox="0 0 40 28" className="w-10 shrink-0 sm:w-14" aria-hidden>
                <path d="M0 0 H40 L20 28 Z" fill="#CFDC5A" />
              </svg>
              <span>
                <span className="sr-only">down </span>23%
              </span>
            </p>
            <div className="mt-8 grid max-w-[22rem] grid-cols-10 gap-2" role="img" aria-label="4 of 40 lines below plan">
              {Array.from({ length: 40 }, (_, i) => (
                <span key={i} className={`aspect-square rounded-full ${i < 4 ? "bg-[rgb(var(--v2-lime))]" : "bg-site-fg/[0.12]"}`} />
              ))}
            </div>
            <p className="v2-mono mt-3 text-[0.55rem] text-site-fg/40">4 of 40 lines below plan at 10:00</p>
          </Reveal>
          <div>
            <h2 id="num-title" className="text-[1.7rem] font-light leading-[1.25] tracking-[-0.01em] sm:text-[2.1rem]">
              <span className="v2-lime">A number says what changed.</span>
              <span className="block">BunonBrain says what to do.</span>
            </h2>
            <div className="relative mt-12 h-56">
              <svg aria-hidden className="absolute inset-0 h-full w-full" viewBox="0 0 100 100" preserveAspectRatio="none">
                <path d="M14 13 L40 50 L78 25 M40 50 L72 82" fill="none" stroke="rgb(var(--site-fg))" strokeOpacity="0.22" vectorEffect="non-scaling-stroke" />
              </svg>
              {[
                { t: "Which line?", x: "4%", y: "6%" },
                { t: "Why?", x: "36%", y: "42%" },
                { t: "Since when?", x: "72%", y: "18%" },
                { t: "What now? Who decides?", x: "62%", y: "76%" },
              ].map((b) => (
                <span key={b.t} className="v2-mono absolute border border-site-fg/20 bg-site-bg px-2 py-1 text-[0.55rem] text-site-fg/80" style={{ left: b.x, top: b.y }}>
                  <Corners inset={-2} />
                  {b.t}
                </span>
              ))}
            </div>
            <p className="mt-6 max-w-[30rem] text-[0.86rem] leading-relaxed text-site-fg/45">
              A dashboard shows that line 4 is down. BunonBrain shows when it began, what is causing it, which order it puts at risk, and a fix
              waiting for the manager.
            </p>
          </div>
        </div>
      </section>

      {/* Questions */}
      <section id="questions" aria-labelledby="q-title" className="scroll-mt-24 bg-[rgb(var(--v2-paper))] text-[rgb(var(--v2-ink))]">
        <div className="mx-auto max-w-[1440px] px-6 py-24 lg:px-10 lg:py-32">
          <Head
            kicker="Example questions"
            id="q-title"
            dark={false}
            title={
              <>
                Questions factories bring, and how
                <span className="block">each one becomes a decision.</span>
              </>
            }
            note="Written to show the range of questions BunonBrain is built for. Ask them in Bangla or English."
          />
          <ul className="mt-14 grid gap-3 sm:grid-cols-2 lg:grid-cols-3">
            {QUESTIONS.map((q, i) => (
              <Reveal as="li" key={q.q} delay={(i % 3) * 100}>
                <div className="flex h-full min-h-[14rem] flex-col justify-between bg-white p-5">
                  <div className="flex items-start justify-between">
                    <span className="v2-mono v2-bg-lime px-1.5 py-0.5 text-[0.58rem]">{String(i + 1).padStart(2, "0")}</span>
                    <q.icon size={16} aria-hidden className="text-black/50" />
                  </div>
                  <div>
                    <p className="text-[1rem] leading-snug" lang={i === 3 ? "bn" : undefined}>
                      {q.q}
                    </p>
                    <p className="v2-mono mt-3 text-[0.55rem] text-black/45">{q.tags.join(" · ")}</p>
                  </div>
                </div>
              </Reveal>
            ))}
          </ul>
        </div>
      </section>

      {/* Fits your organisation */}
      <section aria-labelledby="fit-title" className="bg-[rgb(var(--v2-soft))] text-[rgb(var(--v2-ink))]">
        <div className="mx-auto max-w-[1440px] px-6 py-24 lg:px-10 lg:py-32">
          <Head
            kicker="Fits your organisation"
            id="fit-title"
            dark={false}
            title={
              <>
                Every desk gets
                <span className="block text-black/45">its own home page.</span>
              </>
            }
            note="We set up your company. Your Factory Admin invites the team. Each person sees and does what their job needs, and nobody approves their own work."
          />
          <ol className="mt-14 grid gap-3 md:grid-cols-3">
            {[
              { icon: ShieldCheck, who: "Super Admin", what: "BunonBrain sets up your company and its first administrator." },
              { icon: Building2, who: "Factory Admin", what: "Your administrator adds floors, lines and people." },
              { icon: Users2, who: `${otherRoleCount} roles`, what: "From the floor to accounts, each with its own menu." },
            ].map((s, i) => (
              <li key={s.who} className="relative border border-black/10 bg-white p-6">
                <Corners />
                <div className="flex items-center justify-between">
                  <span className="v2-mono text-[0.58rem] text-black/40">Step {String(i + 1).padStart(2, "0")}</span>
                  <s.icon size={18} aria-hidden className="text-black/60" />
                </div>
                <p className="mt-6 text-[1.2rem] font-light">{s.who}</p>
                <p className="mt-1 text-[0.86rem] leading-relaxed text-black/55">{s.what}</p>
                {i < 2 && <ArrowRight size={16} aria-hidden className="absolute -right-[0.95rem] top-1/2 z-10 hidden -translate-y-1/2 bg-[rgb(var(--v2-soft))] text-black/40 md:block" />}
              </li>
            ))}
          </ol>
          <div className="mt-3 grid gap-3 sm:grid-cols-2 lg:grid-cols-3">
            {otherRoles.map((g) => (
              <div key={g.group} className="border border-black/10 p-5">
                <p className="v2-mono text-[0.55rem] text-black/45">{g.group}</p>
                <p className="mt-2 text-[0.86rem] leading-relaxed text-black/70">{g.roles.join(" · ")}</p>
              </div>
            ))}
          </div>
        </div>
      </section>

      {/* See it running */}
      <section id="demo-video" aria-labelledby="video-title" className="scroll-mt-24">
        <div className="mx-auto max-w-[1440px] px-6 py-24 lg:px-10 lg:py-32">
          <Head
            kicker="See it running"
            id="video-title"
            title={
              <>
                See it work, <span className="v2-lime">on a running sample factory.</span>
              </>
            }
            note="Open the live demo, or watch a short walkthrough of planning, the floor, quality and documents."
          />
          <div className="relative mx-auto mt-14 max-w-[62rem] border border-site-fg/10 p-2 sm:p-3">
            <Corners />
            <DemoVideo videoId={video?.videoId} title={video?.title} />
          </div>
          <div className="mt-12 flex flex-wrap items-center gap-4">
            <LimeButton href={EXPLORE_DEMO_URL}>Explore Judge Demo</LimeButton>
            <BracketLink href="/product">All modules</BracketLink>
          </div>
        </div>
      </section>

      {/* Trust */}
      <section aria-labelledby="trust-title" className="bg-[rgb(var(--v2-paper))] text-[rgb(var(--v2-ink))]">
        <div className="mx-auto max-w-[1440px] px-6 py-24 lg:px-10 lg:py-32">
          <Head
            kicker="Built to be trusted"
            id="trust-title"
            dark={false}
            title={
              <>
                Smart, and safe to put
                <span className="block">on a production floor.</span>
              </>
            }
          />
          <ul className="mt-14 grid gap-px border border-black/10 bg-black/10 sm:grid-cols-2 lg:grid-cols-3">
            {TRUST.map((t) => (
              <li key={t.title} className="flex gap-4 bg-white p-6">
                <span aria-hidden className="inline-flex size-9 shrink-0 items-center justify-center bg-[rgb(var(--v2-ink))] text-[rgb(var(--v2-lime))]">
                  <t.icon size={17} strokeWidth={1.8} />
                </span>
                <div>
                  <h3 className="text-[1.02rem]">{t.title}</h3>
                  <p className="mt-1 text-[0.86rem] leading-relaxed text-black/55">{t.body}</p>
                </div>
              </li>
            ))}
          </ul>
        </div>
      </section>

      {/* Why now */}
      <section aria-labelledby="now-title">
        <div className="mx-auto grid max-w-[1440px] grid-cols-1 items-start gap-14 px-6 py-24 lg:grid-cols-2 lg:px-10 lg:py-32">
          <div>
            <Kicker>Why now</Kicker>
            <h2 id="now-title" className="mt-5 text-[2rem] font-light leading-[1.15] tracking-[-0.02em] sm:text-[2.5rem]">
              Bangladesh&apos;s biggest industry has to win <span className="v2-lime">on speed and proof.</span>
            </h2>
            <p className="mt-5 max-w-[34rem] text-[0.92rem] leading-relaxed text-site-fg/55">
              Garments earn about four of every five export dollars. The next decade will reward the factories that know what is happening on their
              floor, and can show it.
            </p>
            <ul className="mt-10 divide-y divide-site-fg/10 border-y border-site-fg/10">
              {WHY_NOW.map((w, i) => (
                <li key={w.title} className="flex gap-5 py-5">
                  <span className="v2-mono pt-1 text-[0.58rem] text-site-fg/35">{String(i + 1).padStart(2, "0")}</span>
                  <div>
                    <h3 className="text-[1.02rem]">{w.title}</h3>
                    <p className="mt-1 text-[0.86rem] leading-relaxed text-site-fg/55">{w.body}</p>
                  </div>
                </li>
              ))}
            </ul>
          </div>
          <div>
            <dl className="grid grid-cols-2 gap-3">
              {MARKET.map((m) => (
                <div key={m.label} className="relative border border-site-fg/10 p-5 sm:p-6">
                  <Corners />
                  <dt className="v2-mono text-[0.55rem] text-site-fg/45">{m.label}</dt>
                  <dd>
                    <span className="mt-3 block text-[2.2rem] font-light leading-none tracking-[-0.03em] sm:text-[2.6rem]">{m.value}</span>
                    <span className="mt-2 block text-[0.8rem] text-site-fg/50">{m.note}</span>
                  </dd>
                </div>
              ))}
            </dl>
            <BracketLink href="/about#market" className="mt-4">
              The market and our sources
            </BracketLink>
          </div>
        </div>
      </section>

      {/* FAQ */}
      <section aria-labelledby="faq-title" className="bg-[rgb(var(--v2-soft))] text-[rgb(var(--v2-ink))]">
        <div className="mx-auto grid max-w-[1440px] grid-cols-1 gap-12 px-6 py-24 lg:grid-cols-[minmax(0,0.75fr)_minmax(0,1.25fr)] lg:px-10 lg:py-32">
          <div>
            <Kicker dark={false}>FAQ</Kicker>
            <h2 id="faq-title" className="mt-5 text-[2rem] font-light leading-[1.15] tracking-[-0.02em] sm:text-[2.5rem]">
              Questions we hear often.
            </h2>
            <BracketLink href="/faq" dark={false} className="mt-4">
              All questions
            </BracketLink>
            <p className="mt-8 flex items-start gap-2 text-[0.84rem] text-black/50">
              <Lock size={14} aria-hidden className="mt-0.5 shrink-0" />
              Your data stays your company&apos;s. Each factory&apos;s records and documents are kept apart.
            </p>
          </div>
          <div className="divide-y divide-black/10 border-y border-black/10">
            {FAQS.slice(0, 5).map((f) => (
              <details key={f.q} className="group">
                <summary className="flex min-h-14 cursor-pointer list-none items-center justify-between gap-6 py-4 text-[1rem] [&::-webkit-details-marker]:hidden">
                  {f.q}
                  <Plus size={16} aria-hidden className="shrink-0 text-black/50 transition-transform group-open:rotate-45" />
                </summary>
                <p className="pb-5 pr-10 text-[0.9rem] leading-relaxed text-black/60">{f.a}</p>
              </details>
            ))}
          </div>
        </div>
      </section>

      {/* Request a demo */}
      <section aria-labelledby="req-title">
        <div className="mx-auto max-w-[1440px] px-6 py-24 lg:px-10 lg:py-28">
          <div className="grid items-end gap-10 lg:grid-cols-[minmax(0,1fr)_minmax(0,0.6fr)]">
            <div>
              <Kicker>Request a demo</Kicker>
              <h2 id="req-title" className="mt-5 text-[2.4rem] font-light leading-[1.08] tracking-[-0.02em] sm:text-[3.2rem]">
                Give your factory
                <span className="v2-lime block">a brain.</span>
              </h2>
            </div>
            <div>
              <p className="mb-4 text-[0.86rem] leading-relaxed text-site-fg/55">
                Leave your work email. We&apos;ll show BunonBrain on a running sample factory, then talk about your own lines, documents and people.
              </p>
              <RequestForm />
              <Link href={EXPLORE_DEMO_URL} className="v2-mono mt-4 inline-flex min-h-9 items-center gap-1.5 text-[0.62rem] text-site-fg/60 hover:text-site-accent">
                Or open the live demo now, no password <ArrowRight size={12} aria-hidden />
              </Link>
            </div>
          </div>
        </div>
      </section>
    </div>
  );
}
