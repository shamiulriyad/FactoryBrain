"use client";

// Demo guide (/explore-demo/guide): how the demo's data behaves, so an empty day
// is not mistaken for a fault. The text states what the code does; keep it in step
// with: the date filters (components/analytics, components/history), the figures'
// availability (lib/analytics.ts), and the demo itself (JudgeDemo.cs and
// JudgeGuardMiddleware for the judge demo, DEMO.md for the interactive one).
// Which demo is open, the company and the sign-in length come from the API.

import Link from "next/link";
import { useCallback, useEffect, useState, type ReactNode } from "react";
import {
  ArrowLeft, ArrowRight, BarChart3, CalendarCheck, CalendarRange, Clock, Database, Factory, FileText, Gauge, History, Info, ListFilter,
  RefreshCw, ScanLine, Search, Target, TriangleAlert, type LucideIcon
} from "lucide-react";
import { AUTH_SCOPE } from "@/components/auth/AuthCard";
import { Button } from "@/components/ui/Button";
import { Callout } from "@/components/ui/Callout";
import { BrandLogo } from "@/components/v2/BrandMark";
import { fetchDemoInfo, fetchJudgeInfo, useAuthStore } from "@/lib/auth";

type Environment =
  | { kind: "loading" }
  | { kind: "error" }
  | { kind: "judge"; factory: string; hours: number }
  | { kind: "interactive"; hours: number }
  | { kind: "off" };

const SECTIONS: { id: string; title: string; icon: LucideIcon }[] = [
  { id: "demo-data", title: "Understanding demo data", icon: Database },
  { id: "history", title: "Historical data", icon: History },
  { id: "analytics", title: "Understanding analytics", icon: BarChart3 },
  { id: "daily", title: "Daily updates", icon: Clock },
  { id: "environment", title: "Demo environment", icon: Info }
];

/** What a figure can say, in the words the app itself uses. */
const STATES: { shown: string; name: string; meaning: string; next: string; tone: string }[] = [
  {
    shown: "0",
    name: "Zero",
    meaning: "The figure was worked out and the answer is zero: no late arrivals, for example, or no open alerts.",
    next: "Nothing to fix. It is a result.",
    tone: "text-fg-primary"
  },
  {
    shown: "No data",
    name: "No data",
    meaning: "No record qualifies for the period and filters you chose, so there is nothing to calculate from.",
    next: "Choose a longer period or clear a filter.",
    tone: "text-fg-secondary"
  },
  {
    shown: "Could not load",
    name: "Loading error",
    meaning: "The request failed, so the page can't say whether there are records.",
    next: "Use Try again, or reload the page.",
    tone: "text-[var(--risk-high)]"
  }
];

const PERIODS: { icon: LucideIcon; page: string; opens: string; change: string; href: string }[] = [
  { icon: BarChart3, page: "System overview and module analytics", opens: "the last 30 days", change: "7D, 30D, 90D, 1Y or exact dates", href: "/app/analytics" },
  { icon: Gauge, page: "Factory overview, workforce and machines", opens: "today", change: "7D, 30D, 90D, 1Y, or exact dates under Filters", href: "/app/analytics/factory" },
  { icon: CalendarCheck, page: "Attendance", opens: "today", change: "the Day filter, or Records for a range", href: "/app/attendance" }
];

const UPDATES: { icon: LucideIcon; what: string; when: string }[] = [
  { icon: CalendarCheck, what: "Attendance", when: "After a check-in from a card reader or one entered by hand. Until then, scheduled workers count as absent once their shift and its grace time have started." },
  { icon: Factory, what: "Production output", when: "After staff enter output or a counter on the line reports pieces." },
  { icon: Target, what: "Today's plan and targets", when: "After a daily plan for that date is approved and published." },
  { icon: ScanLine, what: "Quality", when: "After an inspection is created and its photo is checked." },
  { icon: Gauge, what: "Machine states", when: "Only for machines connected to a sensor. The rest are counted as having none." },
  { icon: FileText, what: "Scheduled reports", when: "After the day, week or month has ended, and only if it has source records." }
];

const IF_EMPTY: { icon: LucideIcon; text: string }[] = [
  { icon: CalendarRange, text: "Choose a longer period, such as 30D or 90D." },
  { icon: ListFilter, text: "Clear the line, department or status filters." },
  { icon: Search, text: "Open Analytics, then Factory overview. Its Data coverage table shows how many records each source has in the period, and the time of the last one." },
  { icon: RefreshCw, text: "Try another role. Each one sees only the modules, and sometimes only the lines, it is allowed to." }
];

