import { ArrowRight, CheckCircle2, EyeOff, Gauge, HandCoins, Users2 } from "lucide-react";
import { ButtonLink, Container, CtaBand, PageHero, Section, SectionHeader } from "@/components/site/ui";
import { IMPACT, KPIS, OUTCOMES } from "@/content/site/brain";
import { pageMeta } from "@/lib/site/seo";

export const metadata = pageMeta({
  title: "Impact",
  description:
    "Where BunonBrain changes a garment factory's day: on-time shipments, fewer defects and less paperwork, department by department, and how the results are measured on your own lines in a pilot.",
  path: "/impact",
});

/** Industry figures, each with its published source. */
const COSTS = [
  {
    value: "38–40%",
    label: "typical line efficiency in Bangladesh",
    note: "against about 55–57% in China, in a widely cited industry comparison",
    source: { label: "Technopak, cited in the Lahore Journal of Economics", href: "https://lahoreschoolofeconomics.edu.pk/assets/uploads/lje/Volume21/09_Chaudhry_and_Faran.pdf" },
  },
  {
    value: "$10.4k",
    label: "output per worker a year",
    note: "against $12.7k in Vietnam and $23.8k in China",
    source: { label: "APO data reported by The Business Standard", href: "https://www.tbsnews.net/economy/rmg/rmgs-low-labour-productivity-major-post-ldc-challenge-319465" },
  },
  {
    value: "2–5%",
    label: "defects per hundred units, typical",
    note: "every defective piece costs fabric, time and sometimes a carton",
    source: { label: "IEOM Bangladesh 2025 proceedings", href: "https://ieomsociety.org/proceedings/bangladesh2025/288.pdf" },
  },
  {
    value: "$6–8/kg",
    label: "air freight to save a late order",
    note: "or a discount from the buyer when the shipment is late",
    source: { label: "Apparel Resources", href: "https://apparelresources.com/business-news/trade/bangladeshi-apparel-shippers-experiencing-delays-must-pay-resort-air-freight/" },
  },
];

const PILOT = [
  { title: "Agree the measures", body: "Pick the lines and the few numbers that matter most to you." },
  { title: "Take a baseline", body: "Four weeks of the factory's own records, before anything changes." },
  { title: "Run the pilot", body: "Eight to twelve weeks on the same lines and similar styles." },
  { title: "Sign the result", body: "A one-page before-and-after, checked by your factory manager." },
];

