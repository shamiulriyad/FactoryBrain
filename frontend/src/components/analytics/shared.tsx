"use client";

// Factory analytics building blocks: section tabs, the filter bar shared by
// every page (kept in the URL), the scope line, KPI cards that show their
// definition, kind and denominator (and "no data" instead of zero), bar
// lists with drill-down, trend columns and plain tables.

import Link from "next/link";
import { usePathname, useSearchParams } from "next/navigation";
import { useMemo, useState } from "react";
import { Info, SlidersHorizontal } from "lucide-react";
import { Badge } from "@/components/ui/Badge";
import { Callout } from "@/components/ui/Callout";
import { FilterSelect } from "@/components/ui/Field";
import { Input } from "@/components/ui/Input";
import { useFactoryOrg, useMyFactories } from "@/components/workers/shared";
import { useQueryState } from "@/components/attendance/shared";
import { useResource } from "@/lib/useResource";
import { useCan } from "@/lib/auth";
import { P, type PagedResult } from "@/lib/access";
import { cn } from "@/lib/cn";
import { BLUE, Columns, LIME, RangeToggle, TRACK, TrendLines } from "@/components/charts/kit";
import { dhaka, dhakaToday, qs } from "@/lib/monitoring";
import { MODULE_PERMS } from "@/lib/moduleAnalytics";
import { KIND_LABEL, kpiText, type AnalyticsScope, type Kpi, type MetricDefinition, type TrendPoint } from "@/lib/analytics";

export const AN = "/app/analytics";

const SECTIONS: { href: string; label: string; perms: string[]; exact?: boolean; also?: string }[] = [
  { href: AN, label: "System overview", perms: MODULE_PERMS, exact: true, also: `${AN}/modules` },
  { href: `${AN}/factory`, label: "Factory overview", perms: [P.ProductionView, P.MonitoringView, P.DevicesView, P.AttendanceView, P.OvertimeView, P.WorkersView, P.ReportsView] },
  { href: `${AN}/production`, label: "Production counters", perms: [P.ProductionView, P.MonitoringView] },
  { href: `${AN}/workforce`, label: "Workforce", perms: [P.AttendanceView, P.OvertimeView, P.WorkersView] },
  { href: `${AN}/machines`, label: "Machine performance", perms: [P.MonitoringView, P.DevicesView, P.ProductionView] },
  { href: `${AN}/activity`, label: "AI activity insights", perms: [P.MonitoringView] },
  { href: `${AN}/insights`, label: "Operational insights", perms: [P.ProductionView, P.MonitoringView, P.DevicesView, P.AttendanceView, P.OvertimeView, P.WorkersView, P.ReportsView] },
  { href: `${AN}/reports`, label: "Reports & exports", perms: [P.ProductionView, P.MonitoringView, P.DevicesView, P.AttendanceView, P.OvertimeView, P.WorkersView, P.ReportsView] }
];

export const ANALYTICS_PERMS = SECTIONS[1].perms;

function Tab({ s, active }: { s: (typeof SECTIONS)[number]; active: boolean }) {
  const allowed = useCan(...s.perms);
  if (!allowed) return null;
  return (
    <Link href={s.href} className={cn("px-3 h-9 inline-flex items-center text-caption border-b-2 -mb-px whitespace-nowrap",
      active ? "border-[var(--accent)] text-fg-primary font-medium" : "border-transparent text-fg-secondary hover:text-fg-primary")}>{s.label}</Link>
  );
}

export function AnalyticsTabs() {
  const path = usePathname() ?? "";
  const params = useSearchParams()?.toString() ?? "";
  const search = params ? `?${params}` : "";
  return (
    <nav aria-label="Analytics sections" className="mb-4 flex gap-1 overflow-x-auto border-b border-border-subtle" data-testid="analytics-tabs">
      {SECTIONS.map((s) => <Tab key={s.href} s={{ ...s, href: `${s.href}${search}` }} active={(s.exact ? path === s.href : path.startsWith(s.href)) || (!!s.also && path.startsWith(s.also))} />)}
    </nav>
  );
}

export type Filters = {
  factory: string; department: string; floor: string; line: string; workstation: string; machine: string; shift: string; from: string; to: string;
  source: string; eventSource: string; family: string;
};

