"use client";

// The parts of the module analytics pages: filters kept in the URL, the module
// switcher, figures with their comparison and formula, chart cards with a table
// view, the statistical estimate, tables and the records behind the charts.

import Link from "next/link";
import { useRouter } from "next/navigation";
import { useEffect, useId, useRef, useState, type ReactNode } from "react";
import { ArrowDownRight, ArrowRight, ArrowUpRight, Info, Table2, X } from "lucide-react";
import { Callout } from "@/components/ui/Callout";
import { FilterSelect } from "@/components/ui/Field";
import { Input } from "@/components/ui/Input";
import { ErrorState, SkeletonRows } from "@/components/ui/Status";
import { Pagination } from "@/components/access/shared";
import { useQueryState } from "@/components/attendance/shared";
import { AN, addDays } from "@/components/analytics/shared";
import { RangeToggle, dayLabel } from "@/components/charts/kit";
import { ForecastView, ModuleChartView } from "@/components/charts/moduleCharts";
import { useResource } from "@/lib/useResource";
import { cn } from "@/lib/cn";
import { dhaka, dhakaToday, qs } from "@/lib/monitoring";
import {
  COMPARE_LABEL, GRAIN_LABEL, cellText, longDay, note, num, unitFor, unitHint, withUnit,
  type Cell, type Compare, type Grain, type ModuleAnalytics, type ModuleChart, type ModuleDefinition, type ModuleFilterName, type ModuleFilterOptions,
  type ModuleForecast, type ModuleKpi, type ModulePeriod, type ModuleRecords, type ModuleTable
} from "@/lib/moduleAnalytics";

// ─── Filters ──────────────────────────────────────────────────────────────

export type ModuleFilterState = ReturnType<typeof useModuleFilters>;

/** The filters from the URL and the API query they mean; a module only gets the filters it understands. */
export function useModuleFilters(base: string, filters: ModuleFilterName[]) {
  const q = useQueryState(base);
  // The address changes a moment after a filter does. A second change made in that moment must not drop the first.
  const waiting = useRef<Record<string, { value: string | null; at: number }>>({});
  useEffect(() => {
    for (const [k, w] of Object.entries(waiting.current)) if (q.get(k) === (w.value ?? "")) delete waiting.current[k];
  });
  const set = (next: Record<string, string | null>, resetPage = true) => {
    const at = Date.now();
    if (resetPage) delete waiting.current.page;
    for (const [k, w] of Object.entries(waiting.current)) if (at - w.at > 5000) delete waiting.current[k];
    for (const [k, value] of Object.entries(next)) waiting.current[k] = { value, at };
    q.set(Object.fromEntries(Object.entries(waiting.current).map(([k, w]) => [k, w.value])), resetPage);
  };
  const has = (n: ModuleFilterName) => filters.includes(n);
  const f = {
    factory: q.get("factory"), from: q.get("from"), to: q.get("to"), compare: (q.get("compare") || "PREVIOUS") as Compare, compareFrom: q.get("compareFrom"), compareTo: q.get("compareTo"),
    grain: q.get("grain") as Grain | "", department: has("department") ? q.get("department") : "", line: has("line") ? q.get("line") : "", style: has("style") ? q.get("style") : "",
    buyer: has("buyer") ? q.get("buyer") : "", source: has("source") ? q.get("source") : ""
  };
  // Half-entered custom dates: compare with the previous period until both are there.
  const custom = f.compare === "CUSTOM" && f.compareFrom && f.compareTo;
  const query = (extra: Record<string, string | number | null> = {}) => qs({
    factoryId: f.factory, from: f.from, to: f.to, compare: f.compare === "CUSTOM" && !custom ? null : f.compare === "PREVIOUS" ? null : f.compare,
    compareFrom: custom ? f.compareFrom : null, compareTo: custom ? f.compareTo : null, grain: f.grain, departmentId: f.department, lineId: f.line, styleId: f.style, buyer: f.buyer,
    source: f.source === "REAL" ? null : f.source, ...extra
  });
  /** The part of the address every module shares, for links between modules. */
  const shared = qs({ factory: f.factory, from: f.from, to: f.to, compare: f.compare === "PREVIOUS" ? null : f.compare, compareFrom: f.compareFrom, compareTo: f.compareTo, grain: f.grain });
  return { f, set, query, shared, get: q.get, page: q.page };
}

