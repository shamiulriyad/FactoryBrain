"use client";

// Production monitoring: today's published plan against verified output, line
// by line and shift by shift, with order progress, delivery forecasts,
// capacity warnings and open exceptions. Everything is read from stored
// records; where a line has no evidence of output the cell says "No data".

import Link from "next/link";
import { useState } from "react";
import { AlertTriangle, ChevronLeft, ChevronRight, SlidersHorizontal } from "lucide-react";
import { Callout } from "@/components/ui/Callout";
import { FilterSelect } from "@/components/ui/Field";
import { Input } from "@/components/ui/Input";
import { StatCard, type StatTone } from "@/components/ui/StatCard";
import { EmptyState } from "@/components/ui/EmptyState";
import { ErrorState, SkeletonRows } from "@/components/ui/Status";
import { DataTable, addDays } from "@/components/analytics/shared";
import { ChartCard, Columns, LIME, RangeToggle, TRACK, fmt } from "@/components/charts/kit";
import { LineBars, Meter } from "@/components/dashboards/charts";
import { ActualCell, BasisBadge, ForecastBadge, Legend, PL, PlanStatusBadge, SeverityBadge, StateBadge, type PlanningScope } from "@/components/planning/shared";
import { useResource } from "@/lib/useResource";
import { cn } from "@/lib/cn";
import { dhaka } from "@/lib/monitoring";
import { BASIS_TEXT, ORDER_STATUS_TEXT, num, pct, planningApi, type Monitor, type MonitorOrder } from "@/lib/planning";
import type { OrderStatus } from "@/services/contracts";

export function MonitorView({ scope }: { scope: PlanningScope }) {
  const { q, ctx, factoryId } = scope;
  const date = q.get("date") || ctx.today;
  const source = q.get("source") === "SIMULATED" ? "SIMULATED" : "REAL";
  const department = q.get("department");
  const floor = q.get("floor");
  const line = q.get("line");
  const extra = [department, floor, line, source === "SIMULATED" ? "x" : ""].filter(Boolean).length;
  const [open, setOpen] = useState(extra > 0);
  const r = useResource<Monitor>(planningApi.monitor({ factoryId, date, source, departmentId: department, floorId: floor, lineId: line }), { pollMs: 60_000 });
  const m = r.data;
  const go = (d: string) => q.set({ date: d === ctx.today ? null : d });

  return (
    <>
      <div className="mb-4" data-testid="monitor-filters">
        <div className="flex flex-wrap items-center gap-2">
          <div className="inline-flex items-center border border-border-subtle">
            <button type="button" className="grid h-9 w-9 place-items-center text-fg-secondary hover:bg-surface-2 hover:text-fg-primary" onClick={() => go(addDays(date, -1))} aria-label="Previous day">
              <ChevronLeft size={15} />
            </button>
            <Input type="date" className="h-9 w-40 border-0 [color-scheme:dark]" value={date} max={ctx.today} onChange={(e) => q.set({ date: e.target.value || null })}
              aria-label="Date (factory time)" data-testid="monitor-date" />
            <button type="button" className="grid h-9 w-9 place-items-center text-fg-secondary hover:bg-surface-2 hover:text-fg-primary disabled:opacity-30"
              onClick={() => go(addDays(date, 1))} disabled={date >= ctx.today} aria-label="Next day">
              <ChevronRight size={15} />
            </button>
          </div>
          {date !== ctx.today && <button type="button" className="h-9 px-2 text-caption text-[var(--accent)] hover:underline" onClick={() => go(ctx.today)}>Back to today</button>}
          <button type="button" onClick={() => setOpen((o) => !o)} aria-expanded={open}
            className={cn("inline-flex h-9 items-center gap-1.5 border px-3 text-caption transition-colors",
              open || extra ? "border-[var(--accent)] text-fg-primary" : "border-border-subtle text-fg-secondary hover:text-fg-primary")}>
            <SlidersHorizontal size={12} aria-hidden /> Filters{extra ? ` (${extra})` : ""}
          </button>
        </div>
        {open && (
          <div className="mt-3 flex flex-wrap items-end gap-2 border border-border-subtle bg-surface-1 p-3">
            <FilterSelect label="Department" value={department} onChange={(v) => q.set({ department: v || null })}>
              <option value="">All</option>{ctx.departments.map((d) => <option key={d.id} value={d.id}>{d.name}</option>)}
            </FilterSelect>
            <FilterSelect label="Floor" value={floor} onChange={(v) => q.set({ floor: v || null })}>
              <option value="">All</option>{ctx.floors.map((d) => <option key={d.id} value={d.id}>{d.name}</option>)}
            </FilterSelect>
            <FilterSelect label="Line" value={line} onChange={(v) => q.set({ line: v || null })} testId="monitor-line">
              <option value="">All</option>{ctx.lines.map((l) => <option key={l.id} value={l.id}>{l.name}</option>)}
            </FilterSelect>
            <FilterSelect label="Data" value={source} onChange={(v) => q.set({ source: v === "REAL" ? null : v })} testId="monitor-source">
              <option value="REAL">Real data</option><option value="SIMULATED">Simulated data</option>
            </FilterSelect>
            {extra > 0 && (
              <button type="button" className="ml-auto h-9 px-2 text-caption text-fg-secondary hover:text-fg-primary" onClick={() => q.set({ department: null, floor: null, line: null, source: null })}>
                Clear filters
              </button>
            )}
          </div>
        )}
      </div>

      {r.error && !m ? <ErrorState title="Could not load production monitoring" body={r.error.message} retryLabel="Try again" onRetry={() => void r.reload()} />
        : !m ? <SkeletonRows rows={8} />
        : <Body m={m} ctx={ctx} onDrill={(k, v) => q.set({ [k]: v })} />}
    </>
  );
}