/** The filters from the URL (shared by every analytics page), and the API query they mean. */
export function useAnalyticsFilters(base: string) {
  const q = useQueryState(base);
  const { factories } = useMyFactories();
  const factory = q.get("factory") || (factories && factories.length === 1 ? factories[0].id : "");
  const f: Filters = {
    factory, department: q.get("department"), floor: q.get("floor"), line: q.get("line"), workstation: q.get("workstation"), machine: q.get("machine"),
    shift: q.get("shift"), from: q.get("from"), to: q.get("to"), source: q.get("source") || "REAL", eventSource: q.get("eventSource"), family: q.get("family")
  };
  const query = (extra: Record<string, string | null> = {}) => qs({
    factoryId: f.factory, departmentId: f.department, floorId: f.floor, lineId: f.line, workstationId: f.workstation, machineId: f.machine, shiftId: f.shift,
    from: f.from, to: f.to, source: f.source === "REAL" ? null : f.source, eventSource: f.eventSource, family: f.family, ...extra
  });
  return { f, set: q.set, query, factories };
}

type Show = { machine?: boolean; shift?: boolean; workstation?: boolean; eventSource?: boolean; family?: boolean };

/** yyyy-mm-dd plus n days. */
export function addDays(date: string, n: number): string {
  const d = new Date(`${date}T00:00:00Z`);
  d.setUTCDate(d.getUTCDate() + n);
  return d.toISOString().slice(0, 10);
}

const PRESETS = [
  { value: "today", label: "Today", days: 1 },
  { value: "7d", label: "7D", days: 7 },
  { value: "30d", label: "30D", days: 30 },
  { value: "90d", label: "90D", days: 90 },
  { value: "1y", label: "1Y", days: 365 }
] as const;

/** Which preset the from/to pair means, or null for a custom range. */
function presetOf(from: string, to: string, today: string): string | null {
  if (!from && !to) return "today";
  if (to && to !== today) return null;
  return PRESETS.find((p) => p.days > 1 && from === addDays(today, -(p.days - 1)))?.value ?? (from === today ? "today" : null);
}

/**
 * The period as quick presets (Today · 7D · 30D · 90D · 1Y), the factory, and a
 * Filters button for the rest (department, floor, line, workstation, machine,
 * shift, exact dates, event source, data source). Everything lives in the URL.
 */
