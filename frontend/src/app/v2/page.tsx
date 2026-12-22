import Image from "next/image";
import Link from "next/link";
import { ArrowUpRight, BookOpen, Cog, FileCheck2, Gauge, ScanSearch, ShieldCheck, Timer, Workflow } from "lucide-react";
import { Header } from "@/components/v2/Header";
import { Hero } from "@/components/v2/Hero";
import { HowSteps } from "@/components/v2/HowSteps";
import { DecisionFile } from "@/components/v2/DecisionFile";
import { RequestForm } from "@/components/v2/RequestForm";
import { Reveal } from "@/components/v2/Reveal";
import { BracketLink, Corners, Kicker, Tag } from "@/components/v2/ui";
import { BrandSymbol } from "@/components/v2/BrandMark";
import { WORDMARK_BRAIN, WORDMARK_BUNON } from "@/components/v2/wordmark-paths";
import { PLATFORM } from "@/content/site/facts";

const FOUR = [
  { n: "01", title: "The signal", body: "What happened on the floor, seen live." },
  { n: "02", title: "The evidence", body: "The records, photos and documents behind it." },
  { n: "03", title: "The proposal", body: "What to do about it, and how risky it is." },
  { n: "04", title: "The decision", body: "A person approves. It is recorded for good." },
];

const LAYERS = [
  { id: "L01", name: "Senses", body: "Cameras, machine sensors, card readers, hourly output and documents.", img: "/v2/layer-needle.webp", alt: "A sewing machine needle at work", off: "lg:mt-12", h: "h-56 lg:h-64" },
  { id: "L02", name: "Memory", body: "Each company's manuals, SOPs and buyer rules, and every stock movement.", img: "/site/screens/brain.jpg", alt: "BunonBrain's Factory Brain map", off: "lg:mt-0", h: "h-44 lg:h-52" },
  { id: "L03", name: "Thinking", body: "Eight AI agents, a verified Excel analyst, analysis and planning.", img: "/site/screens/floor-board.jpg", alt: "BunonBrain floor board with line efficiency", off: "lg:mt-24", h: "h-48 lg:h-56" },
  { id: "L04", name: "Actions", body: "Approvals, alerts to the right person, and the medical centre.", img: "/site/screens/approvals.jpg", alt: "BunonBrain approvals queue", off: "lg:mt-6", h: "h-52 lg:h-60" },
  { id: "L05", name: "Guard", body: `${PLATFORM.roles} roles, factory and line scope, and an audit log nobody can edit.`, img: "/v2/layer-plate.webp", alt: "A sewing machine's needle plate", off: "lg:mt-16", h: "h-40 lg:h-48" },
];

const QUESTIONS = [
  { q: "Which line will miss today's target, and why?", tags: ["Senses", "Thinking"], icon: Gauge },
  { q: "Why do open seams keep coming back on line 3?", tags: ["Senses", "Thinking", "Actions"], icon: ScanSearch },
  { q: "Which machine stopped the most this week, and for how long?", tags: ["Senses", "Actions"], icon: Cog },
  { q: "সুই ভাঙলে কী করতে হবে? What does our needle policy say?", tags: ["Memory", "Thinking"], icon: BookOpen },
  { q: "Does this supplier bill match the PO and the goods we received?", tags: ["Memory", "Thinking", "Guard"], icon: FileCheck2 },
  { q: "Which orders are at risk before the ex-factory date?", tags: ["Thinking", "Actions"], icon: Timer },
];

const FOOT = [
  { title: "Home", links: [["Overview", "#overview"], ["How it works", "#how"], ["Five layers", "#layers"], ["Inside a decision", "#decision"], ["Questions", "#questions"]] },
  { title: "Platform", links: [["The Factory Brain", "/platform"], ["Impact", "/impact"], ["Why BunonBrain", "/why-bunonbrain"], ["All modules", "/product"], ["Explore Judge Demo", "/explore-demo"]] },
  { title: "Company", links: [["About", "/about"], ["Our mission", "/about/mission"], ["Careers", "/careers"], ["News", "/news"], ["Classic site", "/"]] },
  { title: "Contact", links: [["Contact form", "/contact"], ["Request a demo", "/demo"], ["Support", "/support"], ["FAQ", "/faq"]] },
];

