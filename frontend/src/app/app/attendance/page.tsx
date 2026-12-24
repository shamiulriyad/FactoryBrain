"use client";

// Attendance dashboard: today's (or a chosen day's) figures for the caller's
// scope, who is checked in, overdue breaks, sessions needing review, and
// quick manual punches. Every figure comes from the API; nothing is
// estimated in the browser.

import Link from "next/link";
import { useMemo, useState } from "react";
import { AlertTriangle, CalendarOff, Clock, Coffee, FlaskConical, LogIn, LogOut, RefreshCw, Timer, UserCheck, UserX, Users } from "lucide-react";
import { RequirePermission } from "@/components/auth/RequireRole";
import { PageHeader } from "@/components/ui/PageHeader";
import { Panel } from "@/components/ui/Panel";
import { StatCard } from "@/components/ui/StatCard";
import { Button } from "@/components/ui/Button";
import { Callout } from "@/components/ui/Callout";
import { FilterSelect } from "@/components/ui/Field";
import { EmptyState } from "@/components/ui/EmptyState";
import { ErrorState, SkeletonRows } from "@/components/ui/Status";
import { useMyFactories, useFactoryOrg } from "@/components/workers/shared";
import { AttendanceTabs, BreakTable, DateFilter, PunchDialog, SessionTable, useQueryState, type PunchAction } from "@/components/attendance/shared";
import { useResource } from "@/lib/useResource";
import { useCan } from "@/lib/auth";
import { errorMessage } from "@/lib/api";
import { cn } from "@/lib/cn";
import { formatDate } from "@/lib/format";
import { P, type PagedResult } from "@/lib/access";
import { SIMULATED_NOTE, type AttendanceSession, type AttendanceStatistics } from "@/lib/attendance";
import { AttendanceTrendCard } from "@/components/analytics/trends";
import { addDays } from "@/components/analytics/shared";
import { dhakaToday } from "@/lib/monitoring";

export default function AttendanceDashboardPage() {
  return (
    <RequirePermission perms={[P.AttendanceView]} what="Attendance">
      <Dashboard />
    </RequirePermission>
  );
}