export function AnalyticsFilterBar({ f, set, factories, show = {} }: {
  f: Filters; set: (v: Record<string, string | null>) => void; factories: { id: string; code: string; name: string }[] | null; show?: Show;
}) {
  const org = useFactoryOrg(f.factory || null);
  const today = dhakaToday();
  const extraCount = [f.department, f.floor, f.line, f.workstation, f.machine, f.shift, f.eventSource, f.family, f.source !== "REAL" ? "x" : ""].filter(Boolean).length;
  const [open, setOpen] = useState(extraCount > 0);
  const ws = useResource<PagedResult<{ id: string; code: string; lineId: string }>>(open && show.workstation !== false && f.factory ? `/api/workstations?factoryId=${f.factory}&pageSize=200` : null);
  const machines = useResource<PagedResult<{ id: string; code: string }>>(open && show.machine && f.factory ? `/api/iot/machines?factoryId=${f.factory}&pageSize=500${f.source === "SIMULATED" ? "&source=SIMULATED" : ""}` : null);
  const shifts = useResource<{ id: string; name: string }[]>(open && show.shift && f.factory ? `/api/shifts?factoryId=${f.factory}&includeInactive=false` : null);
  const preset = presetOf(f.from, f.to, today);
  return (
    <div className="mb-4" data-testid="analytics-filters">
      <div className="flex flex-wrap items-center gap-2">
        <RangeToggle label="Period" testId="analytics-period" value={preset}
          options={PRESETS.map((p) => ({ value: p.value, label: p.label }))}
          onChange={(v) => {
            const p = PRESETS.find((x) => x.value === v)!;
            set(p.days === 1 ? { from: null, to: null } : { from: addDays(today, -(p.days - 1)), to: today });
          }} />
        {!preset && <span className="text-caption text-fg-secondary tabular-nums">{f.from || "…"} – {f.to || today}</span>}
        {factories && factories.length > 1 && (
          <FilterSelect label="Factory" value={f.factory} onChange={(v) => set({ factory: v || null, department: null, floor: null, line: null, workstation: null, machine: null, shift: null })}>
            <option value="">All my factories</option>{factories.map((x) => <option key={x.id} value={x.id}>{x.code} · {x.name}</option>)}
          </FilterSelect>
        )}
        <button type="button" onClick={() => setOpen((o) => !o)} aria-expanded={open} data-testid="analytics-more-filters"
          className={cn("inline-flex h-7 items-center gap-1.5 border px-2.5 text-caption transition-colors",
            open || extraCount ? "border-[var(--accent)] text-fg-primary" : "border-border-subtle text-fg-secondary hover:text-fg-primary")}>
          <SlidersHorizontal size={12} aria-hidden /> Filters{extraCount ? ` (${extraCount})` : ""}
        </button>
        {f.source === "SIMULATED" && <span className="text-caption text-[var(--risk-medium)]">Showing simulated data</span>}
      </div>
      {open && (
        <div className="mt-3 flex flex-wrap items-end gap-2 border border-border-subtle bg-surface-1 p-3">
          {f.factory && (
            <>
              <FilterSelect label="Department" value={f.department} onChange={(v) => set({ department: v || null })}>
                <option value="">All</option>{(org.departments.data ?? []).map((d) => <option key={d.id} value={d.id}>{d.name}</option>)}
              </FilterSelect>
              <FilterSelect label="Floor" value={f.floor} onChange={(v) => set({ floor: v || null })}>
                <option value="">All</option>{(org.floors.data ?? []).map((d) => <option key={d.id} value={d.id}>{d.name}</option>)}
              </FilterSelect>
              <FilterSelect label="Line" value={f.line} onChange={(v) => set({ line: v || null, workstation: null })} testId="analytics-line">
                <option value="">All</option>{(org.lines.data ?? []).map((l) => <option key={l.id} value={l.id}>{l.name}</option>)}
              </FilterSelect>
              {show.workstation !== false && (
                <FilterSelect label="Workstation" value={f.workstation} onChange={(v) => set({ workstation: v || null })}>
                  <option value="">All</option>{(ws.data?.items ?? []).filter((w) => !f.line || w.lineId === f.line).map((w) => <option key={w.id} value={w.id}>{w.code}</option>)}
                </FilterSelect>
              )}
              {show.machine && (
                <FilterSelect label="Machine" value={f.machine} onChange={(v) => set({ machine: v || null })}>
                  <option value="">All</option>{(machines.data?.items ?? []).map((m) => <option key={m.id} value={m.id}>{m.code}</option>)}
                </FilterSelect>
              )}
              {show.shift && (shifts.data?.length ?? 0) > 0 && (
                <FilterSelect label="Shift" value={f.shift} onChange={(v) => set({ shift: v || null })}>
                  <option value="">All</option>{shifts.data!.map((s) => <option key={s.id} value={s.id}>{s.name}</option>)}
                </FilterSelect>
              )}
            </>
          )}
          <label className="flex items-center gap-2 text-caption text-fg-secondary">From
            <Input type="date" className="h-9 [color-scheme:dark]" value={f.from} max={today} onChange={(e) => set({ from: e.target.value || null })} data-testid="analytics-from" />
          </label>
          <label className="flex items-center gap-2 text-caption text-fg-secondary">To
            <Input type="date" className="h-9 [color-scheme:dark]" value={f.to} max={today} onChange={(e) => set({ to: e.target.value || null })} data-testid="analytics-to" />
          </label>
          {show.eventSource !== false && (
            <FilterSelect label="Event source" value={f.eventSource} onChange={(v) => set({ eventSource: v || null })}>
              <option value="">Any</option><option value="DEVICE">Devices</option><option value="MANUAL">Manual</option><option value="SIMULATOR">Simulator</option>
            </FilterSelect>
          )}
          {show.family && (
            <FilterSelect label="Activity model" value={f.family} onChange={(v) => set({ family: v || null })}>
              <option value="">Posture (generic)</option><option value="garment">Garment activity</option>
            </FilterSelect>
          )}
          <FilterSelect label="Data" value={f.source} onChange={(v) => set({ source: v === "REAL" ? null : v })} testId="analytics-source">
            <option value="REAL">Real data</option><option value="SIMULATED">Simulated data</option>
          </FilterSelect>
          {extraCount > 0 && (
            <button type="button" className="ml-auto h-9 px-2 text-caption text-fg-secondary hover:text-fg-primary"
              onClick={() => set({ department: null, floor: null, line: null, workstation: null, machine: null, shift: null, eventSource: null, family: null, source: null })}>
              Clear filters
            </button>
          )}
        </div>
      )}
    </div>
  );
}

/** Scope, period, time zone, data source and warnings of a response. */
export function ScopeLine({ scope, warnings }: { scope: AnalyticsScope; warnings?: string[] }) {
  return (
    <div className="mb-4 space-y-2" data-testid="analytics-scope">
      {scope.source === "SIMULATED" && <Callout tone="demo">SIMULATED data from the simulators — not real production, machines or attendance.</Callout>}
      <p className="text-caption text-fg-tertiary">
        {scope.from === scope.to ? scope.from : `${scope.from} – ${scope.to}`} · {scope.scope}
        {scope.filters.filter((x) => x.name !== "Factory").map((x) => ` · ${x.name}: ${x.value}`).join("")} · updated {dhaka(scope.generatedAt)}
      </p>
      {(warnings ?? []).length > 0 && (
        <Callout tone="warning" testId="analytics-warnings"><ul className="list-disc pl-4 space-y-0.5">{warnings!.map((w) => <li key={w}>{w}</li>)}</ul></Callout>
      )}
    </div>
  );
}

