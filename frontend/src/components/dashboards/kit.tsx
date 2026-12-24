"use client";

// Building blocks of the role dashboards: a greeting header with the factory
// picker, quick-action cards (only the ones the person may open), a plain
// section frame, and the factory-overview KPI blocks. Black and white; colour
// is kept for status only. Every number comes from the API; where there is
// nothing to show the block says so.

import Link from "next/link";
import { useMemo, type ReactNode } from "react";
import { ArrowUpRight } from "lucide-react";
import { Callout } from "@/components/ui/Callout";
import { FilterSelect } from "@/components/ui/Field";
import { Skeleton } from "@/components/ui/Skeleton";
import { useQueryState } from "@/components/attendance/shared";
import { useMyFactories } from "@/components/workers/shared";
import { Meter, StatusStack } from "@/components/dashboards/charts";
import { can, displayName, useAuthStore } from "@/lib/auth";
import { roleLabel } from "@/lib/access";
import { cn } from "@/lib/cn";
import { qs } from "@/lib/monitoring";
import { useResource } from "@/lib/useResource";
import { kpiText, type FactoryOverview, type Kpi, type KpiGroup } from "@/lib/analytics";

function greeting(now = new Date()): string {
  const hour = Number(new Intl.DateTimeFormat("en-GB", { timeZone: "Asia/Dhaka", hour: "2-digit", hour12: false }).format(now));
  return hour < 12 ? "Good morning" : hour < 17 ? "Good afternoon" : "Good evening";
}

/** The signed-in person and the factory the dashboard is about (from the URL, else their first). */
export function useHome() {
  const user = useAuthStore((s) => s.user);
  const q = useQueryState("/app");
  const { factories, error } = useMyFactories();
  const picked = q.get("factory");
  const factory = useMemo(() => factories?.find((f) => f.id === picked) ?? factories?.[0] ?? null, [factories, picked]);
  return { user, factories, factoriesError: error, factory, factoryId: factory?.id ?? "", setFactory: (id: string) => q.set({ factory: id || null }) };
}

export function Hero({ home, subtitle }: { home: ReturnType<typeof useHome>; subtitle: string }) {
  const { user, factories, factory, setFactory } = home;
  const first = (user?.fullName ?? user?.email ?? "").split(/[\s@]/)[0];
  const today = new Intl.DateTimeFormat("en-GB", { timeZone: "Asia/Dhaka", weekday: "long", day: "numeric", month: "long" }).format(new Date());
  return (
    <header className="flex flex-wrap items-end justify-between gap-4 pb-6" data-testid="home-hero">
      <div className="min-w-0">
        <p className="text-caption text-fg-tertiary">{today}{user ? ` · ${roleLabel(String(user.role))}` : ""}{factory ? ` · ${factory.name}` : ""}</p>
        <h1 className="mt-1 text-[30px] leading-[36px] md:text-[36px] md:leading-[42px] font-light tracking-[-0.03em] text-fg-primary" data-testid="home-greeting">{greeting()}{first ? `, ${first}` : ""}</h1>
        <p className="mt-1 max-w-2xl text-body text-fg-secondary">{subtitle}</p>
      </div>
      {factories && factories.length > 1 && (
        <FilterSelect label="Factory" value={factory?.id ?? ""} onChange={setFactory} testId="home-factory">
          {factories.map((f) => <option key={f.id} value={f.id}>{f.code} · {f.name}</option>)}
        </FilterSelect>
      )}
    </header>
  );
}

export type Action = { href: string; icon: ReactNode; title: string; body: string; perms: string[] };

