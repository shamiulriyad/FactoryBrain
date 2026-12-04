"use client";

// Medical visits register: walk-ins, appointments, emergencies, follow-ups and
// checkups. Registering a visit needs medical.records.manage (nurse, doctor,
// medical officer); every list and opening is audited by the API.

import Link from "next/link";
import { useState } from "react";
import { useRouter } from "next/navigation";
import { Plus } from "lucide-react";
import { RequirePermission } from "@/components/auth/RequireRole";
import { PageHeader } from "@/components/ui/PageHeader";
import { Panel } from "@/components/ui/Panel";
import { Button } from "@/components/ui/Button";
import { Field, FilterSelect, Select, TextArea } from "@/components/ui/Field";
import { Modal } from "@/components/ui/Modal";
import { DataTable } from "@/components/analytics/shared";
import { Pagination } from "@/components/access/shared";
import { DateFilter, SearchBox } from "@/components/attendance/shared";
import { Loaded } from "@/components/documents/shared";
import { MED, NoFactory, Options, PrivacyNote, StatusBadge, WorkerCell, WorkerPicker, fmtTime, useAction, useMedScope } from "@/components/medical/shared";
import { useResource } from "@/lib/useResource";
import { useCan } from "@/lib/auth";
import { P } from "@/lib/access";
import { VISIT_STATUSES, VISIT_TYPES, label, medApi, type MedPage, type MedVisitListItem, type MedWorker } from "@/lib/medical";

const BASE = `${MED}/visits`;

export default function VisitsPage() {
  return (
    <RequirePermission perms={[P.MedicalRecordsView]} what="Medical visits">
      <Visits />
    </RequirePermission>
  );
}

function Visits() {
  const s = useMedScope(BASE);
  const canRegister = useCan(P.MedicalRecordsManage);
  const [open, setOpen] = useState(false);
  const list = useResource<MedPage<MedVisitListItem>>(s.ready ? medApi.visitsPath({
    factoryId: s.factoryId, status: s.q.get("status"), q: s.q.get("q"), from: s.q.get("from"), to: s.q.get("to"), page: s.q.page, pageSize: 25
  }) : null, { pollMs: 60_000 });

  return (
    <div className="page" data-testid="medical-visits">
      <PageHeader eyebrow="Medical centre" title="Medical visits" description="Every worker who comes to the medical centre, from registration to completion."
        actions={<>{s.picker}{canRegister && <Button variant="primary" iconLeft={<Plus size={14} />} onClick={() => setOpen(true)} data-testid="visit-new">Register visit</Button>}</>}
        meta={<PrivacyNote />} />
      {s.noFactory ? <NoFactory /> : (
        <Panel flush>
          <div className="flex flex-wrap items-center gap-3 p-3 border-b border-border-subtle">
            <SearchBox value={s.q.get("q")} onChange={(v) => s.q.set({ q: v })} placeholder="Reference, worker name or code" label="Search visits" />
            <FilterSelect label="Status" value={s.q.get("status")} onChange={(v) => s.q.set({ status: v })}><Options values={VISIT_STATUSES} empty="All" /></FilterSelect>
            <DateFilter label="From" value={s.q.get("from")} onChange={(v) => s.q.set({ from: v })} />
            <DateFilter label="To" value={s.q.get("to")} onChange={(v) => s.q.set({ to: v })} />
          </div>
          <Loaded res={list}>
            {(p) => (
              <>
                <DataTable testId="visit-table" columns={["Reference", "Worker", "Type", "Arrived", "Complaint", "Triage", "Status", "Outcome", "Clinician"]} empty="No visit matches."
                  rows={p.items.map((v) => [
                    <Link key="r" className="font-mono hover:underline" href={`${BASE}/${v.id}`}>{v.reference}</Link>, <WorkerCell key="w" worker={v.worker} href={`${MED}/workers/${v.worker.id}`} />,
                    label(v.visitType), fmtTime(v.arrivedAt), <span key="c" className="line-clamp-2 max-w-[16rem]">{v.chiefComplaint}</span>, <StatusBadge key="t" code={v.triage} />,
                    <StatusBadge key="s" code={v.status} />, v.outcome ? label(v.outcome) : "—", v.clinicianEmail
                  ])} />
                <Pagination page={p.page} pageSize={p.pageSize} total={p.total} onPage={(n) => s.q.set({ page: String(n) }, false)} />
              </>
            )}
          </Loaded>
        </Panel>
      )}
      {s.ready && <NewVisit open={open} factoryId={s.factoryId} onClose={() => setOpen(false)} />}
    </div>
  );
}

function NewVisit({ open, factoryId, onClose }: { open: boolean; factoryId: string; onClose: () => void }) {
  const router = useRouter();
  const { busy, run } = useAction();
  const [worker, setWorker] = useState<MedWorker | null>(null);
  const [visitType, setType] = useState("WALK_IN");
  const [complaint, setComplaint] = useState("");
  async function save() {
    if (!worker) return;
    const v = await run("new", () => medApi.createVisit({ factoryId, workerId: worker.id, visitType, chiefComplaint: complaint.trim() }), "Visit registered");
    if (v) router.push(`${BASE}/${v.id}`);
  }
  return (
    <Modal open={open} onClose={onClose} title="Register a visit" description="Appointment and emergency visits are opened from the appointment or the emergency." locked={busy !== null} testId="visit-new-dialog"
      footer={<><Button variant="ghost" onClick={onClose}>Cancel</Button><Button variant="primary" disabled={busy !== null || !worker || !complaint.trim()} onClick={save} data-testid="visit-save">Register</Button></>}>
      <div className="space-y-3">
        <WorkerPicker factoryId={factoryId} value={worker} onChange={setWorker} testId="visit-worker" />
        <Field label="Visit type">{({ id }) => <Select id={id} value={visitType} onChange={(e) => setType(e.target.value)}><Options values={VISIT_TYPES.filter((t) => t === "WALK_IN" || t === "FOLLOW_UP" || t === "CHECKUP")} /></Select>}</Field>
        <Field label="Chief complaint">{({ id }) => <TextArea id={id} rows={3} value={complaint} onChange={(e) => setComplaint(e.target.value)} maxLength={1000} data-testid="visit-complaint" />}</Field>
      </div>
    </Modal>
  );
}
