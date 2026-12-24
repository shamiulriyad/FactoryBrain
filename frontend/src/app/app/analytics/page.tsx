"use client";

// The system-wide analytics entrance: the headline figures and the main trend
// of every module the person may open, for one period and one comparison, each
// leading to its own page. One request; the API leaves out what a role can't see.

import Link from "next/link";
import { ArrowRight } from "lucide-react";
import { RequirePermission } from "@/components/auth/RequireRole";
import { PageHeader } from "@/components/ui/PageHeader";
import { Callout } from "@/components/ui/Callout";
import { ErrorState, SkeletonRows } from "@/components/ui/Status";
import { AN, AnalyticsTabs } from "@/components/analytics/shared";
import { ModuleFilterBar, ModuleKpiCell, ModuleScope, groupModules, useModuleFilters } from "@/components/analytics/modules";
import { ModuleChartView } from "@/components/charts/moduleCharts";
import { useResource } from "@/lib/useResource";
import { cn } from "@/lib/cn";
import { MODULE_PERMS, type ModuleHeadline, type SystemAnalytics } from "@/lib/moduleAnalytics";

export default function SystemAnalyticsPage() {
  return (
    <RequirePermission perms={MODULE_PERMS} what="Analytics">
      <SystemOverview />
    </RequirePermission>
  );
}

function SystemOverview() {
  const s = useModuleFilters(AN, []);
  const r = useResource<SystemAnalytics>(`/api/analytics/summary${s.query()}`);
  const d = r.data;
  const byId = new Map((d?.modules ?? []).map((m) => [m.module.id, m]));
  return (
    <div className="page" data-testid="analytics-system">
      <PageHeader eyebrow="Analytics" title="System overview"
        description="The main figures of every module you may open, from the records people and devices entered. Open a module for its charts, estimates and records." />
      <div className="mt-5"><AnalyticsTabs /></div>
      <ModuleFilterBar s={s} filters={[]} period={d?.period} />
      {r.error && (d
        ? <Callout tone="warning" className="mb-4" title="These are the last figures that loaded">{r.error.message}</Callout>
        : <ErrorState title="Could not load analytics" body={r.error.message} retryLabel="Try again" onRetry={() => void r.reload()} />)}
      {!d ? !r.error && <SkeletonRows rows={10} /> : (
        <div className={cn("transition-opacity", r.refreshing && "opacity-60")} aria-busy={r.refreshing}>
          <ModuleScope d={d} />
          <div className="space-y-6">
            {groupModules(d.modules.map((m) => m.module)).map(([group, items]) => (
              <section key={group} aria-label={group}>
                <h2 className="mb-2 text-[12px] uppercase tracking-wide text-fg-tertiary">{group}</h2>
                <div className="grid gap-4 lg:grid-cols-2">
                  {items.map((m, i) => <ModuleCard key={m.id} m={byId.get(m.id)!} shared={s.shared} wide={items.length % 2 === 1 && i === items.length - 1} />)}
                </div>
              </section>
            ))}
          </div>
        </div>
      )}
    </div>
  );
}

function ModuleCard({ m, shared, wide }: { m: ModuleHeadline; shared: string; wide: boolean }) {
  const href = `${AN}/modules/${m.module.id}${shared}`;
  const kpis = m.kpis.filter((k) => k.value != null);
  return (
    <article className={cn("flex min-w-0 flex-col border border-border-subtle bg-surface-1", wide && "lg:col-span-2")} data-testid={`module-card-${m.module.id}`}>
      <div className="flex items-start justify-between gap-3 px-5 pb-3 pt-5">
        <div className="min-w-0">
          <h3 className="text-[15px] font-medium text-fg-primary"><Link href={href} className="hover:underline">{m.module.title}</Link></h3>
          <p className="mt-0.5 text-caption text-fg-tertiary">{m.module.purpose}</p>
        </div>
        <Link href={href} className="inline-flex shrink-0 items-center gap-1 text-caption text-[var(--accent)]" aria-label={`Open ${m.module.title}`}>Open <ArrowRight size={12} aria-hidden /></Link>
      </div>
      {m.error ? <p className="px-5 pb-5 text-caption text-[var(--risk-medium)]">{m.error}</p> : (
        <>
          {kpis.length > 0 && (
            <div className="grid grid-cols-1 gap-px border-y border-border-subtle bg-[var(--border-subtle)] min-[420px]:grid-cols-3">
              {kpis.map((k) => <ModuleKpiCell key={k.id} k={k} small />)}
              {Array.from({ length: Math.max(0, 3 - kpis.length) }).map((_, i) => <div key={i} className="hidden bg-surface-1 min-[420px]:block" aria-hidden />)}
            </div>
          )}
          {m.trend && m.trend.hasData
            ? <div className="px-5 pb-5 pt-4"><p className="mb-2 text-caption text-fg-secondary">{m.trend.title}</p><ModuleChartView chart={m.trend} /></div>
            : <p className="px-5 py-5 text-caption text-fg-tertiary">{kpis.length ? "Nothing dated in this period to draw over time." : "Nothing recorded in this period."}</p>}
          {(m.warnings ?? []).map((w) => <p key={w} className="border-t border-border-subtle px-5 py-3 text-caption text-[var(--risk-medium)]">{w}</p>)}
        </>
      )}
    </article>
  );
}
