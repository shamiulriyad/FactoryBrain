"use client";

// One occupational incident: investigation (status, root cause), corrective
// actions with owners and due dates, attachments and the accident report.

import Link from "next/link";
import { useParams, useRouter } from "next/navigation";
import { useEffect, useState } from "react";
import { Plus } from "lucide-react";
import { RequirePermission } from "@/components/auth/RequireRole";
import { PageHeader } from "@/components/ui/PageHeader";
import { Panel } from "@/components/ui/Panel";
import { Button } from "@/components/ui/Button";
import { Field, Select, TextArea } from "@/components/ui/Field";
import { Input } from "@/components/ui/Input";
import { Modal } from "@/components/ui/Modal";
import { DataTable } from "@/components/analytics/shared";
import { Loaded } from "@/components/documents/shared";
import { Facts, MED, Options, StatusBadge, WorkerCell, fmtDay, fmtTime, todayDhaka, useAction } from "@/components/medical/shared";
import { useResource } from "@/lib/useResource";
import { P } from "@/lib/access";
import { OCCUPATIONAL_NEXT, OCCUPATIONAL_SEVERITIES, label, medApi, type MedOccupationalDetail } from "@/lib/medical";

export default function IncidentPage() {
  return (
    <RequirePermission perms={[P.MedicalOccupationalManage]} what="Occupational incidents">
      <Incident />
    </RequirePermission>
  );
}

function Incident() {
  const { id } = useParams<{ id: string }>();
  const router = useRouter();
  const res = useResource<MedOccupationalDetail>(medApi.incidentPath(id));
  const { busy, run } = useAction();
  const [edit, setEdit] = useState(false);
  const [action, setAction] = useState(false);
  return (
    <div className="page" data-testid="medical-incident">
      <Loaded res={res} rows={6}>
        {(o) => (
          <>
            <PageHeader eyebrow={<Link className="hover:underline" href={`${MED}/occupational`}>Occupational health</Link>} title={<span className="font-mono">{o.summary.reference}</span>}
              description={`${label(o.summary.kind)} · ${fmtTime(o.summary.occurredAt)}`}
              meta={<span className="flex gap-2"><StatusBadge code={o.summary.status} testId="incident-status" /><StatusBadge code={o.summary.severity} /></span>}
              actions={
                <>
                  <Button variant="primary" onClick={() => setEdit(true)} data-testid="incident-edit">Investigate / update</Button>
                  {o.summary.status !== "CLOSED" && <Button iconLeft={<Plus size={13} />} onClick={() => setAction(true)} data-testid="action-new">Corrective action</Button>}
                  <Button variant="ghost" disabled={busy !== null} onClick={async () => { const d = await run("doc", () => medApi.generate({ factoryId: o.summary.factoryId, kind: "ACCIDENT_REPORT", sourceId: o.summary.id }), "Accident report created"); if (d) router.push(`${MED}/documents/${d.document.id}`); }}>Accident report PDF</Button>
                </>
              } />
            <div className="grid gap-4 lg:grid-cols-3">
              <Panel title="What happened" className="lg:col-span-2">
                <p className="text-body whitespace-pre-line">{o.description}</p>
                <div className="mt-3">
                  <Facts items={[
                    ["Worker", o.summary.worker ? <WorkerCell key="w" worker={o.summary.worker} /> : null], ["Where", o.summary.location], ["Line", o.summary.lineId], ["Department", o.summary.department],
                    ["Body part", o.bodyPart], ["Exposure", o.exposureLevel != null ? `${o.exposureLevel} ${o.exposureUnit ?? ""}` : null], ["Days lost", o.summary.lostDays], ["Root cause", o.rootCause],
                    ["Reported by", o.reportedByEmail], ["Closed", fmtTime(o.closedAt)],
                    ["Emergency", o.emergencyId ? <Link className="font-mono hover:underline" href={`${MED}/emergencies/${o.emergencyId}`}>{o.emergencyReference}</Link> : null],
                    ["Visit", o.visitReference ?? null]
                  ]} />
                </div>
              </Panel>
              <Panel title="Documents">
                {o.documents.length === 0 ? <p className="text-caption text-fg-tertiary">None yet.</p> : o.documents.map((d) => (
                  <p key={d.id} className="text-caption"><Link className="hover:underline" href={`${MED}/documents/${d.id}`}>{d.title}</Link> · <StatusBadge code={d.status} /></p>
                ))}
              </Panel>
            </div>
            <Panel title="Corrective actions" flush className="mt-4">
              <DataTable testId="action-table" columns={["Action", "Owner", "Due", "Status", "Done", ""]} empty="No corrective action yet."
                rows={o.actions.map((a) => [a.action, a.owner, <span key="d" className={a.overdue ? "text-[var(--risk-high)] font-medium" : ""}>{fmtDay(a.dueDate)}</span>, <StatusBadge key="s" code={a.status} />,
                  a.doneAt ? `${fmtTime(a.doneAt)} · ${a.doneByEmail}` : null,
                  a.status !== "DONE" ? <Button key="b" size="sm" variant="success" disabled={busy !== null} onClick={async () => { const r = await run("done", () => medApi.actionDone(a.id), "Action done"); if (r) res.setData(r); }}>Done</Button> : null])} />
            </Panel>
            <EditDialog open={edit} o={o} busy={busy !== null} onClose={() => setEdit(false)}
              onSave={async (b) => { const r = await run("e", () => medApi.saveIncident(o.summary.id, { ...b, expectedVersion: o.version }), "Incident updated"); if (r) { res.setData(r); setEdit(false); } }} />
            <ActionDialog open={action} busy={busy !== null} onClose={() => setAction(false)}
              onSave={async (b) => { const r = await run("a", () => medApi.addAction(o.summary.id, b), "Corrective action added"); if (r) { res.setData(r); setAction(false); } }} />
          </>
        )}
      </Loaded>
    </div>
  );
}

