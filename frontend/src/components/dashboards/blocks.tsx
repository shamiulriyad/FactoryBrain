"use client";

// Dashboard blocks that read the planning module: today's plan against verified
// output (with a chart per line and per hour), delivery deadlines and open
// exceptions. Both blocks read the same /api/planning/monitor answer (one request).
// They respect the viewer's scope (a supervisor gets their own lines) and say
// "no data" when there is none.

import Link from "next/link";
import { AlertTriangle } from "lucide-react";
import { Badge } from "@/components/ui/Badge";
import { Skeleton } from "@/components/ui/Skeleton";
import { StatCard } from "@/components/ui/StatCard";
import { Card, Empty, Section } from "@/components/dashboards/kit";
import { HourlyColumns, LineBars, Meter } from "@/components/dashboards/charts";
import { ForecastBadge, SeverityBadge, StateBadge } from "@/components/planning/shared";
import { useCan } from "@/lib/auth";
import { P } from "@/lib/access";
import { useResource } from "@/lib/useResource";
import { num, pct, planningApi, type Monitor } from "@/lib/planning";
import { dhaka } from "@/lib/monitoring";

const PL = "/app/planning";

/** Where today's counts come from: counters (verified), people, or both. */
function basisText(bases: string[]): string {
  const set = new Set(bases.filter((b) => b !== "NONE"));
  if (set.size === 0) return "no output recorded yet";
  if (set.size > 1) return "from counters and from people";
  return set.has("COUNTER") ? "verified at output counters" : "recorded by people";
}

/** Today's monitor for the factory; shared by every block on the page. */
function useMonitor(factoryId: string) {
  const allowed = useCan(P.PlanningView);
  const r = useResource<Monitor>(allowed && factoryId ? planningApi.monitor({ factoryId }) : null, { pollMs: 60_000 });
  return { allowed, ...r };
}

function ChartCard({ title, hint, children, className }: { title: string; hint?: string; children: React.ReactNode; className?: string }) {
  return (
    <Card className={className}>
      <div className="p-5">
        <div className="mb-4">
          <h3 className="text-[14px] font-medium text-fg-primary">{title}</h3>
          {hint && <p className="text-caption text-fg-tertiary">{hint}</p>}
        </div>
        {children}
      </div>
    </Card>
  );
}

