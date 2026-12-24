"use client";

// Healthcare complaints and welfare / medical assistance requests, including
// anonymous ones (no identity is stored for those). Handled by the welfare
// officer and the medical admin: assign, escalate, investigate, resolve.

import Link from "next/link";
import { useState } from "react";
import { useRouter } from "next/navigation";
import { Plus } from "lucide-react";
import { RequirePermission } from "@/components/auth/RequireRole";
import { PageHeader } from "@/components/ui/PageHeader";
import { Panel } from "@/components/ui/Panel";
import { Button } from "@/components/ui/Button";
import { Badge } from "@/components/ui/Badge";
import { Field, FilterSelect, Select, TextArea } from "@/components/ui/Field";
import { Input } from "@/components/ui/Input";
import { Modal } from "@/components/ui/Modal";
import { DataTable } from "@/components/analytics/shared";
import { Pagination } from "@/components/access/shared";
import { Loaded } from "@/components/documents/shared";
import { MED, NoFactory, Options, StatusBadge, WorkerCell, WorkerPicker, fmtTime, useAction, useMedScope } from "@/components/medical/shared";
import { useResource } from "@/lib/useResource";
import { P } from "@/lib/access";
import { COMPLAINT_KINDS, COMPLAINT_STATUSES, PRIORITIES, label, medApi, type MedComplaintListItem, type MedPage, type MedWorker } from "@/lib/medical";
import { HistoryRange } from "@/components/history/HistoryRange";

const BASE = `${MED}/complaints`;

export default function ComplaintsPage() {
  return (
    <RequirePermission perms={[P.MedicalComplaintsManage]} what="Healthcare complaints">
      <Complaints />
    </RequirePermission>
  );
}

function Complaints() {
  const s = useMedScope(BASE);
  const [open, setOpen] = useState(false);
  const list = useResource<MedPage<MedComplaintListItem>>(s.ready ? medApi.complaintsPath({ factoryId: s.factoryId, status: s.q.get("status"), kind: s.q.get("kind"), from: s.q.get("from"), to: s.q.get("to"), page: s.q.page, pageSize: 25 }) : null);
  return (
    <div className="page" data-testid="medical-complaints">
      <PageHeader eyebrow="Medical centre" title="Healthcare complaints" description="Complaints about the medical service, requests for medical or welfare help, and feedback."
        actions={<>{s.picker}<Button variant="primary" iconLeft={<Plus size={14} />} onClick={() => setOpen(true)} data-testid="complaint-new">Record complaint</Button></>} />
      {s.noFactory ? <NoFactory /> : (
        <Panel flush>
          <div className="flex flex-wrap gap-3 p-3 border-b border-border-subtle">
            <FilterSelect label="Status" value={s.q.get("status")} onChange={(v) => s.q.set({ status: v })}><Options values={COMPLAINT_STATUSES} empty="All" /></FilterSelect>
            <FilterSelect label="Kind" value={s.q.get("kind")} onChange={(v) => s.q.set({ kind: v })}><Options values={COMPLAINT_KINDS} empty="All" /></FilterSelect>
            <HistoryRange from={s.q.get("from")} to={s.q.get("to")} onChange={(d) => s.q.set(d)} />
          </div>
          <Loaded res={list}>
            {(p) => (
              <>
                <DataTable testId="complaint-table" columns={["Reference", "Subject", "Kind", "From", "Priority", "Status", "Assigned", "Updated"]} empty="No complaint."
                  rows={p.items.map((c) => [<Link key="r" className="font-mono hover:underline" href={`${BASE}/${c.id}`}>{c.reference}</Link>, c.subject, label(c.kind),
                    c.isAnonymous ? <Badge key="a">Anonymous</Badge> : <WorkerCell key="w" worker={c.worker} />, <StatusBadge key="p" code={c.priority} />,
                    <span key="s"><StatusBadge code={c.status} />{c.escalationLevel > 0 && <Badge tone="danger" className="ml-1">Escalated {c.escalationLevel}</Badge>}</span>, c.assignedToEmail, fmtTime(c.updatedAt)])} />
                <Pagination page={p.page} pageSize={p.pageSize} total={p.total} onPage={(n) => s.q.set({ page: String(n) }, false)} />
              </>
            )}
          </Loaded>
        </Panel>
      )}
      {s.ready && <NewComplaint open={open} factoryId={s.factoryId} onClose={() => setOpen(false)} />}
    </div>
  );
}

function NewComplaint({ open, factoryId, onClose }: { open: boolean; factoryId: string; onClose: () => void }) {
  const router = useRouter();
  const { busy, run } = useAction();
  const [worker, setWorker] = useState<MedWorker | null>(null);
  const [f, setF] = useState({ anonymous: false, kind: "SERVICE_COMPLAINT", subject: "", description: "", priority: "NORMAL" });
  return (
    <Modal open={open} onClose={onClose} title="Record a complaint or request" description="For complaints received on paper, by phone or in person." locked={busy !== null} testId="complaint-dialog"
      footer={<><Button variant="ghost" onClick={onClose}>Cancel</Button><Button variant="primary" disabled={busy !== null || !f.subject.trim() || !f.description.trim()} data-testid="complaint-save"
        onClick={async () => { const d = await run("c", () => medApi.createComplaint({ factoryId, workerId: f.anonymous ? null : worker?.id ?? null, ...f }), "Complaint recorded"); if (d) router.push(`${BASE}/${d.summary.id}`); }}>Record</Button></>}>
      <div className="space-y-3">
        <label className="flex items-center gap-2 text-caption"><input type="checkbox" checked={f.anonymous} onChange={(e) => setF({ ...f, anonymous: e.target.checked })} /> Anonymous (no name is stored)</label>
        {!f.anonymous && <WorkerPicker factoryId={factoryId} value={worker} onChange={setWorker} label="Worker (optional)" />}
        <div className="grid gap-3 sm:grid-cols-2">
          <Field label="Kind">{({ id }) => <Select id={id} value={f.kind} onChange={(e) => setF({ ...f, kind: e.target.value })}><Options values={COMPLAINT_KINDS} /></Select>}</Field>
          <Field label="Priority">{({ id }) => <Select id={id} value={f.priority} onChange={(e) => setF({ ...f, priority: e.target.value })}><Options values={PRIORITIES} /></Select>}</Field>
        </div>
        <Field label="Subject">{({ id }) => <Input id={id} value={f.subject} onChange={(e) => setF({ ...f, subject: e.target.value })} maxLength={200} data-testid="complaint-subject" />}</Field>
        <Field label="Description">{({ id }) => <TextArea id={id} rows={4} value={f.description} onChange={(e) => setF({ ...f, description: e.target.value })} maxLength={4000} data-testid="complaint-description" />}</Field>
      </div>
    </Modal>
  );
}