/** Big, plain links to the pages this role works in; the ones the person may not open are left out. */
export function Actions({ items, title = "Go to" }: { items: Action[]; title?: string }) {
  const user = useAuthStore((s) => s.user);
  const visible = items.filter((a) => can(user, ...a.perms));
  if (visible.length === 0) return null;
  return (
    <Section title={title}>
      <ul className="grid border-l border-t border-border-subtle sm:grid-cols-2 xl:grid-cols-4" data-testid="home-actions">
        {visible.map((a) => (
          <li key={a.href} className="border-b border-r border-border-subtle">
            <Link href={a.href} className="group flex h-full items-center gap-3 px-4 py-3.5 transition-colors hover:bg-surface-2">
              <span className="shrink-0 text-fg-tertiary group-hover:text-accent" aria-hidden>{a.icon}</span>
              <span className="min-w-0 flex-1">
                <span className="block truncate text-[14px] font-medium text-fg-primary">{a.title}</span>
                <span className="block truncate text-caption text-fg-tertiary">{a.body}</span>
              </span>
              <ArrowUpRight size={14} className="shrink-0 text-fg-tertiary opacity-0 transition-opacity group-hover:opacity-100" aria-hidden />
            </Link>
          </li>
        ))}
      </ul>
    </Section>
  );
}

export function Section({ title, hint, href, linkLabel = "Open", className, children, testId }: {
  title: string; hint?: string; href?: string; linkLabel?: string; className?: string; children: ReactNode; testId?: string;
}) {
  return (
    <section className={cn("mb-10", className)} data-testid={testId}>
      <div className="mb-3 flex items-baseline justify-between gap-3">
        <div className="min-w-0">
          <h2 className="text-[17px] font-medium text-fg-primary">{title}</h2>
          {hint && <p className="text-caption text-fg-tertiary">{hint}</p>}
        </div>
        {href && <Link href={href} className="shrink-0 text-caption text-fg-secondary underline-offset-4 hover:text-fg-primary hover:underline">{linkLabel}</Link>}
      </div>
      {children}
    </section>
  );
}

/** One bordered block of content (tables, lists). */
export function Card({ children, className }: { children: ReactNode; className?: string }) {
  return <div className={cn("overflow-hidden rounded-[var(--radius-card,12px)] border border-border-subtle bg-[var(--bg-surface)]", className)}>{children}</div>;
}

export function Empty({ children }: { children: ReactNode }) {
  return <p className="px-4 py-6 text-center text-caption text-fg-tertiary">{children}</p>;
}

/** The factory overview (analytics), fetched once per dashboard. */
export function useOverview(factoryId: string) {
  return useResource<FactoryOverview>(factoryId ? `/api/analytics/overview${qs({ factoryId })}` : null, { pollMs: 60_000 });
}

/** The overview groups named in <c>ids</c> as a few visual panels; hidden groups (no permission) are left out. */
export function OverviewGroups({ overview, ids, testId }: { overview: ReturnType<typeof useOverview>; ids: string[]; testId?: string }) {
  if (overview.error && !overview.data) return <Callout tone="warning" title="Could not load the factory figures">{overview.error.message}</Callout>;
  if (!overview.data) return <div className="grid gap-4 md:grid-cols-2 xl:grid-cols-3">{[0, 1, 2].map((i) => <Skeleton key={i} className="h-52" />)}</div>;
  const groups = new Map(overview.data.groups.filter((g) => ids.includes(g.id))
    .map((g) => [g.id, { ...g, kpis: g.kpis.filter((k) => k.availability !== "NOT_PERMITTED") }] as const)
    .filter(([, g]) => g.kpis.length > 0));
  if (groups.size === 0) return <Callout tone="info">No figures for your role here yet.</Callout>;
  // Present and Late are plain counts, 0 with or without records: the source's own status tells the two apart.
  const noPunches = overview.data.coverage.find((c) => c.source === "attendance_sessions")?.availability === "NO_DATA";
  const panels = ids.map((id) => {
    const g = groups.get(id);
    if (!g) return null;
    const k = (metric: string) => g.kpis.find((x) => x.metricId === metric);
    switch (id) {
      case "production": return <ProductionPanel key={id} g={g} k={k} />;
      case "workforce": return <WorkforcePanel key={id} g={g} k={k} noPunches={noPunches} />;
      case "overtime": return <OvertimePanel key={id} g={g} k={k} />;
      case "machines": return <MachinesPanel key={id} g={g} k={k} />;
      case "alerts": return <AlertsPanel key={id} g={g} k={k} />;
      default: return null;
    }
  }).filter(Boolean);
  return (
    <div data-testid={testId}>
      {overview.data.warnings.length > 0 && <p className="mb-3 text-caption text-fg-tertiary">{overview.data.warnings[0]}</p>}
      <div className={cn("grid gap-4", panels.length >= 4 ? "md:grid-cols-2 xl:grid-cols-4" : panels.length === 3 ? "md:grid-cols-2 xl:grid-cols-3" : panels.length === 2 ? "md:grid-cols-2" : "max-w-xl")}>{panels}</div>
    </div>
  );
}