type TableTab = "lines" | "orders" | "items" | "allocations";

function Body({ m, ctx, onDrill }: { m: Monitor; ctx: PlanningScope["ctx"]; onDrill: (key: string, value: string) => void }) {
  const s = m.summary;
  const [tab, setTab] = useState<TableTab>("lines");
  const achievementTone: StatTone = s.achievementPct == null ? "neutral" : s.achievementPct >= 90 ? "good" : s.achievementPct >= 70 ? "warn" : "bad";
  const hourlyHasData = m.hourly.some((h) => h.pieces > 0);
  const basis = new Set(m.lines.filter((l) => l.actual != null).map((l) => l.basis));
  const basisText = basis.size === 0 ? "No output recorded yet" : basis.size === 1 ? `Counted: ${(BASIS_TEXT[[...basis][0]] ?? [...basis][0]).toLowerCase()}` : "Counted from mixed sources";
  const attention = [
    { n: s.openExceptions, text: `open exception${s.openExceptions === 1 ? "" : "s"}`, href: `${PL}/exceptions?factory=${m.factoryId}`, testId: "kpi-exceptions" },
    { n: s.capacityWarnings, text: `capacity warning${s.capacityWarnings === 1 ? "" : "s"} (estimate)`, href: `${PL}/capacity?factory=${m.factoryId}`, testId: "kpi-capacity" },
    { n: s.linesWithoutOutputCounter, text: `of ${s.linesPlanned} planned line${s.linesPlanned === 1 ? "" : "s"} without an output counter`, href: `${PL}/setup?factory=${m.factoryId}`, testId: "kpi-no-counter" },
    { n: s.ordersDelayed, text: `delayed order${s.ordersDelayed === 1 ? "" : "s"}`, href: `${PL}/orders?factory=${m.factoryId}`, testId: "kpi-delayed" }
  ].filter((a) => a.n > 0);
  return (
    <div data-testid="monitor-body" className="space-y-4">
      {m.source === "SIMULATED" && <Callout tone="demo">SIMULATED data from the simulators — not real production. Manual output records are ignored.</Callout>}
      <p className="text-caption text-fg-tertiary" data-testid="monitor-scope">
        {m.factoryName} · {m.date} ({m.timeZone}) · {m.source === "SIMULATED" ? "simulated" : "real"} data · updated {dhaka(m.generatedAt)}
        {m.planStatus && <> · plan <Link href={`${PL}/plans?factory=${m.factoryId}&date=${m.date}`} className="text-accent hover:underline">{m.planReference}</Link> revision {m.planRevision} <PlanStatusBadge status={m.planStatus} /></>}
      </p>

      <section className="grid grid-cols-2 gap-3 md:grid-cols-3 xl:grid-cols-5" aria-label="Summary">
        <StatCard label="Target today" value={num(s.targetToday)} hint={m.planStatus ? "published plan" : "no plan published"} testId="kpi-target" />
        <StatCard label="Actual today" value={s.actualToday == null ? "No data" : num(s.actualToday)} hint={s.actualToday == null ? "no counter or recorded output yet" : basisText} testId="kpi-actual" />
        <div className="surface h-full px-5 py-4" data-testid="kpi-achievement" data-tone={achievementTone}>
          <p className="flex items-center gap-1.5 text-caption text-fg-secondary">
            {achievementTone !== "neutral" && <span className={cn("h-1.5 w-1.5 rounded-full", achievementTone === "good" ? "bg-[var(--risk-low)]" : achievementTone === "warn" ? "bg-[var(--risk-medium)]" : "bg-[var(--risk-high)]")} aria-hidden />}
            Target achievement
          </p>
          <p className="mt-1.5 text-[28px] font-light leading-[32px] tabular-nums text-fg-primary">{pct(s.achievementPct)}</p>
          <Meter className="mt-3" value={s.actualToday ?? 0} max={s.targetToday} label={`Achievement ${pct(s.achievementPct)} of the day's target`} />
        </div>
        <StatCard label="Remaining today" value={s.remainingToday == null ? "—" : num(s.remainingToday)} hint="unknown output counts as remaining" testId="kpi-remaining" />
        <StatCard label="Active orders" value={s.activeOrders} hint={`${s.ordersDueSoon} due within 7 days`} testId="kpi-active-orders" />
      </section>

      {(attention.length > 0 || m.warnings.length > 0) && (
        <div className="flex flex-wrap items-center gap-x-5 gap-y-2 border border-border-subtle bg-surface-1 px-4 py-3 text-caption" data-testid="monitor-warnings">
          <span className="inline-flex items-center gap-1.5 text-fg-secondary"><AlertTriangle size={13} className="text-[var(--risk-medium)]" aria-hidden /> Needs a look</span>
          {attention.map((a) => (
            <Link key={a.testId} href={a.href} className="text-fg-primary hover:text-[var(--accent)]" data-testid={a.testId}>
              <span className="tabular-nums">{a.n}</span> <span className="text-fg-secondary">{a.text}</span>
            </Link>
          ))}
          {m.warnings.filter((w) => !/output counter/i.test(w)).map((w) => <span key={w} className="text-fg-secondary">{w}</span>)}
        </div>
      )}

      <div className="grid gap-4 xl:grid-cols-5">
        <ChartCard className="xl:col-span-3" title="Lines: counted against target" hint={`${basisText} · bar length is the line's target`} testId="monitor-lines-chart">
          {m.lines.length === 0
            ? <EmptyState title="Nothing planned" body={m.planStatus ? "The published plan has no items for these filters." : "Publish a daily plan to see line targets here."} />
            : <LineBars testId="monitor-line-bars" rows={m.lines.map((l) => ({ id: l.lineId, name: l.lineName, target: l.target, actual: l.actual ?? null, pct: l.achievementPct ?? null, state: <StateBadge state={l.state} /> }))} />}
        </ChartCard>
        <ChartCard className="xl:col-span-2" title="Order progress" hint="Pieces made of each order's quantity · light part is allocated to lines" testId="monitor-order-progress">
          {m.orders.length === 0 ? <p className="py-10 text-center text-caption text-fg-tertiary">No active orders.</p> : <OrderBars orders={m.orders.slice(0, 6)} />}
        </ChartCard>
      </div>

      {(hourlyHasData || m.shifts.length > 1) && (
        <ChartCard title={hourlyHasData ? "Output by hour" : "Shifts: counted against target"}
          hint={hourlyHasData ? "Verified counter pieces at the output counters (factory time)" : "Per shift in today's plan"} testId="monitor-hourly">
          {hourlyHasData
            ? <Columns caption="Verified pieces per hour" testId="monitor-hourly-chart" rows={m.hourly.map((h) => ({ key: h.hour, label: h.label.split(/[–-]/)[0], value: h.pieces }))} />
            : <LineBars rows={m.shifts.map((x) => ({ id: x.shiftId, name: x.shiftName, target: x.target, actual: x.actual ?? null, pct: x.achievementPct ?? null, state: <StateBadge state={x.state} /> }))} />}
        </ChartCard>
      )}

      {m.exceptions.length > 0 && (
        <section className="border border-border-subtle bg-surface-1" data-testid="monitor-exceptions">
          <div className="flex items-center justify-between gap-3 px-5 pt-5">
            <h3 className="text-[14px] font-medium text-fg-primary">Capacity warnings and exceptions</h3>
            <Link href={`${PL}/exceptions?factory=${m.factoryId}`} className="text-caption text-accent hover:underline">All exceptions</Link>
          </div>
          <ul className="mt-3 divide-y divide-border-subtle border-t border-border-subtle">
            {m.exceptions.slice(0, 6).map((e) => (
              <li key={e.id} className="px-5 py-3 text-caption">
                <span className="flex items-center gap-2"><SeverityBadge severity={e.severity} /><span className="font-medium text-fg-primary">{e.title}</span></span>
                <span className="mt-0.5 block text-fg-secondary">{e.reason}</span>
              </li>
            ))}
          </ul>
        </section>
      )}

      <section className="border border-border-subtle bg-surface-1" data-testid="monitor-tables">
        <div className="flex flex-wrap items-center justify-between gap-3 px-5 pt-5">
          <h3 className="text-[14px] font-medium text-fg-primary">Details</h3>
          <RangeToggle<TableTab> label="Details table" value={tab} onChange={setTab} options={[
            { value: "lines", label: `Lines ${m.lines.length}` }, { value: "orders", label: `Orders ${m.orders.length}` },
            { value: "items", label: `Plan items ${m.items.length}` }, { value: "allocations", label: `Allocations ${m.allocations.length}` }
          ]} />
        </div>
        <div className="mt-3 border-t border-border-subtle">
          {tab === "lines" && (m.lines.length === 0 ? <p className="p-5 text-caption text-fg-tertiary">Nothing planned for these filters.</p> : (
            <DataTable testId="monitor-lines-table" columns={["Line", "Floor", "Department", "Target", "Actual", "Achievement", "Basis", "State"]}
              rows={m.lines.map((l) => [
                <button key="l" type="button" className="whitespace-nowrap text-accent hover:underline" onClick={() => onDrill("line", l.lineId)}>{l.lineName}</button>,
                l.floorId ? <button key="f" type="button" className="text-left hover:underline" onClick={() => onDrill("floor", l.floorId!)}>{l.floorName}</button> : "—",
                l.departmentId ? <button key="d" type="button" className="whitespace-nowrap hover:underline" onClick={() => onDrill("department", l.departmentId!)}>{l.departmentName}</button> : "—",
                num(l.target), l.actual == null ? <span key="a" className="text-fg-tertiary">No data</span> : num(l.actual), pct(l.achievementPct),
                <BasisBadge key="b" basis={l.basis} />, <span key="s" className="whitespace-nowrap"><StateBadge state={l.state} /></span>
              ])} />
          ))}
          {tab === "orders" && (m.orders.length === 0 ? <EmptyState title="No active orders" body="Planned and in-progress orders appear here." /> : <OrderTable orders={m.orders} />)}
          {tab === "items" && (m.items.length === 0 ? <p className="p-5 text-caption text-fg-tertiary">No plan items for these filters.</p> : (
            <DataTable testId="monitor-items" columns={["Order", "Line", "Shift", "Target", "Per hour", "Actual", "Expected by now", "Remaining", "State"]}
              rows={m.items.map((i) => [
                <Link key="o" href={`${PL}/orders/${i.orderId}?factory=${m.factoryId}`} className="font-mono text-[12px] text-accent hover:underline">{i.orderNumber}</Link>,
                i.lineName, i.shiftName, num(i.target), i.hourlyTarget == null ? "—" : num(i.hourlyTarget, 1), <ActualCell key="a" a={i.actual} />,
                i.actual.expectedByNow == null ? "—" : num(i.actual.expectedByNow), i.actual.remaining == null ? "—" : num(i.actual.remaining), <StateBadge key="s" state={i.actual.state} />
              ])} />
          ))}
          {tab === "allocations" && (m.allocations.length === 0 ? <p className="p-5 text-caption text-fg-tertiary">No allocation covers this date for these filters.</p> : (
            <DataTable testId="monitor-allocations" columns={["Line", "Order", "Quantity", "From", "To", "Priority", "Status"]}
              rows={m.allocations.map((a) => [a.lineName, <Link key="o" href={`${PL}/orders/${a.orderId}?factory=${m.factoryId}`} className="font-mono text-[12px] text-accent hover:underline">{a.orderNumber}</Link>,
                num(a.quantity), a.plannedStart, a.plannedEnd, a.priority, a.status])} />
          ))}
        </div>
      </section>

      {m.upcomingDeadlines.length > 0 && (
        <section className="border border-border-subtle bg-surface-1" data-testid="monitor-deadlines">
          <div className="px-5 pt-5">
            <h3 className="text-[14px] font-medium text-fg-primary">Upcoming delivery deadlines</h3>
            <p className="text-caption text-fg-tertiary">Within 14 days</p>
          </div>
          <div className="mt-3 border-t border-border-subtle"><OrderTable orders={m.upcomingDeadlines} /></div>
        </section>
      )}

      <Legend />
      <details className="mb-6 text-caption" data-testid="monitor-definitions">
        <summary className="cursor-pointer text-fg-secondary">How these numbers are calculated</summary>
        <ul className="mt-2 list-disc space-y-1 pl-5 text-fg-secondary">{m.definitions.map((d) => <li key={d}>{d}</li>)}</ul>
      </details>
      <span className="sr-only">{ctx.factoryName}</span>
    </div>
  );
}