const PRESETS = [["7d", "7D", 7], ["30d", "30D", 30], ["90d", "90D", 90], ["1y", "1Y", 365]] as const;

/** A date box that applies once the date is complete and the person leaves it (typing a year passes through odd dates). */
function DateBox({ label, value, max, min, onChange, testId }: { label: string; value: string; max?: string; min?: string; onChange: (v: string) => void; testId?: string }) {
  const [text, setText] = useState(value);
  useEffect(() => setText(value), [value]);
  const apply = () => { if (text !== value && (text === "" || text >= "2000-01-01")) onChange(text); else if (text !== value) setText(value); };
  return (
    <label className="flex items-center gap-2 text-caption text-fg-tertiary">{label}
      <Input type="date" className="h-9 w-[9.5rem] [color-scheme:dark]" value={text} min={min} max={max} onChange={(e) => setText(e.target.value)} onBlur={apply} onKeyDown={(e) => { if (e.key === "Enter") apply(); }} data-testid={testId} />
    </label>
  );
}

export function ModuleFilterBar({ s, filters, period }: { s: ModuleFilterState; filters: ModuleFilterName[]; period?: ModulePeriod | null }) {
  const { f, set } = s;
  const today = dhakaToday();
  const options = useResource<ModuleFilterOptions>(`/api/analytics/filters${qs({ factoryId: f.factory })}`);
  const o = options.data;
  const has = (n: ModuleFilterName) => filters.includes(n);
  const preset = !f.from && !f.to ? "30d" : f.to && f.to !== today ? null : PRESETS.find(([, , d]) => f.from === addDays(today, -(d - 1)))?.[0] ?? null;
  const from = f.from || period?.from || addDays(f.to || today, -29);
  const to = f.to || period?.to || today;
  const wrong = from > to;
  const names: { key: string; label: string }[] = [];
  const name = (list: { id: string; label: string }[] | undefined, id: string) => list?.find((x) => x.id === id)?.label ?? "Selected";
  if (f.department) names.push({ key: "department", label: name(o?.departments, f.department) });
  if (f.line) names.push({ key: "line", label: name(o?.lines, f.line) });
  if (f.style) names.push({ key: "style", label: name(o?.styles, f.style) });
  if (f.buyer) names.push({ key: "buyer", label: f.buyer });
  return (
    <div className="mb-4 border border-border-subtle bg-surface-1 p-3" data-testid="module-filters">
      <div className="flex flex-wrap items-center gap-x-4 gap-y-2.5">
        <RangeToggle label="Period" testId="module-period" value={preset} options={PRESETS.map(([value, label]) => ({ value, label }))}
          onChange={(v) => set(v === "30d" ? { from: null, to: null } : { from: addDays(today, -(PRESETS.find((p) => p[0] === v)![2] - 1)), to: today })} />
        <DateBox label="From" value={from} max={today} onChange={(v) => set({ from: v || null, to })} testId="module-from" />
        <DateBox label="To" value={to} onChange={(v) => set({ to: v || null, from })} testId="module-to" />
        <FilterSelect label="Compare with" value={f.compare} onChange={(v) => set({ compare: v === "PREVIOUS" ? null : v, ...(v === "CUSTOM" ? {} : { compareFrom: null, compareTo: null }) })} testId="module-compare">
          {(Object.keys(COMPARE_LABEL) as Compare[]).map((c) => <option key={c} value={c}>{COMPARE_LABEL[c]}</option>)}
        </FilterSelect>
        {f.compare === "CUSTOM" && (
          <>
            <DateBox label="From" value={f.compareFrom} onChange={(v) => set({ compareFrom: v || null })} testId="module-compare-from" />
            <DateBox label="To" value={f.compareTo} onChange={(v) => set({ compareTo: v || null })} testId="module-compare-to" />
          </>
        )}
        <FilterSelect label="Group by" value={f.grain} onChange={(v) => set({ grain: v || null })} testId="module-grain">
          <option value="">Automatic</option>{(Object.keys(GRAIN_LABEL) as Grain[]).map((g) => <option key={g} value={g}>{GRAIN_LABEL[g]}</option>)}
        </FilterSelect>
        {(o?.factories.length ?? 0) > 1 && (
          <FilterSelect label="Factory" value={f.factory} onChange={(v) => set({ factory: v || null, department: null, line: null, style: null, buyer: null })} testId="module-factory">
            <option value="">All my factories</option>{o!.factories.map((x) => <option key={x.id} value={x.id}>{x.label}</option>)}
          </FilterSelect>
        )}
        {has("department") && (o?.departments.length ?? 0) > 0 && (
          <FilterSelect label="Department" value={f.department} onChange={(v) => set({ department: v || null })} testId="module-department">
            <option value="">All</option>{o!.departments.map((x) => <option key={x.id} value={x.id}>{x.label}</option>)}
          </FilterSelect>
        )}
        {has("line") && (o?.lines.length ?? 0) > 0 && (
          <FilterSelect label="Line" value={f.line} onChange={(v) => set({ line: v || null })} testId="module-line">
            <option value="">All</option>{o!.lines.map((x) => <option key={x.id} value={x.id}>{x.label}</option>)}
          </FilterSelect>
        )}
        {has("style") && (o?.styles.length ?? 0) > 0 && (
          <FilterSelect label="Style" value={f.style} onChange={(v) => set({ style: v || null })} testId="module-style">
            <option value="">All</option>{o!.styles.map((x) => <option key={x.id} value={x.id}>{x.label}</option>)}
          </FilterSelect>
        )}
        {has("buyer") && (o?.buyers.length ?? 0) > 0 && (
          <FilterSelect label="Buyer" value={f.buyer} onChange={(v) => set({ buyer: v || null })} testId="module-buyer">
            <option value="">All</option>{o!.buyers.map((x) => <option key={x} value={x}>{x}</option>)}
          </FilterSelect>
        )}
        {has("source") && (
          <FilterSelect label="Data" value={f.source || "REAL"} onChange={(v) => set({ source: v === "REAL" ? null : v })} testId="module-source">
            <option value="REAL">Real data</option><option value="SIMULATED">Simulated data</option>
          </FilterSelect>
        )}
      </div>
      {names.length > 0 && (
        <div className="mt-2.5 flex flex-wrap items-center gap-2 text-caption" data-testid="module-chips">
          <span className="text-fg-tertiary">Showing only</span>
          {names.map((n) => (
            <button key={n.key} type="button" onClick={() => set({ [n.key]: null })} className="inline-flex h-7 items-center gap-1.5 border border-[var(--accent)] px-2 text-fg-primary hover:bg-surface-2" aria-label={`Remove ${n.label}`}>{n.label}<X size={12} aria-hidden /></button>
          ))}
        </div>
      )}
      {wrong && <p className="mt-2 text-caption text-[var(--risk-high)]">The end date is before the start date.</p>}
      {f.compare === "CUSTOM" && !(f.compareFrom && f.compareTo) && <p className="mt-2 text-caption text-fg-tertiary">Choose both comparison dates. Until then the previous period is used.</p>}
    </div>
  );
}