/** Metric definitions, loaded once per page. */
export function useDefinitions(): Record<string, MetricDefinition> {
  const r = useResource<MetricDefinition[]>("/api/analytics/metrics");
  return useMemo(() => Object.fromEntries((r.data ?? []).map((d) => [d.id, d])), [r.data]);
}

function definitionText(d: MetricDefinition | undefined): string | undefined {
  return d ? `${d.formula}\nWindow: ${d.window}\nIncludes: ${d.includes}\nExcludes: ${d.excludes}${d.denominator ? `\nDenominator: ${d.denominator}` : ""}\nMissing data: ${d.missingData}` : undefined;
}

/** One KPI as a flat cell: label (with its definition on hover), value, and its denominator or note. */
export function KpiCard({ k, defs, testId, bare }: { k: Kpi; defs: Record<string, MetricDefinition>; testId?: string; bare?: boolean }) {
  const text = kpiText(k);
  const title = definitionText(defs[k.metricId]);
  return (
    <div className={cn("min-w-0 px-5 py-4", !bare && "border border-border-subtle bg-surface-1")} data-testid={testId ?? `kpi-${k.metricId}`}>
      <div className="flex items-start justify-between gap-2">
        <p className="truncate text-caption text-fg-secondary" title={k.label}>{k.label}</p>
        <span className="inline-flex shrink-0 items-center gap-1">
          {k.kind === "AI_ESTIMATE" && <Badge tone="accent">AI estimate</Badge>}
          {title && <span title={title} aria-label={`How ${k.label} is calculated: ${title}`} className="cursor-help text-fg-tertiary"><Info size={12} /></span>}
        </span>
      </div>
      {text !== null
        ? <p className="mt-1.5 text-[26px] font-light leading-none tabular-nums text-fg-primary">{text}</p>
        : <p className="mt-1.5 text-body text-fg-tertiary">{k.availability === "NOT_PERMITTED" ? "Not available for your role" : "No data"}</p>}
      <p className="mt-2 truncate text-caption text-fg-tertiary" title={k.note ?? undefined}>
        {k.denominator != null && k.numerator != null && k.availability === "OK" ? `${k.numerator.toLocaleString("en-US")} of ${k.denominator.toLocaleString("en-US")} · ` : ""}{k.note ?? KIND_LABEL[k.kind]}
      </p>
    </div>
  );
}

/**
 * KPIs as one strip of flat cells. KPIs without data are not drawn as empty
 * tiles: they are named in one line under the strip (with why, on hover).
 */
export function KpiGrid({ kpis, defs, className, cols = 4 }: { kpis: Kpi[]; defs: Record<string, MetricDefinition>; className?: string; cols?: 2 | 3 | 4 }) {
  const withData = kpis.filter((k) => kpiText(k) !== null);
  const without = kpis.filter((k) => kpiText(k) === null);
  return (
    <section className={cn("mb-4", className)}>
      {withData.length > 0 && (
        <div className={cn("grid grid-cols-2 gap-px border border-border-subtle bg-[var(--border-subtle)]",
          cols === 2 ? "md:grid-cols-2" : cols === 3 ? "md:grid-cols-3" : "md:grid-cols-4")}>
          {withData.map((k) => <div key={k.metricId} className="bg-surface-1"><KpiCard k={k} defs={defs} bare /></div>)}
          {Array.from({ length: (cols - (withData.length % cols)) % cols }).map((_, i) => <div key={`pad${i}`} className="hidden bg-surface-1 md:block" aria-hidden />)}
        </div>
      )}
      {without.length > 0 && <NoDataLine kpis={without} className={withData.length ? "mt-2" : ""} />}
    </section>
  );
}

/** "No data available: A, B, C" for KPIs without data, each with its reason on hover. */
export function NoDataLine({ kpis, className }: { kpis: Kpi[]; className?: string }) {
  return (
    <p className={cn("text-caption text-fg-tertiary", className)} data-testid="kpi-no-data">
      <span className="text-fg-secondary">No data available:</span>{" "}
      {kpis.map((k, i) => (
        <span key={k.metricId} data-testid={`kpi-${k.metricId}`} title={k.note ?? undefined}>
          {k.label}{k.availability === "NOT_PERMITTED" ? " (not for your role)" : ""}{i < kpis.length - 1 ? " · " : ""}
        </span>
      ))}
    </p>
  );
}

