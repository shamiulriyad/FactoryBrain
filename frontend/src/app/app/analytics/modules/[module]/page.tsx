"use client";

// One module's analytics: figures with their comparison, charts, the estimate
// where the history allows one, tables, what the figures can't tell, and the
// records behind them. The same page for every module; the API says what's in it.

import Link from "next/link";
import { useParams } from "next/navigation";
import { useState } from "react";
import { ArrowUpRight, Download } from "lucide-react";
import { RequirePermission } from "@/components/auth/RequireRole";
import { PageHeader } from "@/components/ui/PageHeader";
import { Button } from "@/components/ui/Button";
import { Callout } from "@/components/ui/Callout";
import { EmptyState } from "@/components/ui/EmptyState";
import { ErrorState, SkeletonRows } from "@/components/ui/Status";
import { useToast } from "@/components/ui/Toast";
import { AN, AnalyticsTabs } from "@/components/analytics/shared";
import { ForecastCard, ModuleCharts, ModuleFilterBar, ModuleKpis, ModuleRecordsCard, ModuleScope, ModuleSwitcher, ModuleTableCard, useModuleFilters } from "@/components/analytics/modules";
import { errorMessage, isApiError } from "@/lib/api";
import { downloadCsv } from "@/lib/workers";
import { useResource } from "@/lib/useResource";
import { cn } from "@/lib/cn";
import { MODULE_PERMS, type ModuleAnalytics, type ModuleDefinition } from "@/lib/moduleAnalytics";

export default function ModulePage() {
  const id = useParams<{ module: string }>()?.module ?? "";
  return (
    <RequirePermission perms={MODULE_PERMS} what="Analytics">
      <Gate key={id} id={id} />
    </RequirePermission>
  );
}

/** The module's definition first: it says which filters exist, and whether this person may open it at all. */
function Gate({ id }: { id: string }) {
  const list = useResource<ModuleDefinition[]>("/api/analytics/modules");
  if (!list.data) return <div className="page">{list.error ? <ErrorState title="Could not load analytics" body={list.error.message} retryLabel="Try again" onRetry={() => void list.reload()} /> : <SkeletonRows rows={8} />}</div>;
  const def = list.data.find((m) => m.id === id);
  if (!def) return (
    <div className="page" data-testid="module-unavailable">
      <EmptyState title="These analytics aren't available to you" body="Your role doesn't include the records of this module, or the address is wrong." />
      <p className="text-center"><Link href={AN} className="text-body text-[var(--accent)] hover:underline">Back to the system overview</Link></p>
    </div>
  );
  return <ModuleView def={def} />;
}

function ModuleView({ def }: { def: ModuleDefinition }) {
  const s = useModuleFilters(`${AN}/modules/${def.id}`, def.filters);
  const toast = useToast();
  const [busy, setBusy] = useState<string | null>(null);
  const r = useResource<ModuleAnalytics>(`/api/analytics/modules/${def.id}${s.query()}`);
  const d = r.data;

  async function exportAs(format: "csv" | "pdf") {
    setBusy(format);
    try {
      await downloadCsv(`/api/analytics/modules/${def.id}/export${s.query({ format })}`, `bunonbrain-${def.id}.${format}`);
      toast.push({ tone: "success", title: `${format.toUpperCase()} downloaded` });
    } catch (e) {
      toast.push({ tone: "error", title: "Export failed", description: errorMessage(e) });
    } finally {
      setBusy(null);
    }
  }

  const drill = (filter: string, value: string) => s.set({ [filter]: value });
  return (
    <div className="page" data-testid={`analytics-module-${def.id}`}>
      <PageHeader eyebrow={`Analytics · ${def.group}`} title={def.title} description={def.purpose}
        actions={<>
          {def.link && <Link href={def.link} className="inline-flex h-9 items-center gap-1 px-2 text-caption text-[var(--accent)] hover:underline">Open the module <ArrowUpRight size={13} aria-hidden /></Link>}
          {(["csv", "pdf"] as const).map((f) => <Button key={f} variant="secondary" size="sm" iconLeft={<Download size={13} />} disabled={!d || busy !== null} onClick={() => void exportAs(f)} data-testid={`module-export-${f}`}>{busy === f ? "Preparing…" : f.toUpperCase()}</Button>)}
        </>} />
      <div className="mt-5"><AnalyticsTabs /></div>
      <div className="xl:flex xl:gap-6">
        <ModuleSwitcher current={def.id} shared={s.shared} />
        <div className="min-w-0 flex-1">
          <ModuleFilterBar s={s} filters={def.filters} period={d?.period} />
          {r.error && (isApiError(r.error) && r.error.kind === "forbidden"
            ? <Callout tone="warning" className="mb-4" title="Not in your access">{r.error.message}</Callout>
            : d ? <Callout tone="warning" className="mb-4" title="These are the last figures that loaded">{r.error.message}</Callout>
            : <ErrorState title="Could not load these analytics" body={r.error.message} retryLabel="Try again" onRetry={() => void r.reload()} />)}
          {!d ? !r.error && <SkeletonRows rows={10} /> : (
            <div className={cn("transition-opacity", r.refreshing && "opacity-60")} aria-busy={r.refreshing}>
              <ModuleScope d={d} />
              <ModuleKpis kpis={d.kpis} />
              <div className="grid gap-4 lg:grid-cols-2">
                <ModuleCharts charts={d.charts} onDrill={drill} />
                {d.forecast && <ForecastCard f={d.forecast} />}
                {d.tables.map((t) => <ModuleTableCard key={t.id} t={t} />)}
                <ModuleRecordsCard d={d} s={s} />
              </div>
              {d.limits.length > 0 && (
                <section className="mt-4 border border-border-subtle px-5 py-4" data-testid="module-limits">
                  <h3 className="text-[13px] font-medium text-fg-primary">What these figures can&apos;t tell</h3>
                  <ul className="mt-1.5 list-disc space-y-1 pl-4 text-caption text-fg-secondary">{d.limits.map((l) => <li key={l}>{l}</li>)}</ul>
                </section>
              )}
            </div>
          )}
        </div>
      </div>
    </div>
  );
}
