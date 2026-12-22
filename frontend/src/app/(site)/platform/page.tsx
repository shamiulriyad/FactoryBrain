import { ArrowRight, Cctv, Cloud, Cpu, Database, Globe, Library, Radio, Sparkles } from "lucide-react";
import { ButtonLink, Container, CtaBand, PageHero, Section, SectionHeader } from "@/components/site/ui";
import { BrainNetwork, LayerLegend } from "@/components/site/BrainNetwork";
import { BrainExplorer } from "@/components/site/BrainExplorer";
import { JourneyTabs } from "@/components/site/JourneyTabs";
import { LAYERS, PARTS, WIRES } from "@/content/site/brain";
import { pageMeta } from "@/lib/site/seo";

export const metadata = pageMeta({
  title: "The Factory Brain",
  description:
    "How BunonBrain works as one brain: five layers and eighteen connected parts, from cameras, machines, card readers and documents to eight AI agents, approvals, alerts and an audit log, wired into one core.",
  path: "/platform",
});

const nameOf = (id: string) => (id === "core" ? "Core" : PARTS.find((p) => p.id === id)?.name ?? id);
const layerOf = (id: string) => PARTS.find((p) => p.id === id)?.layer;
const colorOf = (id: string) => LAYERS.find((l) => l.id === layerOf(id))?.color ?? "#34D399";

const WIRE_GROUPS = [
  { title: "Into the core", note: "Every sense and memory feeds one core.", match: (w: (typeof WIRES)[number]) => w.to === "core" },
  { title: "Core to thinking", note: "The core feeds every way of thinking.", match: (w: (typeof WIRES)[number]) => w.from === "core" },
  { title: "Thinking to action", note: "Thinking ends in an approval or an alert.", match: (w: (typeof WIRES)[number]) => w.from !== "core" && w.to !== "core" && w.to !== "guard" },
  { title: "Action to guard", note: "Every decision is recorded.", match: (w: (typeof WIRES)[number]) => w.to === "guard" },
];

const STACK = [
  { icon: Globe, title: "Web app", body: "Runs in any browser, in Bangla and English, with a home page for every role. Nothing to install." },
  { icon: Cloud, title: "BunonBrain API", body: "Every rule, permission, calculation and approval lives on the server, which checks every request." },
  { icon: Database, title: "Database & files", body: "One database where every record belongs to one company; documents and photos in file storage." },
  { icon: Library, title: "Knowledge service", body: "A separate store per company for manuals and SOPs, plus a shared library, searched by meaning and keyword." },
  { icon: Sparkles, title: "AI providers", body: "OpenAI, Google Gemini or Anthropic Claude, chosen by the administrator. Keys are stored encrypted." },
  { icon: Radio, title: "Live updates", body: "Alerts, line boards and medical emergencies are pushed to every open screen as they happen." },
  { icon: Cpu, title: "Machines & readers", body: "Sensors over MQTT and RFID card readers over HTTPS, each with its own device key." },
  { icon: Cctv, title: "Cameras", body: "Person and workstation detection inside the factory, or a cloud vision check with a daily cap whose frames are never stored. No face recognition." },
];