function EditDialog({ open, o, busy, onClose, onSave }: { open: boolean; o: MedOccupationalDetail; busy: boolean; onClose: () => void; onSave: (b: Record<string, unknown>) => void }) {
  const init = () => ({ status: "", severity: o.summary.severity, rootCause: o.rootCause ?? "", lostDays: o.summary.lostDays != null ? String(o.summary.lostDays) : "" });
  const [f, setF] = useState(init);
  useEffect(() => { if (open) setF(init()); }, [open]); // eslint-disable-line react-hooks/exhaustive-deps
  return (
    <Modal open={open} onClose={onClose} title="Investigate / update" description="Closing needs the root cause (except near misses) and no open corrective action." locked={busy} testId="incident-edit-dialog"
      footer={<><Button variant="ghost" onClick={onClose}>Cancel</Button><Button variant="primary" disabled={busy} data-testid="incident-edit-save"
        onClick={() => onSave({ status: f.status || null, severity: f.severity, rootCause: f.rootCause.trim() || null, lostDays: f.lostDays ? Number(f.lostDays) : null })}>Save</Button></>}>
      <div className="grid gap-3 sm:grid-cols-2">
        <Field label="Move to">{({ id }) => <Select id={id} value={f.status} onChange={(e) => setF({ ...f, status: e.target.value })} data-testid="incident-status-select"><Options values={OCCUPATIONAL_NEXT[o.summary.status] ?? []} empty="(no change)" /></Select>}</Field>
        <Field label="Severity">{({ id }) => <Select id={id} value={f.severity} onChange={(e) => setF({ ...f, severity: e.target.value })}><Options values={OCCUPATIONAL_SEVERITIES} /></Select>}</Field>
        <Field label="Days lost">{({ id }) => <Input id={id} type="number" min={0} max={365} value={f.lostDays} onChange={(e) => setF({ ...f, lostDays: e.target.value })} />}</Field>
      </div>
      <Field label="Root cause" className="mt-3">{({ id }) => <TextArea id={id} rows={3} value={f.rootCause} onChange={(e) => setF({ ...f, rootCause: e.target.value })} maxLength={4000} data-testid="incident-root-cause" />}</Field>
    </Modal>
  );
}

function ActionDialog({ open, busy, onClose, onSave }: { open: boolean; busy: boolean; onClose: () => void; onSave: (b: { action: string; owner: string | null; dueDate: string | null }) => void }) {
  const [f, setF] = useState({ action: "", owner: "", dueDate: "" });
  useEffect(() => { if (open) setF({ action: "", owner: "", dueDate: "" }); }, [open]);
  return (
    <Modal open={open} onClose={onClose} title="Corrective action" locked={busy}
      footer={<><Button variant="ghost" onClick={onClose}>Cancel</Button><Button variant="primary" disabled={busy || !f.action.trim()} onClick={() => onSave({ action: f.action.trim(), owner: f.owner || null, dueDate: f.dueDate || null })} data-testid="action-save">Add</Button></>}>
      <div className="space-y-3">
        <Field label="Action">{({ id }) => <TextArea id={id} rows={2} value={f.action} onChange={(e) => setF({ ...f, action: e.target.value })} maxLength={1000} data-testid="action-text" />}</Field>
        <div className="grid gap-3 sm:grid-cols-2">
          <Field label="Owner">{({ id }) => <Input id={id} value={f.owner} onChange={(e) => setF({ ...f, owner: e.target.value })} maxLength={160} />}</Field>
          <Field label="Due">{({ id }) => <Input id={id} type="date" min={todayDhaka()} value={f.dueDate} onChange={(e) => setF({ ...f, dueDate: e.target.value })} />}</Field>
        </div>
      </div>
    </Modal>
  );
}
