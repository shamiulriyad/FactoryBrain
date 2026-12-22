"use client";

// Medical centre dashboard. The server decides which sections a caller gets:
// counts for every medical role and administrators, named lists (emergencies,
// appointments, follow-ups, activity) only for clinical roles, stock for the
// pharmacy. The manual emergency card is shown whatever else fails.

import { Columns, dayLabel } from "@/components/charts/kit";
import Link from "next/link";
import { Siren } from "lucide-react";
import { RequirePermission } from "@/components/auth/RequireRole";
import { PageHeader } from "@/components/ui/PageHeader";
import { Panel } from "@/components/ui/Panel";
import { Button } from "@/components/ui/Button";
import { StatCard } from "@/components/ui/StatCard";
import { DataTable } from "@/components/analytics/shared";
import { Loaded } from "@/components/documents/shared";
import { CountBars, FallbackCard, MED, NoFactory, StatusBadge, WorkerCell, fmtDay, fmtTime, useMedScope } from "@/components/medical/shared";
import { useResource } from "@/lib/useResource";
import { useCan } from "@/lib/auth";
import { P } from "@/lib/access";
import { label, medApi, type MedDashboard } from "@/lib/medical";
import { useMedicalHub } from "@/lib/useMedicalHub";

export default function MedicalDashboardPage() {
  return (
    <RequirePermission perms={[P.MedicalView]} what="The medical centre">
      <Dashboard />
    </RequirePermission>
  );
}