/** What was counted: period, comparison, scope, when, and the warnings of the answer. */
export function ModuleScope({ d }: { d: { scope: string; period: ModulePeriod; comparison?: ModulePeriod | null; generatedAt: string; filters?: { name: string; value: string }[]; warnings?: string[]; source?: string } }) {
  const span = (p: ModulePeriod) => p.from === p.to ? longDay(p.from) : `${longDay(p.from)} – ${longDay(p.to)}`;
  return (
    <div className="mb-4 space-y-2" data-testid="module-scope">
      <p className="text-caption text-fg-tertiary">
        <span className="text-fg-secondary">{span(d.period)}</span>{d.comparison ? ` compared with ${span(d.comparison)}` : ""} · {d.scope}
        {(d.filters ?? []).filter((x) => x.name !== "Factory").map((x) => ` · ${x.name}: ${x.value}`).join("")} · updated {dhaka(d.generatedAt)}
      </p>
      {(d.warnings ?? []).length > 0 && <Callout tone={d.source === "SIMULATED" ? "demo" : "warning"} testId="module-warnings"><ul className="space-y-0.5">{d.warnings!.map((w) => <li key={w}>{w}</li>)}</ul></Callout>}
    </div>
  );
}

// ─── Module switcher ──────────────────────────────────────────────────────