export default function PlatformPage() {
  return (
    <>
      <PageHero
        crumbs={[{ label: "Platform", href: "/product" }, { label: "The Factory Brain" }]}
        eyebrow="The Factory Brain"
        title="Not modules side by side. One brain."
        lead={`BunonBrain is built the way a brain is: senses take the factory in, memory keeps what it knows, thinking turns readings into decisions, actions reach the right people and a guard keeps it all safe. ${PARTS.length} parts, one core.`}
        actions={
          <>
            <ButtonLink href="/explore-demo" size="lg" arrow>
              Explore Judge Demo
            </ButtonLink>
            <ButtonLink href="#journeys" size="lg" variant="secondary">
              Follow a signal
            </ButtonLink>
          </>
        }
        aside={
          <div className="site-on-dark relative overflow-hidden rounded-3xl p-4 sm:p-6">
            <div aria-hidden className="site-hero-grid pointer-events-none absolute inset-0 opacity-60" />
            <BrainNetwork className="relative" />
            <LayerLegend className="relative mt-1 justify-center" />
          </div>
        }
      />

      {/* Layers */}
      <Section label="layers-title">
        <Container wide>
          <SectionHeader
            id="layers-title"
            eyebrow="Five layers"
            title="What each part does, and what it hands on."
            lead="Pick a layer. Each part shows what it takes in and what it produces for the rest of the brain."
          />
          <div className="mt-12">
            <BrainExplorer detailed />
          </div>
        </Container>
      </Section>

      {/* Wiring */}
      <Section tone="off" label="wires-title">
        <Container wide>
          <SectionHeader
            id="wires-title"
            eyebrow="The wiring"
            title="Every connection, written down."
            lead="These are the same wires the live Factory Brain page draws inside the application. Nothing here is decoration."
          />
          <div className="mt-12 grid gap-5 md:grid-cols-2 xl:grid-cols-4">
            {WIRE_GROUPS.map((g) => (
              <div key={g.title} className="rounded-3xl border border-brand-border bg-white p-6">
                <h3 className="font-heading text-[1.1rem] font-semibold text-brand-text">{g.title}</h3>
                <p className="mt-1 text-[0.88rem] text-brand-muted">{g.note}</p>
                <ul className="mt-5 space-y-3">
                  {WIRES.filter(g.match).map((w) => (
                    <li key={`${w.from}-${w.to}`} className="text-[0.88rem]">
                      <span className="flex flex-wrap items-center gap-1.5 font-medium text-brand-text">
                        <span aria-hidden className="size-2 rounded-full" style={{ background: colorOf(w.from === "core" ? w.to : w.from) }} />
                        {nameOf(w.from)}
                        <ArrowRight size={13} aria-label="to" className="text-brand-muted" />
                        {nameOf(w.to)}
                      </span>
                      <span className="ml-3.5 block text-brand-muted">{w.label}</span>
                    </li>
                  ))}
                </ul>
              </div>
            ))}
          </div>
        </Container>
      </Section>

      {/* Journeys */}
      <Section label="journeys-title" id="journeys">
        <Container wide>
          <SectionHeader
            id="journeys-title"
            eyebrow="Journeys"
            title="Follow one signal from start to finish."
            lead="Five everyday stories, step by step, with the parts of the brain each step touches."
          />
          <div className="mt-12">
            <JourneyTabs />
          </div>
        </Container>
      </Section>

      {/* Under the hood */}
      <Section tone="off" label="stack-title">
        <Container wide>
          <SectionHeader
            id="stack-title"
            eyebrow="Under the hood"
            title="What it runs on."
            lead="A web application and an API in the cloud, with optional devices inside the factory. Start with records; add sensors and cameras when you are ready."
          />
          <ul className="mt-12 grid gap-4 sm:grid-cols-2 lg:grid-cols-4">
            {STACK.map((s) => (
              <li key={s.title} className="rounded-2xl border border-brand-border bg-white p-6">
                <s.icon size={20} aria-hidden className="text-brand-emerald-ink" />
                <h3 className="mt-4 font-heading text-[1.05rem] font-semibold text-brand-text">{s.title}</h3>
                <p className="mt-1.5 text-[0.92rem] leading-relaxed text-brand-body">{s.body}</p>
              </li>
            ))}
          </ul>
        </Container>
      </Section>

      <CtaBand
        title="See the brain working on a real sample factory."
        body="The live demo opens a full factory with workers, orders, lines and documents. No password needed."
        primary={{ label: "Explore Judge Demo", href: "/explore-demo" }}
        secondary={{ label: "Request a demo", href: "/demo" }}
      />
    </>
  );
}