function Section({ id, lead, children }: { id: string; lead: ReactNode; children: ReactNode }) {
  const s = SECTIONS.find((x) => x.id === id)!;
  const Icon = s.icon;
  return (
    <section id={id} aria-labelledby={`${id}-title`} data-testid={`guide-${id}`} className="scroll-mt-6 border-t border-site-fg/10 py-10 first:border-t-0 first:pt-0 sm:py-12">
      <div className="flex items-center gap-3">
        <span aria-hidden className="flex size-9 shrink-0 items-center justify-center border border-[var(--accent-border)] bg-[var(--accent-soft)] text-accent">
          <Icon size={17} />
        </span>
        <h2 id={`${id}-title`} className="text-[1.5rem] font-light leading-tight tracking-[-0.02em] text-fg-primary sm:text-[1.75rem]">{s.title}</h2>
      </div>
      <div className="mt-4 max-w-2xl space-y-3 text-[1rem] leading-relaxed text-fg-secondary">{lead}</div>
      <div className="mt-6">{children}</div>
    </section>
  );
}

function Points({ items }: { items: { title: string; body: string }[] }) {
  return (
    <dl className="grid gap-px border border-site-fg/10 bg-site-fg/10 sm:grid-cols-2">
      {items.map((x, i) => (
        <div key={x.title} className={`bg-site-card p-5 ${items.length % 2 === 1 && i === items.length - 1 ? "sm:col-span-2" : ""}`}>
          <dt className="text-[1rem] text-fg-primary">{x.title}</dt>
          <dd className="mt-1.5 text-[0.9rem] leading-relaxed text-fg-secondary">{x.body}</dd>
        </div>
      ))}
    </dl>
  );
}

function EnvironmentDetails({ env, onRetry }: { env: Environment; onRetry: () => void }) {
  if (env.kind === "loading") return <p role="status" className="text-[0.9rem] text-fg-secondary">Loading the demo&apos;s details…</p>;
  if (env.kind === "off") return <p className="text-[0.9rem] text-fg-secondary">The demo is not open at the moment.</p>;
  if (env.kind === "error") {
    return (
      <Callout
        tone="warning"
        role="alert"
        testId="guide-env-error"
        title="Unable to load the demo's details"
        action={<Button size="sm" variant="secondary" onClick={onRetry} iconLeft={<RefreshCw size={13} />}>Try again</Button>}
      >
        The rest of this guide still applies.
      </Callout>
    );
  }
  const items = env.kind === "judge"
    ? [
        { title: "A live workspace", body: `You are in ${env.factory}'s own workspace, not a copy. Each role opens as one of the company's staff accounts, with that role's normal access.` },
        { title: "No reset", body: "Data is not restored each day. What you add, approve or delete is saved, and the company and other judges can see it." },
        { title: "Nothing is filled in for you", body: "The demo does not invent activity for a quiet day. Simulated machine and attendance records are labelled as simulated." },
        { title: "What is locked", body: "Account sign-in details, roles and status, closing the company, and platform settings. Judges share these accounts, so changing them would lock others out." },
        { title: "Your sign-in", body: `No password is needed. You stay signed in for ${env.hours} hours after your last activity, and can switch role from the top bar at any time.` }
      ]
    : [
        { title: "A sample factory", body: "The demo runs on its own database, separate from any real company, and is shared with other reviewers." },
        { title: "Restored every day", body: "Once a day the sample data returns to its starting point. Changes made before that are removed and open sessions end." },
        { title: "What is switched off", body: "Deleting, changing the demo accounts, platform settings, and AI features that call a paid provider." },
        { title: "Your session", body: `A session lasts ${env.hours} hours. You can switch role from the top bar at any time.` }
      ];
  return <div data-testid={`guide-env-${env.kind}`}><Points items={items} /></div>;
}