export function groupModules(list: ModuleDefinition[]): [string, ModuleDefinition[]][] {
  const groups = new Map<string, ModuleDefinition[]>();
  for (const m of list) groups.set(m.group, [...(groups.get(m.group) ?? []), m]);
  return [...groups.entries()];
}

/** Every module the person may open, grouped: a list beside the page on wide screens, a menu on small ones. */
export function ModuleSwitcher({ current, shared }: { current: string; shared: string }) {
  const router = useRouter();
  const r = useResource<ModuleDefinition[]>("/api/analytics/modules");
  const groups = groupModules(r.data ?? []);
  if (!r.data || r.data.length < 2) return null;
  return (
    <>
      <div className="mb-4 xl:hidden">
        <FilterSelect label="Module" value={current} onChange={(v) => router.push(`${AN}/modules/${v}${shared}`)} testId="module-select">
          {groups.map(([g, items]) => <optgroup key={g} label={g}>{items.map((m) => <option key={m.id} value={m.id}>{m.title}</option>)}</optgroup>)}
        </FilterSelect>
      </div>
      <nav aria-label="Analytics modules" className="hidden w-52 shrink-0 xl:block" data-testid="module-nav">
        <div className="sticky top-4 space-y-4">
          {groups.map(([g, items]) => (
            <div key={g}>
              <p className="mb-1 px-2 text-[11px] uppercase tracking-wide text-fg-tertiary">{g}</p>
              <ul>{items.map((m) => (
                <li key={m.id}><Link href={`${AN}/modules/${m.id}${shared}`} aria-current={m.id === current ? "page" : undefined}
                  className={cn("block border-l-2 px-2 py-1.5 text-caption", m.id === current ? "border-[var(--accent)] bg-surface-2 text-fg-primary" : "border-transparent text-fg-secondary hover:bg-surface-2 hover:text-fg-primary")}>{m.title}</Link></li>
              ))}</ul>
            </div>
          ))}
        </div>
      </nav>
    </>
  );
}

// ─── Figures ──────────────────────────────────────────────────────────────

/** Change against the comparison: an arrow, the size, and a colour only when one direction is better. */
function Change({ k }: { k: ModuleKpi }) {
  if (k.changePct == null || k.value == null) return null;
  const up = k.changePct > 0;
  const flat = k.changePct === 0;
  const good = flat || !k.better ? null : (k.better === "UP") === up;
  const Icon = flat ? ArrowRight : up ? ArrowUpRight : ArrowDownRight;
  return (
    <span className={cn("inline-flex items-center gap-0.5 tabular-nums", good === null ? "text-fg-secondary" : good ? "text-[var(--risk-low)]" : "text-[var(--risk-high)]")}>
      <Icon size={13} aria-hidden />{up ? "+" : ""}{num(k.changePct)}{k.unit === "%" ? " points" : "%"}
      {good !== null && <span className="sr-only">{good ? " (better)" : " (worse)"}</span>}
    </span>
  );
}