type KpiPick = (metric: string) => Kpi | undefined;
const val = (k?: Kpi) => (k && k.availability === "OK" && k.value != null ? k.value : null);
const txt = (k?: Kpi) => (k ? kpiText(k) ?? "No data" : "—");

function Panel({ title, href, children, testId }: { title: string; href?: string | null; children: ReactNode; testId?: string }) {
  return (
    <section className="flex flex-col border border-border-subtle bg-[var(--bg-surface)] p-5" data-testid={testId}>
      <div className="mb-4 flex items-baseline justify-between gap-3">
        <h3 className="text-[14px] font-medium text-fg-primary">{title}</h3>
        {href && <Link href={href} className="text-caption text-fg-tertiary underline-offset-4 hover:text-fg-primary hover:underline">Details</Link>}
      </div>
      {children}
    </section>
  );
}

function Big({ value, unit, tone }: { value: ReactNode; unit?: string; tone?: "bad" }) {
  return (
    <p className={cn("text-[34px] font-light leading-none tracking-[-0.02em] tabular-nums", tone === "bad" ? "text-[var(--risk-high)]" : "text-fg-primary")}>
      {value}{unit && <span className="ml-1.5 text-[15px] tracking-normal text-fg-tertiary">{unit}</span>}
    </p>
  );
}

function Facts({ rows }: { rows: [string, ReactNode][] }) {
  return (
    <dl className="mt-auto space-y-1.5 border-t border-border-subtle pt-3 text-caption">
      {rows.map(([label, value]) => (
        <div key={label} className="flex items-baseline justify-between gap-2">
          <dt className="min-w-0 truncate text-fg-tertiary">{label}</dt>
          <dd className="shrink-0 text-right tabular-nums text-fg-primary">{value}</dd>
        </div>
      ))}
    </dl>
  );
}

function ProductionPanel({ g, k }: { g: KpiGroup; k: KpiPick }) {
  const lines = k("lines.active");
  return (
    <Panel title="Production" href={g.link} testId="home-panel-production">
      <Big value={txt(k("production.pieces"))} unit={val(k("production.pieces")) != null ? "pieces" : undefined} />
      <p className="mt-2 mb-4 text-caption text-fg-tertiary">{k("production.pieces")?.availability === "NO_DATA" ? "No output counter has reported in this period." : "counted at output counters in the period"}</p>
      <Facts rows={[
        ["Per hour", txt(k("production.pieces_per_hour"))],
        ["Achievement", txt(k("production.achievement"))],
        ["Lines reporting", lines?.numerator != null ? `${lines.numerator} of ${lines.denominator ?? lines.value}` : txt(lines)],
      ]} />
    </Panel>
  );
}

function WorkforcePanel({ g, k, noPunches }: { g: KpiGroup; k: KpiPick; noPunches: boolean }) {
  const present = val(k("attendance.present"));
  const scheduled = val(k("workers.scheduled")) ?? val(k("workers.registered"));
  const coverage = k("assignment.coverage");
  return (
    <Panel title="People today" href={g.link} testId="home-panel-workforce">
      <Big value={present ?? "No data"} unit={scheduled != null && present != null ? `of ${scheduled} present` : undefined} />
      <p className="mt-2 text-caption text-fg-tertiary">{txt(k("attendance.rate"))} attendance</p>
      {noPunches && <p className="mt-2 text-caption text-fg-secondary" data-testid="home-no-attendance">No attendance has been recorded today.</p>}
      {present != null && scheduled != null && <Meter value={present} max={scheduled} label={`${present} of ${scheduled} present`} className="mt-3" />}
      {coverage?.numerator != null && coverage.denominator != null && (
        <div className="mt-4">
          <div className="mb-1.5 flex justify-between text-caption"><span className="text-fg-tertiary">At a workstation</span><span className="tabular-nums text-fg-primary">{coverage.numerator} of {coverage.denominator}</span></div>
          <Meter value={coverage.numerator} max={coverage.denominator} label={`${coverage.numerator} of ${coverage.denominator} assigned to a workstation`} />
        </div>
      )}
      <div className="mt-4" />
      <Facts rows={[
        ["Late", txt(k("attendance.late"))],
        ["Absent", txt(k("attendance.absent"))],
        ["On break", txt(k("attendance.on_break"))],
        ["Registered", txt(k("workers.registered"))],
      ]} />
    </Panel>
  );
}