export function DemoGuide() {
  const user = useAuthStore((s) => s.user);
  const [env, setEnv] = useState<Environment>({ kind: "loading" });

  const load = useCallback(async () => {
    setEnv({ kind: "loading" });
    const judge = await fetchJudgeInfo();
    if (judge === null) return setEnv({ kind: "error" });
    if (judge.enabled) return setEnv({ kind: "judge", factory: judge.factoryName, hours: judge.sessionHours });
    const demo = await fetchDemoInfo();
    setEnv(demo === null ? { kind: "error" } : demo.enabled ? { kind: "interactive", hours: demo.sessionHours } : { kind: "off" });
  }, []);

  useEffect(() => {
    void load();
  }, [load]);

  // Someone already inside goes straight to the page; anyone else picks a role first and lands on it.
  const inside = user?.judgeDemo === true || !!user?.demoSessionExpiresAt;
  const open = (path: string) => (inside ? path : `/explore-demo?next=${encodeURIComponent(path)}`);

  return (
    <div className={`${AUTH_SCOPE} min-h-[100dvh]`}>
      <header className="border-b border-site-fg/10">
        <div className="mx-auto flex max-w-6xl flex-wrap items-center justify-between gap-3 px-5 py-4">
          <Link href="/" aria-label="BunonBrain home"><BrandLogo height={30} tone="auto" /></Link>
          <Link href="/explore-demo" data-testid="guide-back" className="inline-flex h-9 items-center gap-1.5 border border-site-fg/20 px-3 text-caption text-fg-primary hover:bg-site-fg/5">
            <ArrowLeft size={14} aria-hidden /> Choose a role
          </Link>
        </div>
      </header>

      <main className="mx-auto max-w-6xl px-5 pb-16 pt-10 sm:pt-14" data-testid="demo-guide">
        <p className="v2-mono flex items-center gap-2 text-[0.62rem] text-accent">
          <span aria-hidden className="size-1.5 bg-[#CFDC5A]" />
          Demo guide
        </p>
        <h1 className="mt-4 max-w-3xl text-[2rem] font-light leading-[1.08] tracking-[-0.03em] text-fg-primary sm:text-[2.8rem]">
          Why a page can be empty, and where to find the records
        </h1>
        <p className="mt-4 max-w-2xl text-[1rem] leading-relaxed text-fg-secondary">
          BunonBrain shows what a factory has recorded. When nothing has been recorded for a day, it leaves the gap visible.
          If today looks quiet, choose an earlier date.
        </p>

        {/* What a figure can say comes first: it is the question most people arrive with. */}
        <ul className="mt-9 grid gap-px border border-site-fg/10 bg-site-fg/10 md:grid-cols-3" aria-label="What a figure can show" data-testid="guide-states">
          {STATES.map((s) => (
            <li key={s.name} className="flex flex-col bg-site-card p-5 sm:p-6">
              <p aria-hidden className={`flex h-10 items-center gap-2 text-[1.6rem] font-light tracking-[-0.02em] ${s.tone}`}>
                {s.name === "Loading error" && <TriangleAlert size={20} />}
                {s.shown}
              </p>
              <h2 className="mt-4 text-[1rem] text-fg-primary">{s.name}</h2>
              <p className="mt-1.5 text-[0.9rem] leading-relaxed text-fg-secondary">{s.meaning}</p>
              <p className="mt-auto pt-4 text-[0.85rem] text-accent">{s.next}</p>
            </li>
          ))}
        </ul>

        <div className="mt-14 lg:grid lg:grid-cols-[13rem_minmax(0,1fr)] lg:gap-14">
          <nav aria-label="On this page" className="mb-10 lg:mb-0">
            <ul className="flex flex-wrap gap-2 lg:sticky lg:top-6 lg:flex-col lg:gap-0 lg:border-l lg:border-site-fg/10">
              {SECTIONS.map((s) => (
                <li key={s.id}>
                  <a href={`#${s.id}`} className="inline-flex min-h-9 items-center border border-site-fg/10 px-3 text-[0.85rem] text-fg-secondary hover:text-accent lg:border-0">{s.title}</a>
                </li>
              ))}
            </ul>
          </nav>

          <div className="min-w-0">
            <Section
              id="demo-data"
              lead={
                <>
                  <p>Many pages follow the working day: who checked in, what the lines produced, what was inspected. They fill as people and devices record it.</p>
                  <p>A new day therefore starts with little or no activity. Days follow factory time (Asia/Dhaka by default), so the date can change while it is still yesterday where you are.</p>
                </>
              }
            >
              <Points
                items={[
                  { title: "Changes with the day", body: "Attendance, production output, inspections, new alerts and today's plan. These can be empty on a new day." },
                  { title: "Stays until someone changes it", body: "Workers, lines, machines, orders, styles, stock and documents. These don't depend on today's activity." }
                ]}
              />
            </Section>

            <Section
              id="history"
              lead={<p>Use the date filters to look at earlier days. How far back you can go depends on the records stored in each module, so one module may have a longer history than another, and some may have none.</p>}
            >
              <ul className="divide-y divide-site-fg/10 border border-site-fg/10 bg-site-card">
                {PERIODS.map((p) => (
                  <li key={p.page} className="grid gap-x-5 gap-y-1 p-5 sm:grid-cols-[1.25rem_minmax(0,1fr)_auto] sm:items-center">
                    <p.icon size={17} aria-hidden className="hidden text-accent sm:block" />
                    <div>
                      <p className="text-[1rem] text-fg-primary">{p.page}</p>
                      <p className="mt-0.5 text-[0.9rem] text-fg-secondary">{`Opens on ${p.opens}. Change it with ${p.change}.`}</p>
                    </div>
                    <Link href={open(p.href)} aria-label={`Open ${p.page}`} className="inline-flex min-h-9 items-center gap-1 text-[0.85rem] text-accent underline-offset-4 hover:underline">
                      Open <ArrowRight size={13} aria-hidden />
                    </Link>
                  </li>
                ))}
                <li className="grid gap-x-5 p-5 sm:grid-cols-[1.25rem_minmax(0,1fr)] sm:items-center">
                  <CalendarRange size={17} aria-hidden className="hidden text-accent sm:block" />
                  <div>
                    <p className="text-[1rem] text-fg-primary">History lists, such as alerts, approvals and the audit log</p>
                    <p className="mt-0.5 text-[0.9rem] text-fg-secondary">Most have a period filter, from today to the last 12 months, or exact dates.</p>
                  </div>
                </li>
              </ul>
              <h3 className="mt-8 text-[1.05rem] text-fg-primary">If a page is empty</h3>
              <ul className="mt-3 max-w-2xl space-y-3 text-[0.95rem] leading-relaxed text-fg-secondary">
                {IF_EMPTY.map((x) => (
                  <li key={x.text} className="flex gap-3">
                    <x.icon size={16} aria-hidden className="mt-1 shrink-0 text-accent" />
                    <span>{x.text}</span>
                  </li>
                ))}
              </ul>
            </Section>

            <Section
              id="analytics"
              lead={<p>Analytics are calculated from the records available for your period, filters and role. Missing history means no such records are stored. On its own, that doesn&apos;t show a module is broken.</p>}
            >
              <Points
                items={[
                  { title: "Rates need something to divide by", body: "With nobody scheduled there is no attendance rate, and with no plan there is no achievement. The page says No data instead of 0 %." },
                  { title: "Some counts start at zero", body: "Present and Late are simple counts, so they read 0 before the first check-in. The attendance page says so when nothing has been recorded." },
                  { title: "Output comes from two sources", body: "Pieces reported by counters and output entered by staff are kept apart. One page can be empty while another has figures." },
                  { title: "Figures explain themselves", body: "In analytics, the info icon beside a figure tells you how it is calculated. Most module pages also list the records behind the charts." }
                ]}
              />
            </Section>

            <Section id="daily" lead={<p>Records appear after the work behind them is entered or updated. Reload a page to see the latest.</p>}>
              <dl className="border border-site-fg/10 bg-site-card">
                {UPDATES.map((u) => (
                  <div key={u.what} className="grid gap-x-5 gap-y-1 border-b border-site-fg/10 p-5 last:border-b-0 sm:grid-cols-[13rem_minmax(0,1fr)]">
                    <dt className="flex items-start gap-3 text-[1rem] text-fg-primary">
                      <u.icon size={17} aria-hidden className="mt-1 shrink-0 text-accent" />
                      {u.what}
                    </dt>
                    <dd className="text-[0.9rem] leading-relaxed text-fg-secondary">{u.when}</dd>
                  </div>
                ))}
              </dl>
            </Section>

            <Section id="environment" lead={<p>What you are signed in to, what happens to your changes, and what is locked.</p>}>
              <EnvironmentDetails env={env} onRetry={() => void load()} />
              <Link
                href={inside ? "/app" : "/explore-demo"}
                data-testid="guide-start"
                className="mt-8 inline-flex h-11 items-center gap-2 bg-[#CFDC5A] px-5 text-[0.95rem] text-[#0C0C0C] hover:bg-site-lime-hover"
              >
                {inside ? "Back to your dashboard" : "Choose a role"} <ArrowRight size={15} aria-hidden />
              </Link>
            </Section>
          </div>
        </div>
      </main>
    </div>
  );
}
