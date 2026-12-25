import { ButtonLink, CheckList, Container, CtaBand, PageHero, Section, SectionHeader } from "@/components/site/ui";
import { PlatformDiagram, ScreenFrame, Steps } from "@/components/site/visuals";
import { pageMeta } from "@/lib/site/seo";
import { PLATFORM } from "@/content/site/facts";

export const metadata = pageMeta({
  title: "How it works",
  description: "How BunonBrain goes from the records a garment factory already keeps to shared line status, calculated measures, approved decisions and an audit trail.",
  path: "/how-it-works",
});

/** From signing to the whole factory (sample durations for a mid-size plant). */
const ROLLOUT = [
  { when: "Week 0", title: "Demo and discovery", body: "We walk your team through the live demo and agree the three problems that cost you most: late lines, defects or paperwork." },
  { when: "Day 1", title: "Your company is created", body: "BunonBrain's Super Admin sets up the factory and its lines and creates your Factory Admin, who changes the password on first sign-in." },
  { when: "Days 2–5", title: "Your Factory Admin sets up the team", body: "Departments, floors and people, each with a role; supervisors get their lines. SOPs and policies go into your own knowledge store." },
  { when: "Weeks 1–2", title: "Your data comes in", body: "Workers and RFID cards from a CSV, styles and SMV, running buyer orders with their POs, store items and opening stock." },
  { when: "Optional", title: "Sensors and cameras, one floor first", body: "Machine sensors over MQTT, card readers at the gate and lines, a camera or phone at the QC table. Without hardware, output is entered by hand." },
  { when: "Weeks 3–6", title: "Go live on one floor", body: "A short training for each role on its own menu, two weeks alongside the old way, and a baseline of the numbers you want to improve." },
  { when: "Then", title: "The whole factory, then the group", body: "More floors, then the group's other factories, each kept apart in the same system." },
];

const PHASES = [
  {
    n: "01",
    title: "Set up the plant",
    body: "An administrator creates the factory, its production lines, shifts and styles with SMV, and invites people with the roles they need. Nothing is pre-filled with assumed values.",
    points: ["Factories, lines, shifts and styles", `User accounts with one or more of ${PLATFORM.roles} roles`, "Factory and line scope for every account"],
  },
  {
    n: "02",
    title: "Bring in the data you already have",
    body: "Start with the records the plant keeps today. Output is entered or imported, order documents and garment photos are uploaded, and documents are added to the knowledge base.",
    points: ["Output entry and file import", "PO, tech pack and spec sheet uploads", "Inspection photos", "The medical centre's hospitals, medicines and worker health profiles", "Machine, energy and RFID readings via the ingest API, when ready"],
  },
  {
    n: "03",
    title: "See the same picture",
    body: "BunonBrain calculates line status, efficiency from SMV, WIP, defect rates, DHU and delivery risk from those records, and shows each role what it is responsible for.",
    points: ["Line board and floor alerts in real time", "Quality measures from reviewed inspections", "Order risk against delivery dates", "Medical emergencies to the medical team as they are raised"],
  },
  {
    n: "04",
    title: "Decide, and keep the record",
    body: "Agents and vision models recommend. Plans, line-balancing proposals and agent actions wait in the approval queue for an authorised decision, which is written to the audit log.",
    points: ["Risk-tiered approvals", "Reasons required for rejection", "Append-only audit log"],
  },
];

export default function HowItWorksPage() {
  return (
    <>
      <PageHero
        crumbs={[{ label: "How it works" }]}
        eyebrow="How it works"
        title="From the records you keep to decisions you can stand behind."
        lead="BunonBrain is introduced one step at a time. It starts with information the plant already has and adds sources and automation only when people trust what they see."
        actions={
          <ButtonLink href="/demo" size="lg" arrow>
            See it on a running plant
          </ButtonLink>
        }
      />
      <Section>
        <Container wide>
          <Steps items={PHASES.map((p) => ({ title: p.title, body: p.body }))} />
        </Container>
      </Section>
      {PHASES.map((p, i) => (
        <Section key={p.n} tone={i % 2 === 0 ? "off" : "white"} label={`ph-${p.n}`} className="py-16 md:py-20">
          <Container wide className="grid items-center gap-12 lg:grid-cols-2">
            <div className={i % 2 ? "lg:order-last" : undefined}>
              <p className="font-plexmono text-[3rem] font-medium leading-none text-brand-emerald/30 light:text-brand-emerald/50">{p.n}</p>
              <h2 id={`ph-${p.n}`} className="mt-4 font-heading text-[2rem] font-semibold tracking-[-0.02em] text-brand-text">
                {p.title}
              </h2>
              <p className="mt-4 text-[1.08rem] leading-relaxed text-brand-body">{p.body}</p>
              <CheckList className="mt-7" items={p.points} />
            </div>
            {i === 0 && <PlatformDiagram className="rounded-2xl border border-brand-border bg-white p-4" />}
            {i === 1 && (
              <div className="rounded-2xl border border-brand-border bg-white p-8">
                <p className="font-plexmono text-[0.72rem] uppercase tracking-[0.14em] text-brand-muted">No hardware needed to start</p>
                <p className="mt-4 font-heading text-[1.4rem] font-semibold leading-snug text-brand-text">
                  A built-in simulator produces realistic line and machine readings, so BunonBrain can be evaluated before anything is connected.
                </p>
              </div>
            )}
            {i === 2 && <ScreenFrame src="/site/screens/overview.jpg" alt="Floor overview with line status and key measures, simulated data" />}
            {i === 3 && <ScreenFrame src="/site/screens/approvals.jpg" alt="Approvals queue with reasoning and recommended actions, demo data" />}
          </Container>
        </Section>
      ))}
      <Section label="impl-title">
        <Container wide className="grid gap-12 lg:grid-cols-[minmax(0,0.8fr)_minmax(0,1.2fr)] lg:gap-16">
          <div>
            <SectionHeader
              id="impl-title"
              eyebrow="From signing to go-live"
              title="Start on one floor. Grow from there."
              lead="Every company gets its own space in BunonBrain. We set it up, your Factory Admin brings in the team, and each role starts on its own home page."
            />
            <CheckList
              className="mt-8"
              items={[
                "Your data belongs to your company and is kept apart from every other",
                "No face recognition; camera data never changes pay or attendance",
                "Hardware is optional: start with the records you already keep",
              ]}
            />
          </div>
          <ol className="relative space-y-4">
            {ROLLOUT.map((r) => (
              <li key={r.title} className="grid gap-1 rounded-2xl border border-brand-border bg-white p-5 sm:grid-cols-[7rem_minmax(0,1fr)] sm:gap-5">
                <span className="font-plexmono text-[0.78rem] uppercase tracking-[0.08em] text-brand-marigold-ink">{r.when}</span>
                <div>
                  <p className="font-heading text-[1.05rem] font-semibold text-brand-text">{r.title}</p>
                  <p className="mt-1 text-[0.93rem] leading-relaxed text-brand-body">{r.body}</p>
                </div>
              </li>
            ))}
          </ol>
        </Container>
      </Section>
      <CtaBand />
    </>
  );
}