export function ModuleKpiCell({ k, small }: { k: ModuleKpi; small?: boolean }) {
  const [open, setOpen] = useState(false);
  const id = useId();
  const unit = k.unit === "%" || k.unit === "r" ? "" : unitFor(k.value, k.unit);
  return (
    <div className={cn("min-w-0 bg-surface-1", small ? "px-4 py-3" : "px-5 py-4")} data-testid={`mkpi-${k.id}`}>
      <div className="flex items-start justify-between gap-2">
        <p className="text-caption text-fg-secondary">{k.label}</p>
        {!small && (
          <button type="button" onClick={() => setOpen((v) => !v)} aria-expanded={open} aria-controls={id} aria-label={`How ${k.label} is calculated`} className="-m-1.5 shrink-0 p-1.5 text-fg-tertiary hover:text-fg-primary"><Info size={13} aria-hidden /></button>
        )}
      </div>
      {k.value == null
        ? <p className="mt-1.5 text-body text-fg-tertiary">No data</p>
        : <p className={cn("mt-1.5 font-light leading-none tabular-nums text-fg-primary", small ? "text-[20px]" : "text-[26px]")}>{num(k.value)}{k.unit === "%" ? "%" : ""}{unit && <span className="ml-1.5 text-[12px] font-normal text-fg-tertiary">{unit}</span>}</p>}
      <p className="mt-2 flex flex-wrap items-center gap-x-2 text-caption text-fg-tertiary">
        <Change k={k} />
        {k.previous != null && <span>{small ? "" : `was ${withUnit(k.previous, k.unit)}`}</span>}
      </p>
      {!small && k.denominator != null && k.numerator != null && k.value != null && <p className="mt-0.5 text-caption text-fg-tertiary">{num(k.numerator)} of {num(k.denominator)}</p>}
      {!small && k.note && <p className="mt-0.5 text-caption text-fg-tertiary">{note(k.note)}</p>}
      {open && <p id={id} className="mt-2 border-l-2 border-[var(--accent)] pl-2 text-caption text-fg-secondary">{k.how}</p>}
    </div>
  );
}

/** Figures with data as one strip; those without are named in one line, each with its reason. */
export function ModuleKpis({ kpis }: { kpis: ModuleKpi[] }) {
  const [withData, without] = [kpis.filter((k) => k.value != null), kpis.filter((k) => k.value == null)];
  const pad = (n: number) => (n - (withData.length % n)) % n;
  return (
    <section className="mb-4" aria-label="Key figures" data-testid="module-kpis">
      {withData.length > 0 && (
        <div className="grid grid-cols-1 gap-px border border-border-subtle bg-[var(--border-subtle)] min-[420px]:grid-cols-2 lg:grid-cols-4">
          {withData.map((k) => <ModuleKpiCell key={k.id} k={k} />)}
          {Array.from({ length: pad(4) }).map((_, i) => <div key={i} className={cn("hidden bg-surface-1 lg:block", i < pad(2) && "min-[420px]:block")} aria-hidden />)}
        </div>
      )}
      {without.length > 0 && (
        <p className="mt-2 text-caption text-fg-tertiary" data-testid="module-no-data"><span className="text-fg-secondary">No data in this period:</span>{" "}
          {without.map((k) => k.note ? `${k.label} (${note(k.note).replace(/\.$/, "")})` : k.label).join(" · ")}</p>
      )}
    </section>
  );
}

// ─── Cards ────────────────────────────────────────────────────────────────

function PlainTable({ columns, rows, caption, testId }: { columns: string[]; rows: ReactNode[][]; caption: string; testId?: string }) {
  return (
    <div className="max-h-96 overflow-auto" data-testid={testId}>
      <table className="w-full text-caption">
        <caption className="sr-only">{caption}</caption>
        <thead className="sticky top-0 z-[1] bg-surface-1"><tr className="text-left text-fg-tertiary">{columns.map((c, i) => <th key={i} scope="col" className="whitespace-nowrap px-4 py-2.5 font-normal">{c}</th>)}</tr></thead>
        <tbody>{rows.map((r, i) => <tr key={i} className="border-t border-border-subtle align-top hover:bg-surface-2">{r.map((c, j) => <td key={j} className={cn("px-4 py-2 tabular-nums text-fg-primary", typeof c === "string" && c.length > 32 ? "min-w-48" : "whitespace-nowrap")}>{c}</td>)}</tr>)}</tbody>
      </table>
    </div>
  );
}

