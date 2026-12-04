"use client";

// Anonymised medical reports for a week (Saturday–Friday), month, quarter or
// year: counts only, no names, diagnoses or prescriptions. Groups smaller
// than the suppression threshold are folded into "Other" or left out by the
// server, so nobody can be singled out.

import { useRouter } from "next/navigation";
import { FileDown } from "lucide-react";
import { RequirePermission } from "@/components/auth/RequireRole";
import { PageHeader } from "@/components/ui/PageHeader";
import { Panel } from "@/components/ui/Panel";
import { Button } from "@/components/ui/Button";
import { StatCard } from "@/components/ui/StatCard";
import { FilterSelect } from "@/components/ui/Field";
import { DateFilter } from "@/components/attendance/shared";
import { Loaded } from "@/components/documents/shared";
import { CountBars, MED, NoFactory, fmtDay, todayDhaka, useAction, useMedScope } from "@/components/medical/shared";
import { useResource } from "@/lib/useResource";
import { useCan } from "@/lib/auth";
import { P } from "@/lib/access";
import { medApi, type MedReport } from "@/lib/medical";

export default function MedicalReportsPage() {
  return (
    <RequirePermission perms={[P.MedicalReportsAggregate]} what="Medical reports">
      <Reports />
    </RequirePermission>
  );
}

function Reports() {
  const s = useMedScope(`${MED}/reports`);
  const router = useRouter();
  const canMonthly = useCan(P.MedicalDocumentsApprove, P.MedicalRecordsManage);
  const { busy, run } = useAction();
  const period = s.q.get("period") || "MONTH";
  const date = s.q.get("date") || todayDhaka();
  const res = useResource<MedReport>(s.ready ? medApi.reportPath({ factoryId: s.factoryId, period, date }) : null);
  return (
    <div className="page" data-testid="medical-reports">
      <PageHeader eyebrow="Medical centre" title="Medical reports" description="Anonymised statistics of the medical centre. No names, diagnoses or prescriptions."
        actions={
          <>
            {s.picker}
            <FilterSelect label="Period" value={period} onChange={(v) => s.q.set({ period: v })} testId="report-period">
              <option value="WEEK">Week</option><option value="MONTH">Month</option><option value="QUARTER">Quarter</option><option value="YEAR">Year</option>
            </FilterSelect>
            <DateFilter label="Containing" value={date} onChange={(v) => s.q.set({ date: v })} />
            {canMonthly && period === "MONTH" && res.data && (
              <Button iconLeft={<FileDown size={14} />} disabled={busy !== null} onClick={async () => {
                const d = await run("m", () => medApi.generate({ factoryId: s.factoryId, kind: "MONTHLY_REPORT", from: res.data!.from, to: res.data!.to }), "Monthly report created");
                if (d) router.push(`${MED}/documents/${d.document.id}`);
              }}>Monthly report PDF</Button>
            )}
          </>
        } />
      {s.noFactory ? <NoFactory /> : (
        <Loaded res={res} rows={6}>
          {(r) => (
            <div className="space-y-4" data-testid="report-body">
              <p className="text-caption text-fg-tertiary">{fmtDay(r.from)} – {fmtDay(r.to)} · groups under {r.suppressedBelow} people are not shown separately.</p>
              <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
                <StatCard label="Visits" value={r.visits} />
                <StatCard label="Emergencies" value={r.emergencies} hint={r.averageMinutesToAcknowledge != null ? `Acknowledged in ${r.averageMinutesToAcknowledge.toFixed(1)} min on average` : undefined} />
                <StatCard label="Referrals" value={r.referrals} />
                <StatCard label="Occupational incidents" value={r.occupationalIncidents} />
                <StatCard label="Appointments" value={r.appointments} />
                <StatCard label="Checkups measured" value={`${r.checkupsMeasured} / ${r.checkupsScheduled}`} hint={`${r.checkupsAbsent} absent`} />
                <StatCard label="Complaints" value={r.complaints} />
                <StatCard label="Awareness sessions" value={r.awarenessSessions} hint={`${r.awarenessAttendance} attendances`} />
              </div>
              <div className="grid gap-4 lg:grid-cols-3">
                <Panel title="Visits by type"><CountBars rows={r.visitsByType} /></Panel>
                <Panel title="Visit outcomes"><CountBars rows={r.visitsByOutcome} /></Panel>
                <Panel title="Visits by department"><CountBars rows={r.visitsByDepartment} /></Panel>
                <Panel title="Emergencies by type"><CountBars rows={r.emergenciesByType} /></Panel>
                <Panel title="Emergencies by severity"><CountBars rows={r.emergenciesBySeverity} /></Panel>
                <Panel title="Appointments by status"><CountBars rows={r.appointmentsByStatus} /></Panel>
                <Panel title="Medicine use" subtitle={`${r.lowStockItems} low-stock items · ${r.expiredBatches} expired batches`}><CountBars rows={r.medicineUse} /></Panel>
                <Panel title="Checkup results"><CountBars rows={r.checkupResults} /></Panel>
                <Panel title="Referrals by urgency"><CountBars rows={r.referralsByUrgency} /></Panel>
                <Panel title="Occupational by kind"><CountBars rows={r.occupationalByKind} /></Panel>
                <Panel title="Occupational by department"><CountBars rows={r.occupationalByDepartment} /></Panel>
                <Panel title="Complaints by kind"><CountBars rows={r.complaintsByKind} /></Panel>
              </div>
            </div>
          )}
        </Loaded>
      )}
    </div>
  );
}