/** Today's published plan against verified output, line by line and hour by hour. */
export function PlanToday({ factoryId, compact = false }: { factoryId: string; compact?: boolean }) {
  const r = useMonitor(factoryId);
  if (!r.allowed) return null;
  const m = r.data;
  const s = m?.summary;
  const tone = s?.achievementPct == null ? "neutral" : s.achievementPct >= 90 ? "good" : s.achievementPct >= 70 ? "warn" : "bad";
  return (
    <Section title="Today's production" hint={m ? `${m.date} · ${m.planStatus ? `plan ${m.planReference} (${m.planStatus.toLowerCase()})` : "no plan published yet"}` : undefined}
      href={`${PL}?factory=${factoryId}`} linkLabel="Open monitoring" testId="home-plan-today">
      {r.error && !m ? <Card><Empty>Could not load today&apos;s production: {r.error.message}</Empty></Card>
        : !m || !s ? (
          <>
            <div className="grid gap-3 grid-cols-2 xl:grid-cols-4">{[0, 1, 2, 3].map((i) => <Skeleton key={i} className="h-28" />)}</div>
            {!compact && <div className="mt-4 grid gap-4 lg:grid-cols-5"><Skeleton className="h-64 lg:col-span-3" /><Skeleton className="h-64 lg:col-span-2" /></div>}
          </>
        ) : (
          <>
            <div className="grid gap-3 grid-cols-2 xl:grid-cols-4">
              <StatCard label="Target today" value={num(s.targetToday)} hint={`${s.linesPlanned} line${s.linesPlanned === 1 ? "" : "s"} in the published plan`} testId="home-target" />
              <StatCard label="Counted today" value={s.actualToday == null ? "No data" : num(s.actualToday)}
                hint={s.actualToday == null ? "no output recorded yet" : s.remainingToday != null && s.remainingToday > 0 ? `${num(s.remainingToday)} still to make` : "target reached"} testId="home-actual" />
              <StatCard label="Achievement" value={pct(s.achievementPct)} tone={tone} testId="home-achievement"
                hint={<Meter value={s.actualToday ?? 0} max={s.targetToday} label={`Counted ${s.actualToday ?? 0} of ${s.targetToday}`} className="mt-2" />} />
              <StatCard label="Delayed orders" value={s.ordersDelayed} tone={s.ordersDelayed > 0 ? "bad" : "good"} hint={`${s.activeOrders} active · ${s.ordersDueSoon} due soon`}
                href={`${PL}/orders?factory=${factoryId}`} testId="home-delayed" />
            </div>
            {!compact && (
              <div className="mt-4 grid gap-4 lg:grid-cols-5">
                <ChartCard title="Lines: counted against target" hint={m.lines.length ? `Today, per line · ${basisText(m.lines.map((l) => l.basis))}` : undefined} className={m.hourly.some((h) => h.pieces > 0) || m.shifts.length > 0 ? "lg:col-span-3" : "lg:col-span-5"}>
                  {m.lines.length === 0
                    ? <Empty>{m.planStatus ? "The published plan has no items for you." : "Nothing is planned for today."}</Empty>
                    : <LineBars testId="home-lines" rows={m.lines.map((l) => ({ id: l.lineId, name: l.lineName, target: l.target, actual: l.actual ?? null, pct: l.achievementPct ?? null, state: <StateBadge state={l.state} /> }))} />}
                </ChartCard>
                {m.hourly.some((h) => h.pieces > 0) ? (
                  <ChartCard title="Output by hour" hint="Pieces counted at output counters in each hour today" className="lg:col-span-2">
                    <HourlyColumns points={m.hourly} testId="home-hourly" />
                  </ChartCard>
                ) : m.shifts.length > 0 ? (
                  <ChartCard title="Shifts: counted against target" hint="Today, per shift (no hourly counter data yet)" className="lg:col-span-2">
                    <LineBars testId="home-shifts" rows={m.shifts.map((x) => ({ id: x.shiftId, name: x.shiftName, target: x.target, actual: x.actual ?? null, pct: x.achievementPct ?? null }))} />
                  </ChartCard>
                ) : null}
              </div>
            )}
            {!compact && m.upcomingDeadlines.length > 0 && (
              <Card className="mt-4">
                <p className="px-5 pt-4 text-[14px] font-medium text-fg-primary">Delivery deadlines within 14 days</p>
                <ul className="divide-y divide-border-subtle" data-testid="home-deadlines">
                  {m.upcomingDeadlines.slice(0, 5).map((o) => (
                    <li key={o.orderId} className="grid grid-cols-[minmax(0,1fr)_auto] items-center gap-x-4 gap-y-1 px-5 py-2.5 text-caption sm:grid-cols-[10rem_minmax(0,1fr)_auto_auto]">
                      <Link href={`${PL}/orders/${o.orderId}?factory=${factoryId}`} className="font-mono text-[12px] text-fg-primary underline-offset-4 hover:underline">{o.orderNumber}</Link>
                      <span className="hidden truncate text-fg-tertiary sm:block">{o.buyer ?? ""}</span>
                      <span className="tabular-nums text-fg-secondary">{o.deliveryDeadline} · {o.daysToDeadline == null ? "" : o.daysToDeadline < 0 ? `${-o.daysToDeadline} days late` : `${o.daysToDeadline} days left`}</span>
                      <ForecastBadge status={o.forecastStatus} />
                    </li>
                  ))}
                </ul>
              </Card>
            )}
          </>
        )}
    </Section>
  );
}

/** Open and acknowledged production exceptions, most severe first (from today's monitor). */
export function OpenExceptions({ factoryId, limit = 4 }: { factoryId: string; limit?: number }) {
  const r = useMonitor(factoryId);
  if (!r.allowed) return null;
  const all = (r.data?.exceptions ?? []).filter((e) => e.status !== "RESOLVED");
  const open = all.slice(0, limit);
  return (
    <Section title="Needs attention" hint={r.data ? `${all.length} open · delays and data gaps found from counters, machines and capacity` : undefined}
      href={`${PL}/exceptions?factory=${factoryId}`} linkLabel="All exceptions" testId="home-exceptions">
      <Card>
        {r.error && !r.data ? <Empty>Could not load exceptions: {r.error.message}</Empty>
          : !r.data ? <div className="p-4"><Skeleton className="h-16" /></div>
          : open.length === 0 ? <Empty>Nothing open. The check runs every ten minutes while a plan is published.</Empty>
          : (
            <ul className="divide-y divide-border-subtle">
              {open.map((e) => (
                <li key={e.id} className="flex items-start gap-3 px-5 py-3.5 text-caption">
                  <AlertTriangle size={15} className="mt-0.5 shrink-0 text-fg-tertiary" aria-hidden />
                  <div className="min-w-0 flex-1">
                    <p className="flex flex-wrap items-center gap-2 font-medium text-fg-primary"><SeverityBadge severity={e.severity} />{e.title}</p>
                    <p className="mt-0.5 text-fg-secondary">{e.reason}</p>
                    <p className="mt-0.5 text-fg-tertiary">Detected {dhaka(e.detectedAt)}{e.status === "ACKNOWLEDGED" && <Badge className="ml-2">Acknowledged</Badge>}</p>
                  </div>
                </li>
              ))}
            </ul>
          )}
      </Card>
    </Section>
  );
}