/** Horizontal bars, square and thin; clicking a row drills down (e.g. filters to that line). */
export function BarList<T>({ rows, value, label, extra, onSelect, empty = "No records available for this period.", testId }: {
  rows: T[]; value: (r: T) => number; label: (r: T) => string; extra?: (r: T) => string | null; onSelect?: (r: T) => void; empty?: string; testId?: string;
}) {
  const max = Math.max(1, ...rows.map((r) => Math.abs(value(r))));
  if (rows.length === 0) return <p className="py-6 text-center text-caption text-fg-tertiary">{empty}</p>;
  return (
    <ul className="space-y-3" data-testid={testId}>
      {rows.map((r, i) => {
        const v = value(r);
        const body = (
          <>
            <span className="flex items-baseline justify-between gap-3 text-caption">
              <span className="truncate text-left text-fg-primary" title={label(r)}>{label(r)}</span>
              <span className="shrink-0 tabular-nums text-fg-primary">{v.toLocaleString("en-US")}{extra?.(r) ? <span className="text-fg-tertiary"> · {extra(r)}</span> : null}</span>
            </span>
            <span className="mt-1.5 block h-2" style={{ background: TRACK }}>
              <span className="block h-full" style={{ width: `${(Math.abs(v) / max) * 100}%`, background: LIME }} />
            </span>
          </>
        );
        return (
          <li key={i}>
            {onSelect
              ? <button type="button" onClick={() => onSelect(r)} className="block w-full px-1 py-0.5 hover:bg-surface-2" title="Drill down">{body}</button>
              : <div className="px-1">{body}</div>}
          </li>
        );
      })}
    </ul>
  );
}

/** Output over time: columns for short series, lines (with the plan as a second line when there is one) for longer ones. */
export function TrendChart({ points, unit = "", testId }: { points: TrendPoint[]; unit?: string; testId?: string }) {
  // Days without records arrive as zeros, so an all-zero answer doesn't say whether records exist: state only what is known.
  if (points.length === 0 || points.every((p) => p.value === 0 && !p.planned))
    return <p className="py-8 text-center text-caption text-fg-tertiary">{points.length === 0 ? "No records available for this period." : "Nothing above zero in this period."}</p>;
  const hasPlan = points.some((p) => p.planned != null && p.planned > 0);
  if (points.length <= 2)
    return <Columns caption="Output per period" unit={unit} testId={testId} rows={points.map((p) => ({ key: p.key, label: p.label, value: p.value }))}
      limit={points.length === 1 && hasPlan ? { value: points[0].planned!, label: `Plan ${points[0].planned!.toLocaleString("en-US")}${unit}` } : null} />;
  if (!hasPlan && points.length <= 16)
    return <Columns caption="Output per period" unit={unit} testId={testId} rows={points.map((p) => ({ key: p.key, label: p.label, value: p.value }))} />;
  return (
    <TrendLines caption="Output over time" unit={unit} testId={testId}
      series={hasPlan ? [{ key: "v", label: "Counted", color: LIME }, { key: "p", label: "Planned", color: BLUE }] : [{ key: "v", label: "Counted", color: LIME }]}
      points={points.map((p) => ({ key: p.key, label: p.label, tick: p.label, values: { v: p.value, p: p.planned ?? null } }))} />
  );
}

export function DataTable({ columns, rows, empty = "No data.", testId }: { columns: string[]; rows: (string | number | null | undefined | React.ReactNode)[][]; empty?: string; testId?: string }) {
  if (rows.length === 0) return <p className="p-4 text-caption text-fg-tertiary">{empty}</p>;
  return (
    <div className="overflow-x-auto" data-testid={testId}>
      <table className="w-full text-caption">
        <thead><tr className="text-left text-fg-tertiary">{columns.map((c) => <th key={c} className="whitespace-nowrap px-4 py-2.5 font-normal">{c}</th>)}</tr></thead>
        <tbody>{rows.map((r, i) => <tr key={i} className="border-t border-border-subtle align-top hover:bg-surface-2">{r.map((c, j) => <td key={j} className={cn("px-4 py-2 tabular-nums text-fg-primary", j === 0 && "whitespace-nowrap")}>{c ?? "—"}</td>)}</tr>)}</tbody>
      </table>
    </div>
  );
}

export const pct = (v: number | null | undefined) => (v == null ? "—" : `${v} %`);
export const hrs = (v: number | null | undefined) => (v == null ? "—" : `${v.toFixed(1)} h`);