function Dashboard() {
  const s = useMedScope(MED);
  const respond = useCan(P.MedicalEmergencyRespond);
  const report = useCan(P.MedicalEmergencyReport);
  const dash = useResource<MedDashboard>(s.ready ? medApi.dashboardPath(s.factoryId) : null, { pollMs: 60_000 });
  const hub = useMedicalHub(() => void dash.reload(), respond);
  const f = (href: string) => `${href}${s.factoryId ? `?factory=${s.factoryId}` : ""}`;

  return (
    <div className="page" data-testid="medical-dashboard">
      <PageHeader
        eyebrow="Medical centre"
        title="Medical dashboard"
        description="Today's work of the factory medical centre. Clinical details stay inside the medical team."
        actions={
          <>
            {s.picker}
            {report && (
              <Link href={f(`${MED}/emergencies?report=1`)}>
                <Button variant="danger" iconLeft={<Siren size={14} />} data-testid="med-report-emergency">Report emergency</Button>
              </Link>
            )}
          </>
        }
        meta={respond ? <span className="text-caption text-fg-tertiary">Live alerts: {hub.state}</span> : undefined}
      />
      {s.noFactory ? <NoFactory /> : (
        <Loaded res={dash} rows={6}>
          {(d) => (
            <div className="space-y-4">
              <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
                <StatCard label="Active emergencies" value={d.activeEmergencies} tone={d.activeEmergencies > 0 ? "bad" : "good"} hint={`${d.emergenciesThisMonth} this month`} href={f(`${MED}/emergencies`)} testId="stat-emergencies" />
                <StatCard label="Visits today" value={d.visitsToday} hint={`${d.consultationsToday} consultations · ${d.visitsThisMonth} this month`} testId="stat-visits" />
                <StatCard label="Appointments today" value={d.appointmentsToday} hint={`${d.pendingAppointments} requests waiting`} tone={d.pendingAppointments > 0 ? "warn" : "neutral"} testId="stat-appointments" />
                <StatCard label="Follow-ups due" value={d.followUpsDue} tone={d.followUpsDue > 0 ? "warn" : "neutral"} hint="Due within 3 days or overdue" testId="stat-followups" />
                <StatCard label="Low stock medicines" value={d.lowStock} tone={d.lowStock > 0 ? "warn" : "good"} hint={`${d.expiringSoon} batches expiring soon`} testId="stat-stock" />
                <StatCard label="Upcoming checkups" value={d.upcomingCheckups} hint="Campaigns planned or running" testId="stat-checkups" />
                <StatCard label="Open referrals" value={d.openReferrals} testId="stat-referrals" />
                <StatCard label="Open complaints / incidents" value={`${d.openComplaints} / ${d.openOccupational}`} hint="Healthcare complaints · occupational" testId="stat-open" />
              </div>

              <div className="grid gap-4 lg:grid-cols-3">
                <div className="lg:col-span-2 space-y-4">
                  {d.emergencies && (
                    <Panel title="Active emergencies" flush right={<Link className="text-caption hover:underline" href={f(`${MED}/emergencies`)}>All</Link>} testId="dash-emergencies">
                      <DataTable columns={["Reference", "Person", "Where", "Type", "Severity", "Status", "Reported"]} empty="No active emergency."
                        rows={d.emergencies.map((e) => [
                          <Link key={e.id} className="font-mono hover:underline" href={`${MED}/emergencies/${e.id}`}>{e.reference}</Link>,
                          e.worker ? <WorkerCell worker={e.worker} /> : e.personDescription, e.location, label(e.emergencyType),
                          <StatusBadge key="s" code={e.severity} />, <StatusBadge key="t" code={e.status} />, fmtTime(e.reportedAt)
                        ])} />
                    </Panel>
                  )}
                  {d.todaysAppointments && (
                    <Panel title="Today's appointments" flush right={<Link className="text-caption hover:underline" href={f(`${MED}/appointments`)}>Appointments</Link>} testId="dash-appointments">
                      <DataTable columns={["Time", "Worker", "Kind", "Clinician", "Status"]} empty="No appointment today."
                        rows={d.todaysAppointments.map((a) => [fmtTime(a.scheduledAt), <WorkerCell key="w" worker={a.worker} />, label(a.kind), a.clinicianEmail, <StatusBadge key="s" code={a.status} />])} />
                    </Panel>
                  )}
                  {d.dueFollowUps && (
                    <Panel title="Follow-ups due" flush testId="dash-followups">
                      <DataTable columns={["Due", "Worker", "Reason", "From", "Status"]} empty="No follow-up due."
                        rows={d.dueFollowUps.map((x) => [<span key="d" className={x.overdue ? "text-[var(--risk-high)] font-medium" : ""}>{fmtDay(x.dueDate)}</span>, <WorkerCell key="w" worker={x.worker} />, x.reason, x.sourceReference ?? label(x.sourceType), <StatusBadge key="s" code={x.status} />])} />
                    </Panel>
                  )}
                  <Panel title="Visits, last 14 days" testId="dash-visits-by-day">
                    <div className="p-4">
                      {d.visitsByDay.every((x) => x.count === 0) ? <p className="py-8 text-center text-caption text-fg-tertiary">No visits recorded.</p> : (
                        <Columns caption="Medical centre visits per day" height={150} testId="dash-visits-chart"
                          rows={d.visitsByDay.map((x) => ({ key: x.day, label: dayLabel(x.day.slice(0, 10)), value: x.count }))} />
                      )}
                    </div>
                  </Panel>
                  {d.stock && (
                    <Panel title="Medicine stock alerts" flush right={<Link className="text-caption hover:underline" href={f(`${MED}/pharmacy?tab=alerts`)}>Medicine store</Link>} testId="dash-stock">
                      <DataTable columns={["Medicine", "Alert", "Detail"]} empty="No stock alert."
                        rows={[
                          ...d.stock.lowStock.map((m) => [`${m.genericName} ${m.strength ?? ""}`, <StatusBadge key="l" code="LOW_STOCK" />, `${m.onHand} ${m.unit} on hand (minimum ${m.minimumStock})`]),
                          ...d.stock.expired.map((b) => [b.medicineName, <StatusBadge key="e" code="EXPIRED" />, `Batch ${b.batchNumber}, expired ${fmtDay(b.expiryDate)}, ${b.quantityOnHand} left`]),
                          ...d.stock.expiring.map((b) => [b.medicineName, <StatusBadge key="x" code="EXPIRING" />, `Batch ${b.batchNumber}, expires ${fmtDay(b.expiryDate)} (${b.daysToExpiry} days)`])
                        ]} />
                    </Panel>
                  )}
                </div>
                <div className="space-y-4">
                  <FallbackCard fallback={d.fallback} />
                  <Panel title="Visit outcomes this month" testId="dash-outcomes"><CountBars rows={d.visitsByOutcome} /></Panel>
                  <Panel title="Referrals by status" testId="dash-referrals"><CountBars rows={d.referralsByStatus} empty="No referral." /></Panel>
                  {d.campaigns && (
                    <Panel title="Checkup campaigns" testId="dash-campaigns">
                      {d.campaigns.length === 0 ? <p className="text-caption text-fg-tertiary">No campaign planned.</p> : (
                        <ul className="space-y-2 text-caption">
                          {d.campaigns.map((c) => (
                            <li key={c.id} className="flex items-center justify-between gap-2">
                              <Link className="hover:underline truncate" href={`${MED}/checkups/${c.id}`}>{c.title}</Link>
                              <span className="tabular-nums text-fg-tertiary">{c.measured}/{c.scheduled}</span>
                            </li>
                          ))}
                        </ul>
                      )}
                    </Panel>
                  )}
                  {d.recentActivity && (
                    <Panel title="Recent activity" testId="dash-activity">
                      <ul className="space-y-1.5 text-caption">
                        {d.recentActivity.length === 0 && <li className="text-fg-tertiary">Nothing yet.</li>}
                        {d.recentActivity.map((a, i) => (
                          <li key={i} className="flex justify-between gap-2">
                            <span className="truncate">{label(a.action.replace(/\./g, "_"))} {a.reference ? <span className="font-mono">{a.reference}</span> : null}</span>
                            <span className="text-fg-tertiary whitespace-nowrap">{fmtTime(a.at)}</span>
                          </li>
                        ))}
                      </ul>
                    </Panel>
                  )}
                </div>
              </div>
            </div>
          )}
        </Loaded>
      )}
    </div>
  );
}