function OvertimePanel({ g, k }: { g: KpiGroup; k: KpiPick }) {
  const approved = k("overtime.approved");
  return (
    <Panel title="Overtime" href={g.link} testId="home-panel-overtime">
      <Big value={txt(k("overtime.actual"))} />
      <p className="mt-2 mb-4 text-caption text-fg-tertiary">actual overtime, from punches</p>
      <Facts rows={[
        ["Beyond shift", txt(k("overtime.beyond_shift"))],
        ["Approved", txt(approved)],
        ...(approved?.note ? [["Requests", approved.note] as [string, ReactNode]] : []),
      ]} />
    </Panel>
  );
}

// Machine states are status, so they use the status colours, each named with its count.
const MACHINE_STATES: [string, string, string][] = [
  ["machine.state.running", "Running", "var(--risk-low)"],
  ["machine.state.idle", "Idle", "var(--risk-medium)"],
  ["machine.state.stopped", "Stopped", "var(--risk-high)"],
  ["machine.state.error", "Error", "var(--risk-high)"],
  ["machine.state.maintenance", "Maintenance", "#8A8A86"],
  ["machine.state.offline", "Offline", "#4A4A47"],
  ["machine.state.unknown", "Unknown", "#4A4A47"],
];

function MachinesPanel({ g, k }: { g: KpiGroup; k: KpiPick }) {
  const monitored = k("machine.states_now");
  const n = val(monitored) ?? 0;
  const total = monitored?.denominator ?? null;
  return (
    <Panel title="Machines now" href={g.link} testId="home-panel-machines">
      {n === 0 ? (
        <>
          <Big value="No sensors" />
          <p className="mt-2 text-caption text-fg-tertiary">
            {total ? `${total} machine${total === 1 ? "" : "s"} registered, none connected to a sensor yet, so their state can't be shown.` : "No machine is connected to a sensor yet."}
          </p>
          <Link href="/app/cameras-devices" className="mt-auto pt-4 text-caption text-accent underline-offset-4 hover:underline">Connect a sensor</Link>
        </>
      ) : (
        <>
          <Big value={n} unit={total ? `of ${total} monitored` : "monitored"} />
          <div className="mt-4">
            <StatusStack label="Machine states" parts={MACHINE_STATES.map(([id, label, color]) => ({ label, color, value: val(k(id)) ?? 0 }))} />
          </div>
        </>
      )}
    </Panel>
  );
}

function AlertsPanel({ g, k }: { g: KpiGroup; k: KpiPick }) {
  const a = k("alerts.open");
  const n = val(a) ?? 0;
  return (
    <Panel title="Open alerts" href={g.link} testId="home-panel-alerts">
      <Big value={a ? (kpiText(a) ?? "No data") : "—"} tone={n > 0 ? "bad" : undefined} />
      <p className="mt-2 text-caption text-fg-tertiary">{n === 0 ? "Nothing raised on the floor right now." : a?.note}</p>
    </Panel>
  );
}

export function NoFactory({ home }: { home: ReturnType<typeof useHome> }) {
  if (home.factoriesError) return <Callout tone="danger" title="Could not load your factories">{home.factoriesError}</Callout>;
  if (home.factories === null) return <div className="space-y-3"><Skeleton className="h-24" /><Skeleton className="h-24" /></div>;
  return <Callout tone="warning" title="No factory assigned">Your account isn&apos;t assigned to a factory yet, so there are no figures to show. Ask an administrator.</Callout>;
}

export { displayName };
