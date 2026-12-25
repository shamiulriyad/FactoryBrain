import Link from "next/link";
import { Check, Minus, X } from "lucide-react";
import { ButtonLink, CheckList, Container, CtaBand, Eyebrow, PageHero, Section, SectionHeader, StatusBadge } from "@/components/site/ui";
import { MILESTONES, VALUES } from "@/content/site/company";
import { DOCUMENT_DEPARTMENTS, MARKET, MARKET_SOURCES, PLATFORM, ROLE_GROUPS } from "@/content/site/facts";
import { MODULES } from "@/content/site/modules";
import { pageMeta } from "@/lib/site/seo";

export const metadata = pageMeta({
  title: "About BunonBrain",
  description:
    "BunonBrain builds the operations and documentation system for Bangladesh's ready-made garment factories. The market, the problem, what we have built, who it is for, our mission, values and where we are going.",
  path: "/about",
});

/** How a plant's information is handled today, and with BunonBrain. yes / partly / no. */
type Mark = "yes" | "partly" | "no";
const GAP: { need: string; sheets: Mark; erp: Mark; us: Mark }[] = [
  { need: "Record orders, stock and LCs", sheets: "partly", erp: "yes", us: "yes" },
  { need: "Read email and turn attachments into documents", sheets: "no", erp: "no", us: "yes" },
  { need: "Read values from PDFs and photos, with their source", sheets: "no", erp: "partly", us: "yes" },
  { need: "Check invoice, packing list and LC before the bank does", sheets: "no", erp: "partly", us: "yes" },
  { need: "Match supplier bills to the PO and goods received", sheets: "no", erp: "partly", us: "yes" },
  { need: "Remind before licenses expire and maintenance is due", sheets: "no", erp: "partly", us: "yes" },
  { need: "Approval by risk, with nobody approving their own work", sheets: "no", erp: "partly", us: "yes" },
  { need: "Running in days, in a browser, at a cost small plants can afford", sheets: "yes", erp: "no", us: "yes" },
];

const SEGMENTS = [
  { title: "Mid-sized export factories", body: "800–2,500 workers, their own commercial desk and several buyers: the plants that feel email, LC and approval delays most." },
  { title: "Multi-factory groups", body: "Several factories in one account, each factory's data kept apart, a read-only view for owners and directors." },
  { title: "Smaller factories and subcontractors", body: "Start with one or two departments and the documents buyers ask for, without an ERP project." },
  { title: "Buying houses and mills", body: "Buying houses following orders, samples and LCs for their buyers; textile, dyeing and washing mills with the same paperwork." },
];

const TODAY = [
  "Running live in the cloud: the website, the application and an interactive demo with every role",
  `${MODULES.filter((m) => m.status === "available").length} modules available, each labelled with its status`,
  `${PLATFORM.roles} roles and ${PLATFORM.documentTypes} factory documents in ${PLATFORM.documentDepartments} departments`,
  `A medical centre with ${PLATFORM.medicalRoles} medical roles, live emergencies and ${PLATFORM.medicalDocumentTypes} medical documents, private to the medical team`,
  "Document automation on schedule: daily drafts, missing and overdue notices, license and maintenance reminders",
  `${PLATFORM.automatedTests} automated tests run on every change`,
];

const NEXT = [
  { title: "Bangla interface", body: "Menus and the main forms in Bangla for the floor and the office." },
  { title: "Mobile approvals", body: "Approve and reject from a phone, with the same checks." },
  { title: "Data exchange with existing ERPs", body: "Run beside the ERP a plant already uses, without retyping." },
  { title: "Outlook / Office 365 sign-in", body: "Connect Microsoft mailboxes that no longer allow password sign-in." },
  { title: "Direct PLC and Modbus connectors", body: "Machine data without an MQTT gateway in between." },
];

function MarkIcon({ m, label }: { m: Mark; label: string }) {
  const Icon = m === "yes" ? Check : m === "partly" ? Minus : X;
  const text = m === "yes" ? "Yes" : m === "partly" ? "Partly" : "No";
  return (
    <span
      className={`relative inline-flex size-7 items-center justify-center rounded-full ${
        m === "yes" ? "bg-brand-emerald-light text-brand-emerald-ink" : m === "partly" ? "bg-brand-marigold-light text-brand-marigold-ink" : "bg-brand-offwhite text-brand-muted"
      }`}
    >
      <Icon size={15} aria-hidden strokeWidth={2.2} />
      <span className="sr-only">
        {label}: {text}
      </span>
    </span>
  );
}