function Card({ title, hint, actions, children, className, testId, flush }: { title: string; hint?: ReactNode; actions?: ReactNode; children: ReactNode; className?: string; testId?: string; flush?: boolean }) {
  return (
    <section className={cn("min-w-0 border border-border-subtle bg-surface-1", className)} data-testid={testId}>
      <div className="flex items-start justify-between gap-3 px-5 pb-3 pt-5">
        <div className="min-w-0"><h3 className="text-[14px] font-medium text-fg-primary">{title}</h3>{hint && <p className="mt-0.5 text-caption text-fg-tertiary">{hint}</p>}</div>
        {actions && <div className="flex shrink-0 items-center gap-1">{actions}</div>}
      </div>
      <div className={flush ? "" : "px-5 pb-5"}>{children}</div>
    </section>
  );
}

function IconToggle({ on, onClick, label, children }: { on: boolean; onClick: () => void; label: string; children: ReactNode }) {
  return <button type="button" onClick={onClick} aria-pressed={on} aria-label={label} title={label} className={cn("grid size-8 place-content-center", on ? "bg-surface-3 text-fg-primary" : "text-fg-tertiary hover:text-fg-primary")}>{children}</button>;
}

/** The charts in rows without holes: a half-width chart waits for its partner, and one left alone takes the whole row. */
function arrange(charts: ModuleChart[]): { chart: ModuleChart; wide: boolean }[] {
  const halves = charts.filter((c) => !c.wide);
  const out: { chart: ModuleChart; wide: boolean }[] = [];
  const done = new Set<string>();
  for (const c of charts) {
    if (done.has(c.id)) continue;
    done.add(c.id);
    if (c.wide) { out.push({ chart: c, wide: true }); continue; }
    const partner = halves.find((h) => !done.has(h.id));
    if (partner) done.add(partner.id);
    out.push({ chart: c, wide: !partner });
    if (partner) out.push({ chart: partner, wide: false });
  }
  return out;
}

/** Every chart that has something to draw; the others are named in one line instead of standing there empty. */
export function ModuleCharts({ charts, onDrill }: { charts: ModuleChart[]; onDrill: (filter: string, value: string) => void }) {
  const without = charts.filter((c) => !c.hasData);
  return (
    <>
      {arrange(charts.filter((c) => c.hasData)).map(({ chart, wide }) => <ModuleChartCard key={chart.id} chart={chart} wide={wide} onDrill={onDrill} />)}
      {without.length > 0 && (
        <p className="text-caption text-fg-tertiary lg:col-span-2" data-testid="module-empty-charts"><span className="text-fg-secondary">Nothing to draw in this period for:</span> {without.map((c) => c.title).join(" · ")}</p>
      )}
    </>
  );
}

/** One chart with its formula and its numbers as a table. */
export function ModuleChartCard({ chart, wide, onDrill }: { chart: ModuleChart; wide: boolean; onDrill?: (filter: string, value: string) => void }) {
  const [how, setHow] = useState(false);
  const [table, setTable] = useState(false);
  const drill = onDrill && chart.drillFilter && chart.points.some((p) => p.drill);
  return (
    <Card title={chart.title} testId={`chart-${chart.id}`} className={wide ? "lg:col-span-2" : undefined} flush={table}
      hint={[chart.note ? note(chart.note) : unitHint(chart.unit), drill ? "Choose a row to see only that one." : null].filter(Boolean).join(" ")}
      actions={<>
        {chart.hasData && <IconToggle on={table} onClick={() => setTable((v) => !v)} label={`${chart.title}: show as a table`}><Table2 size={14} aria-hidden /></IconToggle>}
        <IconToggle on={how} onClick={() => setHow((v) => !v)} label={`How ${chart.title} is calculated`}><Info size={14} aria-hidden /></IconToggle>
      </>}>
      {how && <p className={cn("mb-4 border-l-2 border-[var(--accent)] pl-2 text-caption text-fg-secondary", table && "mx-5")}>{chart.how}</p>}
      {table
        ? <PlainTable caption={chart.title} columns={["", ...chart.series.map((s) => s.label)]} rows={chart.points.map((p) => [p.label, ...chart.series.map((s) => num(p.values[s.key]))])} />
        : <ModuleChartView chart={chart} onDrill={onDrill} />}
    </Card>
  );
}

