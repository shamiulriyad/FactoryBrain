"use client";

// Factory overview: workforce, production, machines now, overtime, open
// alerts and when each data source last delivered data. Every KPI shows its
// definition and denominator; missing data reads "No data", never zero.
// Two trend charts on top: attendance and counted output per day, over the
// chosen period (or the last 14 days when the period is a single day).

import Link from "next/link";
import { ArrowRight } from "lucide-react";
import { RequirePermission } from "@/components/auth/RequireRole";
import { PageHeader } from "@/components/ui/PageHeader";
import { ErrorState, SkeletonRows } from "@/components/ui/Status";
import {
  AN, ANALYTICS_PERMS, AnalyticsFilterBar, AnalyticsTabs, DataTable, KpiCard, NoDataLine, ScopeLine, addDays, useAnalyticsFilters, useDefinitions
} from "@/components/analytics/shared";
import { dayLabel } from "@/components/charts/kit";
import { AttendanceTrendCard, OutputTrendCard } from "@/components/analytics/trends";
import { useResource } from "@/lib/useResource";
import { useCan } from "@/lib/auth";
import { P } from "@/lib/access";
import { cn } from "@/lib/cn";
import { ago, dhakaToday } from "@/lib/monitoring";
import { kpiText, type FactoryOverview, type KpiGroup, type MetricDefinition } from "@/lib/analytics";

export default function AnalyticsOverviewPage() {
  return (
    <RequirePermission perms={ANALYTICS_PERMS} what="Factory analytics">
      <Overview />
    </RequirePermission>
  );
}

function Overview() {
  const { f, set, query, factories } = useAnalyticsFilters(`${AN}/factory`);
  const defs = useDefinitions();
  const r = useResource<FactoryOverview>(`/api/analytics/overview${query()}`, { pollMs: 60_000 });
  const d = r.data;
  return (
    <div className="page" data-testid="analytics-overview">
      <PageHeader eyebrow="Factory analytics" title="Factory overview"
        description="Measured facts from attendance, production counters, machine sensors and alerts, with their definitions and data coverage." />
      <AnalyticsTabs />
      <AnalyticsFilterBar f={f} set={set} factories={factories} show={{ workstation: false }} />
      {r.error && !d ? <ErrorState title="Could not load analytics" body={r.error.message} retryLabel="Try again" onRetry={() => void r.reload()} />
        : !d ? <SkeletonRows rows={8} />
        : (
          <>
            <ScopeLine scope={d.scope} warnings={d.warnings} />
            <Trends query={query} from={f.from} to={f.to} />
            <div className="grid gap-4 xl:grid-cols-2">
              {d.groups.map((g) => <Group key={g.id} g={g} defs={defs} href={g.link ? `${g.link}${query()}` : null} />)}
            </div>
            <section className="mt-4 border border-border-subtle bg-surface-1" data-testid="overview-coverage">
              <div className="px-5 pt-5">
                <h3 className="text-[14px] font-medium text-fg-primary">Data coverage</h3>
                <p className="text-caption text-fg-tertiary">How much data each source delivered in this scope and period, and when it last did</p>
              </div>
              <div className="mt-3">
                <DataTable columns={["Source", "Records", "Last record", "Status", "Note"]} empty="No data source is visible for your role."
                  rows={d.coverage.map((c) => [c.label, c.records.toLocaleString("en-US"), c.lastRecordAt ? ago(c.lastRecordAt) : "never",
                    <span key={c.source} className="inline-flex items-center gap-1.5">
                      <span className={cn("h-1.5 w-1.5 rounded-full", c.availability === "OK" ? "bg-[var(--risk-low)]" : "bg-fg-tertiary")} aria-hidden />
                      {c.availability === "OK" ? "Data" : "No data"}
                    </span>, c.note])} />
              </div>
            </section>
          </>
        )}
    </div>
  );
}

/** One KPI group: a card with its KPIs as flat cells; KPIs without data named in one line. */
function Group({ g, defs, href }: { g: KpiGroup; defs: Record<string, MetricDefinition>; href: string | null }) {
  const withData = g.kpis.filter((k) => kpiText(k) !== null);
  const without = g.kpis.filter((k) => kpiText(k) === null);
  const wide = withData.length > 4;
  const cols = wide ? 4 : withData.length >= 3 ? 3 : 2;
  return (
    <section className={cn("border border-border-subtle bg-surface-1", wide && "xl:col-span-2")} data-testid={`overview-${g.id}`}>
      <div className="flex items-start justify-between gap-3 px-5 pt-5">
        <div className="min-w-0">
          <h3 className="text-[14px] font-medium text-fg-primary">{g.title}</h3>
          {g.note && <p className="text-caption text-fg-tertiary">{g.note}</p>}
        </div>
        {href && <Link href={href} className="inline-flex shrink-0 items-center gap-1 text-caption text-[var(--accent)]">Details <ArrowRight size={12} /></Link>}
      </div>
      {withData.length > 0 && (
        <div className={cn("mt-3 grid grid-cols-2 gap-px border-t border-border-subtle bg-[var(--border-subtle)]", cols === 4 ? "md:grid-cols-4" : cols === 3 ? "md:grid-cols-3" : "md:grid-cols-2")}>
          {withData.map((k) => <div key={k.metricId} className="bg-surface-1"><KpiCard k={k} defs={defs} bare /></div>)}
          {Array.from({ length: (cols - (withData.length % cols)) % cols }).map((_, i) => <div key={`pad${i}`} className="hidden bg-surface-1 md:block" aria-hidden />)}
        </div>
      )}
      {without.length > 0 && <NoDataLine kpis={without} className={cn("px-5 pb-4", withData.length ? "pt-3 border-t border-border-subtle" : "pt-3")} />}
    </section>
  );
}

/** Attendance and counted output per day over the period (at least 14 days, so a single day still shows a trend). */
function Trends({ query, from, to }: { query: (extra?: Record<string, string | null>) => string; from: string; to: string }) {
  const today = dhakaToday();
  const end = to || today;
  const start = from && from !== end ? from : addDays(end, -13);
  const span = { from: start, to: end };
  const canWorkforce = useCan(P.AttendanceView, P.OvertimeView, P.WorkersView);
  const canProduction = useCan(P.ProductionView, P.MonitoringView);
  if (!canWorkforce && !canProduction) return null;
  const days = `${dayLabel(start)} – ${dayLabel(end)}`;
  return (
    <div className={cn("mb-4 grid gap-4", canWorkforce && canProduction && "xl:grid-cols-2")}>
      {canWorkforce && <AttendanceTrendCard path={`/api/analytics/workforce${query(span)}`} days={days} />}
      {canProduction && <OutputTrendCard path={`/api/analytics/production${query(span)}`} days={days} />}
    </div>
  );
}