function MarkCell({ m, label }: { m: Mark; label: string }) {
  return (
    <td className="px-4 py-3 text-center">
      <MarkIcon m={m} label={label} />
    </td>
  );
}

export default function AboutPage() {
  return (
    <>
      <PageHero
        crumbs={[{ label: "About" }]}
        eyebrow="About BunonBrain"
        title="Technology that respects how garments are made."
        lead="BunonBrain is the operations and documentation system for Bangladesh's ready-made garment factories. We build software that helps the people who run the lines, the merchandising desk, the commercial desk and the store see clearly, catch mistakes early, decide well and keep a record of why."
        actions={
          <>
            <ButtonLink href="/product" size="lg" arrow>
              Explore the product
            </ButtonLink>
            <ButtonLink href="/demo" size="lg" variant="secondary">
              Request a demo
            </ButtonLink>
          </>
        }
      />

      {/* What BunonBrain is */}
      <Section label="what-title">
        <Container wide className="grid gap-12 lg:grid-cols-[minmax(0,0.8fr)_minmax(0,1.2fr)]">
          <div>
            <SectionHeader id="what-title" eyebrow="What BunonBrain is" title="One record of how the plant runs." />
            <div aria-hidden className="site-thread mt-7 w-20" />
          </div>
          <div>
            <div className="space-y-5 text-[1.08rem] leading-[1.8] text-brand-body">
              <p>
                BunonBrain is a single web application that brings production planning, line and machine monitoring, quality
                inspection, merchandising, factory documents, commercial and LC work, compliance, purchasing, store and
                accounts, the factory email inbox, approvals, workforce records and the factory medical centre together. Every module works from the same
                factories, lines, orders, suppliers and people, and every account sees only what its role allows.
              </p>
              <p>
                It is designed around a typical Bangladeshi export plant: knit and woven lines, cutting and finishing sections,
                a commercial desk working with banks, and a workforce in the thousands. The name joins <i>bunon</i>, weaving,
                with the intelligence the system adds alongside the people who do the work.
              </p>
            </div>
            <dl className="mt-10 grid grid-cols-2 gap-4 sm:grid-cols-4">
              {[
                [String(MODULES.filter((m) => m.status === "available").length), "modules"],
                [String(PLATFORM.roles), "roles"],
                [String(PLATFORM.documentTypes), "documents"],
                [String(PLATFORM.documentDepartments), "departments"],
              ].map(([v, l]) => (
                <div key={l} className="rounded-2xl border border-brand-border bg-brand-offwhite p-5">
                  <dt className="sr-only">{l}</dt>
                  <dd>
                    <span className="font-heading text-[2rem] font-semibold leading-none text-brand-marigold-ink">{v}</span>
                    <span className="mt-1.5 block text-[0.9rem] text-brand-body">{l}</span>
                  </dd>
                </div>
              ))}
            </dl>
          </div>
        </Container>
      </Section>

      {/* The market */}
      <Section tone="navy" id="market" label="market-title" className="overflow-hidden">
        <div aria-hidden className="site-weave pointer-events-none absolute inset-0 opacity-40" />
        <Container wide className="relative">
          <div className="grid gap-12 lg:grid-cols-[minmax(0,0.9fr)_minmax(0,1.1fr)]">
            <div>
              <Eyebrow>The industry we build for</Eyebrow>
              <h2 id="market-title" className="mt-3 font-heading text-[2rem] font-semibold leading-[1.1] tracking-[-0.02em] sm:text-[2.5rem]">
                Bangladesh&apos;s biggest industry, still running on paper and email.
              </h2>
              <div className="mt-5 space-y-4 text-[1.05rem] leading-relaxed text-site-fg/75">
                <p>
                  Ready-made garments earned about US$39.3 billion in FY2024-25, roughly four of every five dollars Bangladesh
                  earned from exports. Around 2,100 factories are active BGMEA members, and close to 2,900 operate across all
                  associations.
                </p>
                <p>
                  Each plant moves tens of millions of dollars a year through purchase orders, LCs, invoices, supplier bills and
                  compliance records, yet a 2024 study of 142 textile and apparel plants scored their Industry 4.0 adoption at
                  1.91 out of 5, with digital integration the weakest part. Factories are also closing and opening at a fast
                  pace, so the pressure to work with less waste is real.
                </p>
              </div>
            </div>
            <dl className="grid grid-cols-2 gap-4 self-start">
              {MARKET.map((m) => (
                <div key={m.label} className="rounded-2xl border border-site-fg/10 bg-site-fg/[0.04] p-6">
                  <dt className="sr-only">{m.label}</dt>
                  <dd>
                    <span className="font-heading text-[2.2rem] font-semibold leading-none tracking-[-0.02em] text-brand-marigold-on-dark">{m.value}</span>
                    <span className="mt-2 block font-heading text-[1rem] font-semibold">{m.label}</span>
                    <span className="mt-1 block text-[0.85rem] text-site-fg/60">{m.note}</span>
                  </dd>
                </div>
              ))}
            </dl>
          </div>
          <div className="mt-12 border-t border-site-fg/10 pt-6">
            <p className="font-plexmono text-[0.7rem] uppercase tracking-[0.14em] text-site-fg/50">Sources</p>
            <ul className="mt-3 grid gap-2 text-[0.88rem] sm:grid-cols-2">
              {MARKET_SOURCES.map((s) => (
                <li key={s.href}>
                  <a href={s.href} target="_blank" rel="noopener noreferrer" className="text-site-fg/70 underline-offset-4 hover:text-site-fg hover:underline">
                    {s.label}
                  </a>
                </li>
              ))}
            </ul>
          </div>
        </Container>
      </Section>

      {/* The problem */}
      <Section tone="off" label="why-title">
        <Container wide className="grid gap-12 lg:grid-cols-2">
          <div>
            <SectionHeader id="why-title" eyebrow="Why we are building it" title="The information exists. It arrives too late, and is typed twice." />
            <p className="mt-6 text-[1.05rem] leading-relaxed text-brand-body">
              Plants compete on lead time, quality and compliance with very little margin for error. The same style, PO number,
              quantity and colour breakdown is retyped from the buyer&apos;s PO into the BOM, the booking, the plan, the invoice
              and the packing list. Merchandisers and commercial staff spend hours a day in their inbox. A small mismatch is
              found by the bank, an expired license by the auditor, and a late approval by the shipment date.
            </p>
          </div>
          <div className="relative overflow-hidden rounded-2xl border border-brand-border bg-white p-8">
            <span aria-hidden className="absolute inset-y-0 left-0 w-1 bg-gradient-to-b from-brand-marigold to-brand-marigold/0" />
            <Eyebrow>The problems we solve</Eyebrow>
            <CheckList
              className="mt-5"
              items={[
                "Line and machine problems discovered after the hour is lost.",
                "Plans and actual output compared too late to rebalance.",
                "Buyer, supplier and bank mail read and retyped by hand.",
                "Invoices, packing lists and LCs that disagree, found by the bank.",
                "Supplier bills paid without matching what was ordered and received.",
                "Licenses, drills and maintenance tracked in someone's memory.",
                "Decisions made verbally, leaving no record of who decided and why.",
              ]}
            />
          </div>
        </Container>
      </Section>

      {/* The gap */}
      <Section label="gap-title">
        <Container wide>
          <SectionHeader
            id="gap-title"
            eyebrow="Where BunonBrain fits"
            title="Not another ledger. The layer that catches mistakes before they cost money."
            lead="Most plants work from spreadsheets, paper and email; larger ones add an ERP that records what happened. BunonBrain reads the documents and mail, checks them against each other while they can still be fixed, and can run beside an ERP a plant already has."
          />
          {/* Phones: one card per need, so the BunonBrain column is never off-screen. */}
          <ul className="mt-10 grid gap-3 md:hidden">
            {GAP.map((g) => (
              <li key={g.need} className="rounded-2xl border border-brand-border bg-white p-4">
                <p className="text-[0.95rem] font-medium text-brand-text">{g.need}</p>
                <dl className="mt-3 grid grid-cols-3 gap-2 text-center text-[0.75rem] text-brand-muted">
                  {([["Sheets & email", g.sheets], ["Typical ERP", g.erp], ["BunonBrain", g.us]] as const).map(([label, m]) => (
                    <div key={label}>
                      <dt className={label === "BunonBrain" ? "font-semibold text-brand-emerald-ink" : ""}>{label}</dt>
                      <dd className="mt-1">
                        <MarkIcon m={m} label={label} />
                      </dd>
                    </div>
                  ))}
                </dl>
              </li>
            ))}
          </ul>
          <div className="relative mt-12 hidden overflow-x-auto rounded-2xl border border-brand-border md:block">
            <table className="w-full min-w-[40rem] text-left">
              <thead className="bg-brand-offwhite">
                <tr className="text-[0.85rem] text-brand-muted">
                  <th scope="col" className="px-4 py-3 font-medium">What a plant needs</th>
                  <th scope="col" className="px-4 py-3 text-center font-medium">Spreadsheets & email</th>
                  <th scope="col" className="px-4 py-3 text-center font-medium">A typical factory ERP</th>
                  <th scope="col" className="px-4 py-3 text-center font-semibold text-brand-emerald-ink">BunonBrain</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-brand-border">
                {GAP.map((g) => (
                  <tr key={g.need}>
                    <th scope="row" className="px-4 py-3 text-[0.95rem] font-normal text-brand-text">{g.need}</th>
                    <MarkCell m={g.sheets} label="Spreadsheets and email" />
                    <MarkCell m={g.erp} label="A typical factory ERP" />
                    <MarkCell m={g.us} label="BunonBrain" />
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          <p className="mt-3 text-[0.82rem] text-brand-muted">ERPs differ; &ldquo;partly&rdquo; means some products offer it, usually with customisation.</p>
        </Container>
      </Section>

      {/* What we have built */}
      <Section tone="off" label="built-title">
        <Container wide>
          <div className="flex flex-wrap items-end justify-between gap-6">
            <SectionHeader
              id="built-title"
              eyebrow="What we have built"
              title={`${PLATFORM.documentTypes} factory documents across ${PLATFORM.documentDepartments} departments.`}
              lead="Reports generated from the records, forms that fill and calculate themselves, checks between documents, approval by risk and exports to PDF, Excel and Word, alongside planning, monitoring, quality and workforce modules."
            />
            <ButtonLink href="/product" variant="secondary" arrow>
              All modules
            </ButtonLink>
          </div>
          <ul className="mt-12 grid gap-4 md:grid-cols-2 lg:grid-cols-3">
            {DOCUMENT_DEPARTMENTS.map((d) => (
              <li key={d.name} className="rounded-2xl border border-brand-border bg-white p-6">
                <p className="font-heading text-[1.08rem] font-semibold text-brand-text">{d.name}</p>
                <p className="mt-2 text-[0.92rem] leading-relaxed text-brand-body">{d.examples}</p>
              </li>
            ))}
          </ul>
        </Container>
      </Section>

      {/* Who it is for */}
      <Section label="for-title">
        <Container wide>
          <SectionHeader id="for-title" eyebrow="Who it is for" title="Built for the plants that feel the paperwork most." />
          <div className="mt-12 grid gap-5 md:grid-cols-2 lg:grid-cols-4">
            {SEGMENTS.map((s, i) => (
              <div key={s.title} className="relative overflow-hidden rounded-2xl border border-brand-border bg-white p-7">
                <span aria-hidden className="absolute inset-x-0 top-0 h-1 bg-gradient-to-r from-brand-emerald to-brand-marigold/60" />
                <span className="font-heading text-[1.3rem] font-semibold leading-none text-brand-marigold-ink">{String(i + 1).padStart(2, "0")}</span>
                <h3 className="mt-4 font-heading text-[1.15rem] font-semibold text-brand-text">{s.title}</h3>
                <p className="mt-2 leading-relaxed text-brand-body">{s.body}</p>
              </div>
            ))}
          </div>
        </Container>
      </Section>

      {/* Roles */}
      <Section tone="mint" label="roles-title">
        <Container wide className="grid gap-12 lg:grid-cols-[minmax(0,0.8fr)_minmax(0,1.2fr)]">
          <SectionHeader
            id="roles-title"
            eyebrow="Every desk of the plant"
            title={`${PLATFORM.roles} roles, one access model.`}
            lead="Each role has its own menu and home page. Access is checked by the server on every request, each factory's data is kept apart, and nobody approves their own work."
          />
          <div className="grid gap-4 sm:grid-cols-2">
            {ROLE_GROUPS.map((g) => (
              <div key={g.group} className="rounded-2xl border border-brand-emerald/15 bg-site-fg/[0.03] p-5">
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
        </Container>
      </Section>

      {/* Mission and vision */}
      <Section label="mv-title">
        <Container wide>
          <h2 id="mv-title" className="sr-only">
            Mission and vision
          </h2>
          <div className="grid gap-6 md:grid-cols-2">
            <div className="site-cta relative overflow-hidden rounded-3xl p-10 text-site-fg">
              <div aria-hidden className="site-weave pointer-events-none absolute inset-0" />
              <p className="site-eyebrow relative font-plexmono text-[0.72rem] uppercase tracking-[0.16em] text-brand-marigold-on-dark">Our mission</p>
              <p className="relative mt-4 font-heading text-[1.6rem] font-semibold leading-snug">
                Give every garment factory one trustworthy view of its operations, and the tools to act on it responsibly.
              </p>
            </div>
            <div className="rounded-3xl border border-brand-border bg-brand-emerald-light/40 p-10">
              <p className="site-eyebrow font-plexmono text-[0.72rem] uppercase tracking-[0.16em] text-brand-marigold-ink">Our vision</p>
              <p className="mt-4 font-heading text-[1.6rem] font-semibold leading-snug text-brand-text">
                A Bangladeshi garment industry where decisions on every floor are made on current, shared and verifiable information.
              </p>
            </div>
          </div>
          <p className="mt-6">
            <Link href="/about/mission" className="font-medium text-brand-emerald-ink underline-offset-4 hover:underline">
              Read our mission and vision in full
            </Link>
          </p>
        </Container>
      </Section>

      {/* Values */}
      <Section tone="warm" label="values-title">
        <Container wide>
          <SectionHeader id="values-title" eyebrow="Our core values" title="What we hold ourselves to" />
          <div className="mt-12 grid gap-5 md:grid-cols-2 lg:grid-cols-3">
            {VALUES.map((v, i) => (
              <div key={v.title} className="relative overflow-hidden rounded-2xl border border-brand-marigold/20 bg-site-fg/[0.03] p-7">
                <span aria-hidden className="absolute inset-x-0 top-0 h-1 bg-gradient-to-r from-brand-marigold to-brand-emerald/60" />
                <span className="font-heading text-[1.4rem] font-semibold leading-none text-brand-marigold-ink">{String(i + 1).padStart(2, "0")}</span>
                <h3 className="mt-4 font-heading text-[1.2rem] font-semibold text-brand-text">{v.title}</h3>
                <p className="mt-2 leading-relaxed text-brand-body">{v.body}</p>
              </div>
            ))}
          </div>
        </Container>
      </Section>

      {/* Approach */}
      <Section label="approach-title">
        <Container wide className="grid gap-12 lg:grid-cols-2">
          <SectionHeader
            id="approach-title"
            eyebrow="Our approach to RMG technology"
            title="Floor first. Evidence always. People in charge."
            lead="We build for supervisors, merchandisers, commercial officers and managers who have little time and no patience for black boxes."
          />
          <CheckList
            items={[
              "Start from the records and mail a plant already has; never require new hardware to begin.",
              "Calculate measures from records with documented formulas; never fill gaps with guesses.",
              "Check documents against each other while mistakes can still be fixed.",
              "Let AI read, suggest and draft; let people verify, decide and send, with every decision recorded.",
              "Enforce access on the server, by role, factory and line.",
              "Label simulated, demo and planned features plainly.",
            ]}
          />
        </Container>
      </Section>

      {/* Today and next */}
      <Section tone="off" label="today-title">
        <Container wide className="grid gap-12 lg:grid-cols-2">
          <div>
            <SectionHeader id="today-title" eyebrow="Where we are today" title="Built, tested and running." />
            <CheckList className="mt-8" items={TODAY} />
          </div>
          <div>
            <Eyebrow>What comes next</Eyebrow>
            <ul className="mt-5 grid gap-3">
              {NEXT.map((n) => (
                <li key={n.title} className="flex items-start justify-between gap-4 rounded-2xl border border-brand-border bg-white p-5">
                  <div>
                    <p className="font-heading font-semibold text-brand-text">{n.title}</p>
                    <p className="mt-1 text-[0.93rem] leading-relaxed text-brand-body">{n.body}</p>
                  </div>
                  <StatusBadge status="planned" />
                </li>
              ))}
            </ul>
            <p className="mt-3 text-[0.82rem] text-brand-muted">Planned work has no committed date.</p>
          </div>
        </Container>
      </Section>

      {/* Milestones */}
      <Section label="ms-title">
        <Container wide>
          <div className="flex flex-wrap items-end justify-between gap-6">
            <SectionHeader id="ms-title" eyebrow="How the product has grown" title="Recent milestones" />
            <ButtonLink href="/about/story" variant="secondary" arrow>
              Our story
            </ButtonLink>
          </div>
          <ol className="mt-12 grid gap-5 md:grid-cols-2 lg:grid-cols-4">
            {MILESTONES.slice(-4).map((m) => (
              <li key={m.title} className="rounded-2xl border border-brand-border bg-white p-6">
                <p className="font-plexmono text-[0.72rem] uppercase tracking-[0.12em] text-brand-emerald-ink">{m.date}</p>
                <p className="mt-2 font-heading text-[1.1rem] font-semibold text-brand-text">{m.title}</p>
                <p className="mt-1.5 text-[0.92rem] leading-relaxed text-brand-body">{m.body}</p>
              </li>
            ))}
          </ol>
        </Container>
      </Section>

      <CtaBand />
    </>
  );
}
