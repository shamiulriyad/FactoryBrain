"use client";

// Trend cards shared by the factory overview and the workforce page:
// attendance per day (present against scheduled) and counted output per day
// (against the plan). Real records from the analytics API; empty periods say so.

import { SkeletonRows } from "@/components/ui/Status";
import { BLUE, ChartCard, LIME, TrendLines, dayLabel } from "@/components/charts/kit";
import { useResource } from "@/lib/useResource";
import type { ProductionAnalytics, WorkforceAnalytics } from "@/lib/analytics";

const Note = ({ children }: { children: React.ReactNode }) => <p className="py-10 text-center text-caption text-fg-tertiary">{children}</p>;

/** Present against scheduled per day. `path` is the full /api/analytics/workforce request, period included. */
export function AttendanceTrendCard({ path, days, className }: { path: string | null; days: string; className?: string }) {
  const wf = useResource<WorkforceAnalytics>(path);
  const rows = wf.data?.daily ?? [];
  return (
    <ChartCard className={className} title="Attendance per day" hint={`Present against scheduled · ${days}`} testId="attendance-trend">
      {wf.error && !wf.data ? <Note>Attendance could not be loaded: {wf.error.message}</Note>
        : !wf.data ? <SkeletonRows rows={4} />
        : rows.length === 0 ? <Note>No attendance in this period.</Note>
        : (
          <TrendLines caption="Workers present and scheduled per day" height={170}
            summary={`${rows.reduce((s, x) => s + x.present, 0).toLocaleString("en-US")} worker-days present`}
            series={[{ key: "present", label: "Present", color: LIME }, { key: "scheduled", label: "Scheduled", color: BLUE }]}
            points={rows.map((x) => ({ key: x.date, label: `${dayLabel(x.date)}${x.ratePct != null ? ` · ${x.ratePct} % present` : ""}`, tick: dayLabel(x.date),
              values: { present: x.present, scheduled: x.scheduled } }))} />
        )}
    </ChartCard>
  );
}

/** Counted pieces against the plan per day. `path` is the full /api/analytics/production request, period included. */
export function OutputTrendCard({ path, days, className }: { path: string | null; days: string; className?: string }) {
  const pr = useResource<ProductionAnalytics>(path);
  const daily = pr.data?.daily ?? [];
  const counted = daily.reduce((s, x) => s + x.value, 0);
  return (
    <ChartCard className={className} title="Output per day" hint={`Counted pieces against the plan · ${days}`} testId="output-trend">
      {pr.error && !pr.data ? <Note>Output could not be loaded: {pr.error.message}</Note>
        : !pr.data ? <SkeletonRows rows={4} />
        : !daily.some((p) => p.value > 0 || (p.planned ?? 0) > 0) ? <Note>No plan and no counted output in this period.</Note>
        : (
          <>
            <TrendLines caption="Counted and planned pieces per day" height={170}
              summary={`${counted.toLocaleString("en-US")} pieces counted`}
              series={[{ key: "v", label: "Counted", color: LIME }, { key: "p", label: "Planned", color: BLUE }]}
              points={daily.map((x) => ({ key: x.key, label: x.label, tick: x.label, values: { v: x.value, p: x.planned ?? null } }))} />
            {counted === 0 && <p className="mt-3 text-caption text-fg-tertiary">No production counter has reported yet, so counted output is zero here; output entered by people is under Planning &amp; targets.</p>}
          </>
        )}
    </ChartCard>
  );
}