export default function ImpactPage() {
  return (
    <>
      <PageHero
        crumbs={[{ label: "Impact" }]}
        eyebrow="Impact"
        title="Less chasing. More shipping."
        lead="Information that used to arrive tomorrow arrives now, at the desk of the person who can act on it. Here is what that changes in each department, and how we measure it with you."
        actions={
          <>
            <ButtonLink href="/demo" size="lg" arrow>
              Plan a pilot
            </ButtonLink>
            <ButtonLink href="/platform" size="lg" variant="secondary">
              How it works inside
            </ButtonLink>
          </>
        }
      />

      {/* Outcomes */}
      <Section label="out-title">
        <Container wide>
          <SectionHeader id="out-title" eyebrow="Three outcomes" title="What a factory buys BunonBrain for." />
          <div className="mt-12 grid gap-5 lg:grid-cols-3">
            {OUTCOMES.map((o) => (
              <div key={o.title} className="rounded-3xl border border-brand-border p-7">
                <h3 className="font-heading text-[1.45rem] font-semibold text-brand-text">{o.title}</h3>
                <p className="mt-2 leading-relaxed text-brand-body">{o.lead}</p>
                <p className="mt-5 border-t border-brand-border pt-4 text-[0.9rem] text-brand-body">
                  <span className="font-medium text-brand-text">Less of: </span>
                  {o.reduces}
                </p>
              </div>
            ))}
          </div>
        </Container>
      </Section>

      {/* Where the money goes today */}
      <Section tone="navy" label="cost-title" className="overflow-hidden">
        <div aria-hidden className="site-weave pointer-events-none absolute inset-0 opacity-40" />
        <Container wide className="relative">
          <div className="max-w-[46rem]">
            <p className="site-eyebrow font-plexmono text-[0.72rem] font-medium uppercase tracking-[0.16em]">Where the money goes today</p>
            <h2 id="cost-title" className="mt-3 font-heading text-[2rem] font-semibold leading-[1.1] tracking-[-0.02em] sm:text-[2.5rem]">
              The gap is in lost hours, rework and late boxes.
            </h2>
            <p className="mt-5 text-[1.05rem] leading-relaxed text-site-fg/70">
              Published figures for the industry. Your own numbers will differ, which is why a pilot starts by measuring them.
            </p>
          </div>
          <dl className="mt-12 grid gap-4 sm:grid-cols-2 lg:grid-cols-4">
            {COSTS.map((c) => (
              <div key={c.label} className="flex flex-col rounded-2xl border border-site-fg/10 bg-site-fg/[0.04] p-6">
                <dt className="sr-only">{c.label}</dt>
                <dd className="flex flex-1 flex-col">
                  <span className="font-heading text-[2.3rem] font-semibold leading-none tracking-[-0.02em] text-brand-marigold-on-dark">{c.value}</span>
                  <span className="mt-3 block font-heading text-[1rem] font-semibold">{c.label}</span>
                  <span className="mt-1 block flex-1 text-[0.86rem] text-site-fg/60">{c.note}</span>
                  <a href={c.source.href} target="_blank" rel="noopener noreferrer" className="mt-4 text-[0.78rem] text-site-fg/50 underline underline-offset-2 hover:text-site-fg">
                    {c.source.label}
                  </a>
                </dd>
              </div>
            ))}
          </dl>
        </Container>
      </Section>

      {/* Department by department */}
      <Section label="dept-title">
        <Container wide>
          <SectionHeader
            id="dept-title"
            eyebrow="Department by department"
            title="What changes at every desk."
            lead="The work that disappears is the work nobody wanted: retyping, reconciling, chasing and waiting."
          />
          <div className="mt-12 divide-y divide-brand-border overflow-hidden rounded-3xl border border-brand-border">
            {IMPACT.map((d) => (
              <article key={d.area} className="grid gap-4 p-6 md:grid-cols-[minmax(0,0.6fr)_minmax(0,1fr)_minmax(0,1fr)_minmax(0,1fr)] md:gap-6 md:p-7">
                <h3 className="font-heading text-[1.1rem] font-semibold text-brand-text">{d.area}</h3>
                <div>
                  <p className="font-plexmono text-[0.66rem] uppercase tracking-[0.14em] text-brand-muted">Today</p>
                  <p className="mt-1 text-[0.93rem] leading-relaxed text-brand-body">{d.before}</p>
                </div>
                <div>
                  <p className="font-plexmono text-[0.66rem] uppercase tracking-[0.14em] text-brand-emerald-ink">With BunonBrain</p>
                  <p className="mt-1 text-[0.93rem] leading-relaxed text-brand-text">{d.after}</p>
                </div>
                <div className="rounded-2xl bg-brand-offwhite p-4">
                  <p className="font-plexmono text-[0.66rem] uppercase tracking-[0.14em] text-brand-marigold-ink">Work that shrinks</p>
                  <p className="mt-1 text-[0.9rem] leading-relaxed text-brand-body">{d.less}</p>
                </div>
              </article>
            ))}
          </div>
        </Container>
      </Section>

      {/* People */}
      <Section tone="mint" label="people-title">
        <Container wide className="grid items-center gap-12 lg:grid-cols-2">
          <SectionHeader
            id="people-title"
            eyebrow="People first"
            title="Lighter work. The same people. Their rights intact."
            lead="BunonBrain takes the adding-up, the searching and the report-writing off people's desks. It doesn't replace operators or supervisors, and it doesn't watch faces."
          />
          <ul className="grid gap-4">
            {[
              { icon: Users2, text: "Clerks spend their time checking and solving, not typing." },
              { icon: EyeOff, text: "No face recognition. Cameras look at garments, workstations and safety gear." },
              { icon: HandCoins, text: "Camera data never changes anyone's pay, attendance or discipline." },
              { icon: CheckCircle2, text: "Health records stay with the medical team; management sees counts without names." },
            ].map((p) => (
              <li key={p.text} className="flex gap-4 rounded-2xl border border-brand-emerald/15 bg-white p-5">
                <p.icon size={20} aria-hidden className="mt-0.5 shrink-0 text-brand-emerald-ink" />
                <span className="text-brand-text">{p.text}</span>
              </li>
            ))}
          </ul>
        </Container>
      </Section>

      {/* Measured in a pilot */}
      <Section label="kpi-title">
        <Container wide>
          <div className="grid gap-12 lg:grid-cols-[minmax(0,0.8fr)_minmax(0,1.2fr)] lg:gap-16">
            <div>
              <SectionHeader
                id="kpi-title"
                eyebrow="Measured, not promised"
                title="We prove it on your own lines."
                lead="We don't quote savings from other factories. A pilot measures the numbers below before and after, from your own records."
              />
              <ol className="mt-8 space-y-4">
                {PILOT.map((p, i) => (
                  <li key={p.title} className="flex gap-4">
                    <span className="inline-flex size-8 shrink-0 items-center justify-center rounded-full bg-brand-navy font-plexmono text-[0.75rem] text-white">{i + 1}</span>
                    <div>
                      <p className="font-heading font-semibold text-brand-text">{p.title}</p>
                      <p className="text-[0.93rem] text-brand-body">{p.body}</p>
                    </div>
                  </li>
                ))}
              </ol>
            </div>
            <ul className="grid content-start gap-3 sm:grid-cols-2">
              {KPIS.map((k) => (
                <li key={k.name} className="rounded-2xl border border-brand-border p-5">
                  <p className="flex items-center gap-2 font-heading text-[1.02rem] font-semibold text-brand-text">
                    <Gauge size={16} aria-hidden className="text-brand-emerald-ink" /> {k.name}
                  </p>
                  <p className="mt-1.5 text-[0.88rem] leading-relaxed text-brand-body">{k.how}</p>
                </li>
              ))}
            </ul>
          </div>
          <div className="mt-12">
            <ButtonLink href="/demo" arrow>
              Talk to us about a pilot
            </ButtonLink>
            <ButtonLink href="/solutions" variant="link" className="ml-4">
              Solutions by department <ArrowRight size={14} aria-hidden />
            </ButtonLink>
          </div>
        </Container>
      </Section>

      <CtaBand />
    </>
  );
}