/** The estimate, set apart from the recorded figures and named for what it is. */
export function ForecastCard({ f }: { f: ModuleForecast }) {
  return (
    <Card title={f.title} testId="module-forecast" className="lg:col-span-2 border-l-2 border-l-[#338ced]" hint="Statistical estimate from past days. Not recorded values and not an AI prediction.">
      {f.available
        ? <>
            <ForecastView f={f} day={dayLabel} />
            <p className="mt-3 text-caption text-fg-tertiary">
              Method: {f.method.charAt(0).toLowerCase() + f.method.slice(1)}, from {f.historyDays} days with records{f.history.length > 0 && ` (last one ${longDay(f.history[f.history.length - 1].date)})`}.
              {f.backtestErrorPct != null && ` Tried on days already known, it was off by ${num(f.backtestErrorPct)}% on average.`} {f.limits}
            </p>
          </>
        : <p className="py-4 text-caption text-fg-secondary">No estimate: {f.reason}</p>}
    </Card>
  );
}

export function ModuleTableCard({ t }: { t: ModuleTable }) {
  return (
    <Card title={t.title} hint={t.note} testId={`table-${t.id}`} className="lg:col-span-2" flush>
      {t.rows.length === 0 ? <p className="px-5 pb-5 text-caption text-fg-tertiary">Nothing to list in this period.</p>
        : <PlainTable caption={t.title} columns={t.columns} rows={t.rows.map((r) => r.map((c: Cell) => cellText(c)))} />}
    </Card>
  );
}

/** The source records behind the charts, a page at a time, each linking to its own page. */
export function ModuleRecordsCard({ d, s }: { d: ModuleAnalytics; s: ModuleFilterState }) {
  const kinds = d.module.records;
  const kind = kinds.find((k) => k.id === s.get("kind"))?.id ?? kinds[0]?.id;
  const r = useResource<ModuleRecords>(kind ? `/api/analytics/modules/${d.module.id}/records${s.query({ kind, page: s.page, pageSize: 20 })}` : null);
  if (!kind) return null;
  const data = r.data;
  return (
    <Card title="Records behind the figures" hint="With the same period and filters" testId="module-records" className="lg:col-span-2" flush
      actions={kinds.length > 1 && (
        <FilterSelect label="" value={kind} onChange={(v) => s.set({ kind: v })} testId="module-record-kind">{kinds.map((k) => <option key={k.id} value={k.id}>{k.title}</option>)}</FilterSelect>
      )}>
      {r.error && !data ? <ErrorState title="Could not load the records" body={r.error.message} retryLabel="Try again" onRetry={() => void r.reload()} />
        : !data ? <div className="px-5 pb-5"><SkeletonRows rows={5} /></div>
        : data.items.length === 0 ? <p className="px-5 pb-5 text-caption text-fg-tertiary">No records in this period.</p>
        : <PlainTable testId="module-records-table" caption={data.title} columns={data.columns}
            rows={data.items.map((x) => x.cells.map((c, i) => i === 0 && x.link ? <Link key={i} href={x.link} className="text-[var(--accent)] hover:underline">{cellText(c)}</Link> : cellText(c)))} />}
      {data && data.total > data.pageSize && <Pagination page={data.page} pageSize={data.pageSize} total={data.total} onPage={(p) => s.set({ page: String(p) }, false)} />}
    </Card>
  );
}