function Dashboard() {
  const q = useQueryState("/app/attendance");
  const { factories } = useMyFactories();
  const factoryParam = q.get("factory");
  const factoryId = factoryParam || (factories?.length === 1 ? factories[0].id : "");
  const line = q.get("line");
  const date = q.get("date");
  const { lines } = useFactoryOrg(factoryId || null);
  const canRecord = useCan(P.AttendanceRecord);
  const [punch, setPunch] = useState<PunchAction | null>(null);

  const scope = useMemo(() => {
    const p = new URLSearchParams();
    if (factoryParam) p.set("factoryId", factoryParam);
    if (line) p.set("lineId", line);
    return p;
  }, [factoryParam, line]);

  const statsPath = useMemo(() => {
    const p = new URLSearchParams(scope);
    if (date) p.set("date", date);
    return `/api/attendance/statistics?${p}`;
  }, [scope, date]);
  const stats = useResource<AttendanceStatistics>(statsPath, { pollMs: 60_000 });
  const day = stats.data?.date ?? date;

  const sessionsPath = (extra: Record<string, string>) => {
    const p = new URLSearchParams(scope);
    for (const [k, v] of Object.entries(extra)) p.set(k, v);
    p.set("pageSize", "10");
    return `/api/attendance?${p}`;
  };
  const open = useResource<PagedResult<AttendanceSession>>(sessionsPath({ status: "Open", sort: "checkIn" }), { pollMs: 60_000 });
  const review = useResource<PagedResult<AttendanceSession>>(sessionsPath({ needsReview: "true", sort: "-date" }));

  function reloadAll() {
    void stats.reload();
    void open.reload();
    void review.reload();
  }

  const s = stats.data;
  const err = stats.error && !s ? errorMessage(stats.error) : null;
  // The API's own counts say whether the day has any attendance record at all; a holiday has its own note.
  const noRecords = !!s && !s.holiday && s.present === 0 && s.missingPunches === 0 && s.deviceEvents + s.manualEvents + s.simulatedEvents === 0;

  return (
    <div className="page" data-testid="attendance-dashboard">
      <PageHeader
        title="Attendance"
        description="Check-ins, breaks and overtime across your scope. Work dates, lateness and overtime follow each factory's time zone (Asia/Dhaka by default)."
        actions={canRecord ? (
          <div className="flex flex-wrap gap-2">
            <Button variant="primary" size="sm" iconLeft={<LogIn size={13} />} onClick={() => setPunch("check-in")} data-testid="quick-check-in">Check in</Button>
            <Button variant="secondary" size="sm" iconLeft={<LogOut size={13} />} onClick={() => setPunch("check-out")} data-testid="quick-check-out">Check out</Button>
            <Button variant="secondary" size="sm" iconLeft={<Coffee size={13} />} onClick={() => setPunch("break-start")}>Start break</Button>
            <Button variant="secondary" size="sm" onClick={() => setPunch("break-end")}>End break</Button>
          </div>
        ) : undefined}
      />
      <AttendanceTabs className="mt-4" />

      <div className="mt-4 flex flex-wrap items-center gap-3">
        {(factories?.length ?? 0) > 1 && (
          <FilterSelect label="Factory" value={factoryParam} onChange={(v) => q.set({ factory: v || null, line: null })}>
            <option value="">All factories</option>
            {factories!.map((f) => <option key={f.id} value={f.id}>{f.code} · {f.name}</option>)}
          </FilterSelect>
        )}
        {factoryId && (
          <FilterSelect label="Line" value={line} onChange={(v) => q.set({ line: v || null })}>
            <option value="">All lines</option>
            {(lines.data ?? []).map((l) => <option key={l.id} value={l.id}>{l.name}</option>)}
          </FilterSelect>
        )}
        <DateFilter label="Day" value={date} onChange={(v) => q.set({ date: v || null })} />
        <span className="text-caption text-fg-tertiary">{day ? `Showing ${formatDate(day)}` : ""}</span>
        <Button size="sm" variant="secondary" className="ml-auto" aria-label="Refresh" onClick={reloadAll}>
          <RefreshCw size={13} className={cn(stats.refreshing && "animate-spin")} />
        </Button>
      </div>

      {err && <ErrorState className="mt-4" title="Couldn't load attendance figures" body={err} retryLabel="Try again" onRetry={() => void stats.reload()} />}

      <div className="mt-4 grid gap-3 grid-cols-2 md:grid-cols-3 xl:grid-cols-6" data-testid="attendance-stats">
        <StatCard label="Scheduled" value={s?.scheduledWorkers ?? "—"} hint="Workers with a shift that day" icon={<Users size={14} />} loading={stats.loading} testId="stat-scheduled" />
        <StatCard label="Present" value={s?.present ?? "—"} tone="good" icon={<UserCheck size={14} />} loading={stats.loading} href="/app/attendance/records" testId="stat-present" />
        <StatCard label="Absent" value={s?.absent ?? "—"} hint="Scheduled, no attendance, not on leave" tone={s && s.absent > 0 ? "warn" : "neutral"} icon={<UserX size={14} />} loading={stats.loading} testId="stat-absent" />
        <StatCard label="On leave" value={s?.onLeave ?? "—"} hint="Approved leave records" icon={<CalendarOff size={14} />} loading={stats.loading} href="/app/documents/list?type=hr.leave&status=APPROVED" testId="stat-on-leave" />
        <StatCard label="Late" value={s?.late ?? "—"} tone={s && s.late > 0 ? "warn" : "neutral"} icon={<Clock size={14} />} loading={stats.loading} href={`/app/attendance/records?late=true${day ? `&from=${day}&to=${day}` : ""}`} testId="stat-late" />
        <StatCard label="Checked in now" value={s?.checkedIn ?? "—"} icon={<LogIn size={14} />} loading={stats.loading} testId="stat-checked-in" />
      </div>

      {noRecords && (
        <p className="mt-3 text-caption text-fg-secondary" role="status" data-testid="attendance-no-records">
          {s.date === dhakaToday() ? "No attendance has been recorded today." : `No attendance records for ${formatDate(s.date)}.`}
          {s.absent > 0 && " Scheduled workers without a check-in count as absent once their shift has started."}
        </p>
      )}

      {/* Follow-ups: small counts that lead to the list behind them. */}
      <div className="mt-3 flex flex-wrap items-center gap-x-6 gap-y-2 border border-border-subtle bg-surface-1 px-5 py-3 text-caption" data-testid="attendance-followups">
        {[
          { label: "Missing punches", n: s?.missingPunches, href: "/app/attendance/records?needsReview=true", testId: "stat-missing", bad: true },
          { label: "On break", n: s?.onBreak, href: "/app/attendance/breaks?active=true", testId: "stat-on-break" },
          { label: "Overdue breaks", n: s?.overdueBreaks, href: "/app/attendance/breaks?overdue=true", testId: "stat-overdue", bad: true },
          { label: "OT awaiting approval", n: s?.pendingOvertimeApprovals, href: "/app/attendance/overtime/approvals", testId: "stat-ot-pending", bad: true },
          { label: "OT completed", n: s?.completedOvertime, href: "/app/attendance/overtime", testId: "stat-ot-completed" },
          { label: "Corrections pending", n: s?.pendingCorrections, href: "/app/attendance/corrections", testId: "stat-corrections", bad: true }
        ].map((x) => (
          <Link key={x.testId} href={x.href} data-testid={x.testId} className="inline-flex items-center gap-1.5 text-fg-secondary hover:text-fg-primary">
            {x.bad && (x.n ?? 0) > 0 && <span className="h-1.5 w-1.5 rounded-full bg-[var(--risk-medium)]" aria-hidden />}
            {x.label} <span className="tabular-nums text-fg-primary">{x.n ?? "—"}</span>
          </Link>
        ))}
        {s && (
          <span className="ml-auto text-fg-tertiary" data-testid="stat-sources">
            {(s.deviceEvents + s.manualEvents + s.simulatedEvents).toLocaleString("en-US")} punches: {s.deviceEvents} reader · {s.manualEvents} manual · {s.simulatedEvents} simulated
          </span>
        )}
      </div>

      <AttendanceTrendCard className="mt-4" days="last 14 days"
        path={`/api/analytics/workforce?${new URLSearchParams({ ...Object.fromEntries(scope), from: addDays(dhakaToday(), -13), to: dhakaToday() })}`} />

      {s?.holiday && <Callout className="mt-4" tone="info" title={`Holiday: ${s.holiday}`}>Nobody is expected on a holiday, so nobody is counted absent. Anyone who works is still counted present.</Callout>}
      {s && s.simulatedEvents > 0 && <Callout className="mt-4" tone="warning" title="Simulated events in this view">{SIMULATED_NOTE}</Callout>}

      <div className="mt-6 grid gap-6 xl:grid-cols-2">
        <Panel flush title="Overdue breaks" icon={<Timer size={14} />} subtitle="Breaks running past their allowance right now">
          {stats.loading ? <div className="p-4"><SkeletonRows rows={3} /></div>
            : !s ? <p className="p-4 text-caption text-fg-tertiary">Unable to load breaks.</p>
            : s.overdueBreakList.length === 0 ? <EmptyState className="m-4" icon={<Coffee size={18} />} title="No overdue breaks" body="Breaks that run past their allowance appear here." />
            : <BreakTable rows={s.overdueBreakList} testId="overdue-breaks" />}
        </Panel>
        <Panel flush title="Checked in" icon={<LogIn size={14} />} subtitle={open.data ? `${open.data.total} open session${open.data.total === 1 ? "" : "s"}` : undefined}
          right={<Link href="/app/attendance/records?status=Open" className="text-caption hover:underline">All</Link>}>
          {open.loading ? <div className="p-4"><SkeletonRows rows={3} /></div>
            : open.error && !open.data ? <ErrorState className="m-4" title="Couldn't load" body={errorMessage(open.error)} retryLabel="Try again" onRetry={() => void open.reload()} />
            : (open.data?.items.length ?? 0) === 0 ? <EmptyState className="m-4" icon={<LogIn size={18} />} title="Nobody is checked in" body="Open sessions appear here after a check-in." />
            : <SessionTable rows={open.data!.items} testId="open-sessions" />}
        </Panel>
      </div>

      <Panel className="mt-6" flush title="Needs review" icon={<AlertTriangle size={14} />}
        subtitle="Missing check-in or check-out. No time is invented: fix these with a correction."
        right={<Link href="/app/attendance/records?needsReview=true" className="text-caption hover:underline">All</Link>}>
        {review.loading ? <div className="p-4"><SkeletonRows rows={3} /></div>
          : review.error && !review.data ? <ErrorState className="m-4" title="Couldn't load" body={errorMessage(review.error)} retryLabel="Try again" onRetry={() => void review.reload()} />
          : (review.data?.items.length ?? 0) === 0 ? <EmptyState className="m-4" icon={<UserCheck size={18} />} title="Nothing to review" body="Sessions with missing punches appear here." />
          : <SessionTable rows={review.data!.items} testId="review-sessions" />}
      </Panel>

      <PunchDialog open={punch !== null} action={punch ?? "check-in"} factoryId={factoryId || undefined} onClose={() => setPunch(null)} onDone={() => { setPunch(null); reloadAll(); }} />
    </div>
  );
}