/** Ellipses that all meet at the core, five a side, as in "every part, wired into one core". */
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

export default function V2HomePage() {
  return (
    <>
      <Header />
      <main id="main">
        <Hero />

        {/* 02 · Overview */}
        <section id="overview" aria-labelledby="ov-title" className="scroll-mt-20 border-t border-white/10">
          <div className="mx-auto grid max-w-[1440px] gap-12 px-6 py-24 lg:grid-cols-[minmax(0,0.6fr)_minmax(0,1.4fr)] lg:px-10 lg:py-32">
            <Kicker className="self-start">Overview</Kicker>
            <Reveal>
              <h2 id="ov-title" className="text-[1.6rem] font-light leading-[1.35] tracking-[-0.01em] sm:text-[2.1rem]">
                BunonBrain reads the floor, the machines, the people and the paperwork as one picture, then tells the right person what to do
                while there is still time to do it.
              </h2>
              <p className="mt-8 max-w-[44rem] text-[1.1rem] font-light leading-relaxed text-white/55 sm:text-[1.3rem]">
                Built for owners, managers and every desk of a garment plant. Every proposal shows its evidence, waits for a person to approve it,
                and leaves a record nobody can change.
              </p>
            </Reveal>
          </div>
          <div className="mx-auto max-w-[1440px] px-6 pb-20 lg:px-10">
            <div className="flex items-end justify-between border-b border-white/10 pb-3">
              <p className="v2-mono text-[0.6rem] text-white/45">Every decision, four parts</p>
              <span className="hidden sm:block">
                <BracketLink href="#decision">Inside a decision</BracketLink>
              </span>
            </div>
            <ol className="grid sm:grid-cols-2 lg:grid-cols-4">
              {FOUR.map((f, i) => (
                <Reveal as="li" key={f.n} delay={i * 90} className="relative border-white/10 py-8 sm:pr-8 lg:border-l lg:pl-6 lg:first:border-l-0 lg:first:pl-0">
                  <span aria-hidden className="absolute -top-[3px] left-0 size-[5px] bg-[rgb(var(--v2-lime))] lg:left-[-3px] lg:first:left-0" />
                  <p className="v2-mono text-[0.6rem] text-white/40">{f.n}</p>
                  <h3 className="mt-3 text-[1.25rem] font-light">{f.title}</h3>
                  <p className="mt-2 text-[0.86rem] text-white/50">{f.body}</p>
                </Reveal>
              ))}
            </ol>
          </div>
        </section>

        {/* 03 · How it works (light) */}
        <section id="how" aria-labelledby="how-title" className="scroll-mt-20 bg-[#FCFCFC] text-[rgb(var(--v2-ink))]">
          <div className="mx-auto max-w-[1440px] px-6 py-24 lg:px-10 lg:py-32">
            <div className="grid gap-8 lg:grid-cols-[minmax(0,1fr)_minmax(0,0.6fr)]">
              <div>
                <Kicker dark={false}>How it works</Kicker>
                <h2 id="how-title" className="mt-5 text-[2.2rem] font-light leading-[1.1] tracking-[-0.02em] sm:text-[2.8rem]">
                  One signal in.
                  <span className="block">One decision out.</span>
                </h2>
              </div>
              <div className="lg:pt-8">
                <p className="text-[0.88rem] leading-relaxed text-black/55">
                  No new dashboard to learn. The brain watches the floor, works out what matters and brings it to the person responsible, with a
                  proposal they can approve or reject.
                </p>
                <BracketLink href="/platform" dark={false} className="mt-3">
                  Read about the brain
                </BracketLink>
              </div>
            </div>
            <HowSteps />
          </div>
        </section>

        {/* 04 · Five layers */}
        <section id="layers" aria-labelledby="layers-title" className="scroll-mt-20">
          <div className="mx-auto max-w-[1440px] px-6 py-24 lg:px-10 lg:py-32">
            <div className="grid gap-8 lg:grid-cols-[minmax(0,1fr)_minmax(0,0.5fr)]">
              <div>
                <Kicker>How BunonBrain reads</Kicker>
                <h2 id="layers-title" className="mt-5 text-[2.2rem] font-light tracking-[-0.02em] sm:text-[2.8rem]">
                  Five layers. <span className="v2-lime">One brain.</span>
                </h2>
              </div>
              <p className="text-[0.86rem] leading-relaxed text-white/50 lg:pt-6">
                A factory already produces everything it needs to run well: readings, records, documents. BunonBrain reads them together, so a
                change in one is checked against the others before it becomes an alert.
              </p>
            </div>
            <ul className="mt-14 grid grid-cols-2 gap-x-3 gap-y-10 md:grid-cols-3 lg:grid-cols-5">
              {LAYERS.map((l, i) => (
                <Reveal as="li" key={l.id} delay={i * 110}>
                  <div className={`relative ${l.off}`}>
                    <div className={`relative ${l.h} overflow-hidden border border-white/10`}>
                      <Image src={l.img} alt={l.alt} fill sizes="(min-width: 1024px) 18vw, 45vw" className={`${l.img.startsWith("/site/") ? "v2-gray-shot" : "v2-gray"} object-cover object-top`} />
                    </div>
                    <Tag className="absolute left-2 top-2">
                      {l.id} · {l.name}
                    </Tag>
                    <span aria-hidden className="v2-corner -left-[3px] -top-[3px]" />
                    <span aria-hidden className="v2-corner -bottom-[3px] -right-[3px]" />
                  </div>
                  <p className="v2-mono mt-5 text-[0.58rem] text-white/40">{l.id}</p>
                  <h3 className="mt-1 text-[1.05rem]">{l.name}</h3>
                  <p className="mt-1 text-[0.8rem] leading-relaxed text-white/50">{l.body}</p>
                </Reveal>
              ))}
            </ul>
          </div>
        </section>

        {/* 05 · Connected (light grey) */}
        <section aria-labelledby="con-title" className="v2-grid bg-[rgb(var(--v2-paper))] text-[rgb(var(--v2-ink))]">
          <div className="mx-auto max-w-[1440px] px-6 py-20 lg:px-10 lg:py-28">
            <Reveal className="-mx-6 overflow-hidden sm:mx-0">
              <div className="-ml-[35%] w-[170%] sm:ml-0 sm:w-full">
                <Connected />
              </div>
            </Reveal>
            <div className="mt-10 grid gap-8 lg:grid-cols-[minmax(0,1fr)_minmax(0,0.5fr)]">
              <div>
                <Kicker dark={false}>Connected end to end</Kicker>
                <h2 id="con-title" className="mt-5 text-[2rem] font-light leading-[1.15] tracking-[-0.02em] sm:text-[2.5rem]">
                  Every part, wired
                  <span className="block text-black/45">into one core.</span>
                </h2>
              </div>
              <p className="text-[0.86rem] leading-relaxed text-black/55 lg:pt-10">
                A stopped machine, a late line and a missing document usually live in three different places. In BunonBrain they reach the same
                core, so the cause is found once and the right person hears about it once.
              </p>
            </div>
          </div>
        </section>

        {/* 06 · Decisions, not dashboards */}
        <section id="decision" aria-labelledby="dec-title" className="scroll-mt-20">
          <div className="mx-auto grid max-w-[1440px] grid-cols-1 items-start gap-14 px-6 py-24 lg:grid-cols-[minmax(0,0.8fr)_minmax(0,1.2fr)] lg:px-10 lg:py-32">
            <div>
              <Kicker>Inside a decision</Kicker>
              <h2 id="dec-title" className="mt-5 text-[2.2rem] font-light tracking-[-0.02em] sm:text-[2.6rem]">
                Decisions, <span className="v2-lime">not dashboards.</span>
              </h2>
              <p className="mt-4 max-w-[26rem] text-[0.86rem] leading-relaxed text-white/50">
                Every proposal comes back in the same shape, so it can be read in a minute and challenged in detail.
              </p>
              <ol className="mt-10 divide-y divide-white/10 border-y border-white/10">
                {[
                  { icon: Gauge, t: "The signal", s: "What changed, where and since when" },
                  { icon: ScanSearch, t: "The evidence", s: "Records behind it, each one cited" },
                  { icon: Workflow, t: "The proposal", s: "What to do, and its risk" },
                  { icon: ShieldCheck, t: "The decision", s: "Who approved it, logged for good" },
                ].map((r, i) => (
                  <li key={r.t} className="flex items-center gap-5 py-4">
                    <span className="v2-mono w-6 text-[0.58rem] text-white/35">{String(i + 1).padStart(2, "0")}</span>
                    <r.icon size={16} aria-hidden className="v2-lime shrink-0" />
                    <div>
                      <p className="text-[0.95rem]">{r.t}</p>
                      <p className="text-[0.78rem] text-white/45">{r.s}</p>
                    </div>
                  </li>
                ))}
              </ol>
            </div>
            <Reveal>
              <DecisionFile />
              <p className="v2-mono mt-3 text-[0.55rem] text-white/40">A sample decision, in the shape every proposal takes</p>
            </Reveal>
          </div>
        </section>

        {/* 07 · A number vs the brain */}
        <section aria-labelledby="num-title" className="border-t border-white/10">
          <div className="mx-auto grid max-w-[1440px] items-center gap-14 px-6 py-24 lg:grid-cols-2 lg:px-10 lg:py-32">
            <Reveal>
              <Kicker>Example · sample data</Kicker>
              <p className="v2-mono mt-10 text-[0.6rem] text-white/50">Line 4 · output against plan</p>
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
                  <span key={i} className={`aspect-square rounded-full ${i < 4 ? "bg-[rgb(var(--v2-lime))]" : "bg-white/[0.12]"}`} />
                ))}
              </div>
              <p className="v2-mono mt-3 text-[0.55rem] text-white/40">4 of 40 lines below plan at 10:00</p>
            </Reveal>
            <div>
              <h2 id="num-title" className="text-[1.7rem] font-light leading-[1.25] tracking-[-0.01em] sm:text-[2.1rem]">
                <span className="v2-lime">A number says what changed.</span>
                <span className="block">BunonBrain says what to do.</span>
              </h2>
              <div className="relative mt-12 h-56">
                <svg aria-hidden className="absolute inset-0 h-full w-full" viewBox="0 0 100 100" preserveAspectRatio="none">
                  <path d="M14 13 L40 50 L78 25 M40 50 L72 82" fill="none" stroke="#FFFFFF" strokeOpacity="0.22" vectorEffect="non-scaling-stroke" />
                </svg>
                {[
                  { t: "Which line?", x: "4%", y: "6%" },
                  { t: "Why?", x: "36%", y: "42%" },
                  { t: "Since when?", x: "72%", y: "18%" },
                  { t: "What now? Who decides?", x: "62%", y: "76%" },
                ].map((b) => (
                  <span key={b.t} className="v2-mono absolute border border-white/20 bg-[rgb(var(--v2-ink))] px-2 py-1 text-[0.55rem] text-white/80" style={{ left: b.x, top: b.y }}>
                    <Corners inset={-2} />
                    {b.t}
                  </span>
                ))}
              </div>
              <p className="mt-6 max-w-[30rem] text-[0.86rem] leading-relaxed text-white/45">
                A dashboard shows that line 4 is down. BunonBrain shows when it began, what is causing it, which order it puts at risk, and a fix
                waiting for the manager.
              </p>
            </div>
          </div>
        </section>

        {/* 08 · Questions (light grey) */}
        <section id="questions" aria-labelledby="q-title" className="scroll-mt-20 bg-[rgb(var(--v2-paper))] text-[rgb(var(--v2-ink))]">
          <div className="mx-auto max-w-[1440px] px-6 py-24 lg:px-10 lg:py-32">
            <div className="grid gap-8 lg:grid-cols-[minmax(0,1fr)_minmax(0,0.45fr)]">
              <div>
                <Kicker dark={false}>Example questions</Kicker>
                <h2 id="q-title" className="mt-5 text-[2rem] font-light leading-[1.15] tracking-[-0.02em] sm:text-[2.5rem]">
                  Questions factories bring, and how
                  <span className="block">each one becomes a decision.</span>
                </h2>
              </div>
              <p className="text-[0.82rem] leading-relaxed text-black/50 lg:pt-12">
                Written to show the range of questions BunonBrain is built for. Ask them in Bangla or English.
              </p>
            </div>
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

        {/* 09 · Request + footer */}
        <section aria-labelledby="req-title" className="relative overflow-hidden">
          <div className="mx-auto max-w-[1440px] px-6 pt-24 lg:px-10 lg:pt-28">
            <div className="grid items-end gap-10 border-b border-white/10 pb-14 lg:grid-cols-[minmax(0,1fr)_minmax(0,0.6fr)]">
              <div>
                <Kicker>Request a demo</Kicker>
                <h2 id="req-title" className="mt-5 text-[2.4rem] font-light leading-[1.08] tracking-[-0.02em] sm:text-[3.2rem]">
                  Your factory in.
                  <span className="v2-lime block">One clear picture back.</span>
                </h2>
              </div>
              <div>
                <p className="mb-4 text-[0.82rem] leading-relaxed text-white/50">
                  Leave your work email. We&apos;ll show BunonBrain on a running sample factory and talk about your own lines. Or open the live demo
                  now, no password needed.
                </p>
                <RequestForm />
                <Link href="/explore-demo" className="v2-mono mt-4 inline-flex min-h-9 items-center gap-1.5 text-[0.62rem] text-white/60 hover:text-[rgb(var(--v2-lime))]">
                  Explore Judge Demo <ArrowUpRight size={12} aria-hidden />
                </Link>
              </div>
            </div>
          </div>

          <footer className="mx-auto max-w-[1440px] px-6 lg:px-10">
            <div className="grid grid-cols-2 gap-10 py-14 md:grid-cols-4">
              {FOOT.map((g) => (
                <nav key={g.title} aria-label={g.title}>
                  <p className="v2-mono text-[0.6rem] text-white/40">{g.title}</p>
                  <ul className="mt-4 space-y-2">
                    {g.links.map(([label, href]) => (
                      <li key={href}>
                        <Link href={href} className="text-[0.84rem] text-white/70 hover:text-[rgb(var(--v2-lime))]">
                          {label}
                        </Link>
                      </li>
                    ))}
                  </ul>
                </nav>
              ))}
            </div>
            <div className="v2-mono flex flex-wrap items-center justify-between gap-4 border-t border-white/10 py-5 text-[0.58rem] text-white/45">
              <p>© {new Date().getFullYear()} BunonBrain · Dhaka · GMT+6</p>
              <div className="flex items-center gap-5">
                <Link href="/legal/privacy-policy" className="hover:text-white">Privacy</Link>
                <Link href="/legal/terms-of-service" className="hover:text-white">Terms</Link>
                <a href="#top" className="v2-bg-lime px-2 py-1">Back to top</a>
              </div>
            </div>
            {/* The giant outlined wordmark */}
            <div className="relative mb-6 mt-4 select-none" aria-hidden>
              <span className="v2-corner -left-[3px] -top-[3px]" />
              <span className="v2-corner -right-[3px] -top-[3px]" />
              <span className="v2-corner -bottom-[3px] -left-[3px]" />
              <span className="v2-corner -bottom-[3px] -right-[3px]" />
              <svg viewBox="51.2 10.4 160.2 27.2" className="h-auto w-full">
                <path d={WORDMARK_BUNON} className="v2-outline-text" vectorEffect="non-scaling-stroke" />
                <path d={WORDMARK_BRAIN} className="v2-outline-text" vectorEffect="non-scaling-stroke" />
              </svg>
            </div>
            <div className="flex justify-center pb-10">
              <BrandSymbol size={28} tone="onDark" />
            </div>
          </footer>
        </section>
      </main>
    </>
  );
}