/** Each order: pieces made (lime) and allocated to lines (lighter) out of its quantity, with its deadline. */
function OrderBars({ orders }: { orders: MonitorOrder[] }) {
  return (
    <ul className="space-y-4">
      {orders.map((o) => {
        const made = o.produced ?? 0;
        return (
          <li key={o.orderId}>
            <div className="mb-1.5 flex items-baseline justify-between gap-3 text-caption">
              <Link href={`${PL}/orders/${o.orderId}`} className="min-w-0 truncate text-fg-primary hover:text-[var(--accent)]">
                <span className="font-mono text-[12px]">{o.orderNumber}</span>{o.buyer && <span className="text-fg-tertiary"> · {o.buyer}</span>}
              </Link>
              <span className="shrink-0 tabular-nums text-fg-secondary">
                {o.produced == null ? "No data" : fmt(made)} / {fmt(o.quantity)}
                <span className={cn("ml-2", o.daysToDeadline != null && o.daysToDeadline < 0 ? "text-[var(--risk-high)]" : "text-fg-tertiary")}>
                  {o.daysToDeadline == null ? o.deliveryDeadline : o.daysToDeadline < 0 ? `${-o.daysToDeadline} d late` : `${o.daysToDeadline} d left`}
                </span>
              </span>
            </div>
            <div className="relative h-2" style={{ background: TRACK }} role="img"
              aria-label={`${o.orderNumber}: ${o.produced == null ? "no output data" : `${fmt(made)} made`}, ${fmt(o.allocated)} allocated of ${fmt(o.quantity)}`}>
              <div className="absolute inset-y-0 left-0" style={{ background: "rgba(255,255,255,0.16)", width: `${Math.min(100, (o.allocated / Math.max(1, o.quantity)) * 100)}%` }} />
              <div className="absolute inset-y-0 left-0" style={{ width: `${Math.min(100, (made / Math.max(1, o.quantity)) * 100)}%`, minWidth: made > 0 ? 2 : 0, background: LIME }} />
            </div>
          </li>
        );
      })}
    </ul>
  );
}

function OrderTable({ orders }: { orders: MonitorOrder[] }) {
  return (
    <DataTable testId="monitor-orders-table" columns={["Order", "Status", "Priority", "Deadline", "Quantity", "Allocated", "Output", "Completion", "Forecast"]}
      rows={orders.map((o) => [
        <span key="o"><Link href={`${PL}/orders/${o.orderId}`} className="font-mono text-[12px] text-accent hover:underline">{o.orderNumber}</Link>{o.buyer && <span className="block text-fg-tertiary">{o.buyer}</span>}</span>,
        ORDER_STATUS_TEXT[o.status as OrderStatus] ?? o.status, o.priority,
        <span key="d">{o.deliveryDeadline}<span className="block text-fg-tertiary">{o.daysToDeadline == null ? "" : o.daysToDeadline < 0 ? `${-o.daysToDeadline} days late` : `${o.daysToDeadline} days left`}</span></span>,
        num(o.quantity), num(o.allocated),
        o.produced == null ? <span key="p" className="text-fg-tertiary">No data</span> : <span key="p">{num(o.produced)} <BasisBadge basis={o.producedBasis} /></span>,
        pct(o.completionPct),
        <span key="f" title={o.forecastNote}><ForecastBadge status={o.forecastStatus} />{o.projectedCompletion && <span className="block text-fg-tertiary">≈ {o.projectedCompletion}</span>}</span>
      ])} />
  );
}
