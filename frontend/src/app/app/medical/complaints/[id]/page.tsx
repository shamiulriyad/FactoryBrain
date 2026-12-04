"use client";

// One complaint: assignment, escalation (up to 3 levels, notifies the
// medical admins), status changes with the resolution, notes and the
// worker's feedback after resolution.

import Link from "next/link";
import { useParams } from "next/navigation";
import { useEffect, useState } from "react";
import { RequirePermission } from "@/components/auth/RequireRole";
import { PageHeader } from "@/components/ui/PageHeader";
import { Panel } from "@/components/ui/Panel";
import { Button } from "@/components/ui/Button";
import { Badge } from "@/components/ui/Badge";
import { Field, Select, TextArea } from "@/components/ui/Field";
import { Modal } from "@/components/ui/Modal";
import { Loaded } from "@/components/documents/shared";
import { Facts, MED, Options, StatusBadge, TextPrompt, WorkerCell, fmtTime, useAction } from "@/components/medical/shared";
import { useResource } from "@/lib/useResource";
import { P } from "@/lib/access";
import { COMPLAINT_NEXT, label, medApi, type MedComplaintDetail, type MedStaff } from "@/lib/medical";

export default function ComplaintPage() {
  return (
    <RequirePermission perms={[P.MedicalComplaintsManage]} what="Healthcare complaints">
      <Complaint />
    </RequirePermission>
  );
}

function Complaint() {
  const { id } = useParams<{ id: string }>();
  const res = useResource<MedComplaintDetail>(medApi.complaintPath(id));
  const { busy, run } = useAction();
  const [dialog, setDialog] = useState<null | "assign" | "escalate" | "status" | "note">(null);
  const act = async (body: Parameters<typeof medApi.complaintAction>[1], msg: string) => {
    const c = res.data;
    if (!c) return;
    const r = await run("a", () => medApi.complaintAction(c.summary.id, { ...body, expectedVersion: c.version }), msg);
    if (r) { res.setData(r); setDialog(null); }
  };
  return (
    <div className="page" data-testid="medical-complaint">
      <Loaded res={res} rows={6}>
        {(c) => {
          const open = c.summary.status !== "CLOSED";
          return (
            <>
              <PageHeader eyebrow={<Link className="hover:underline" href={`${MED}/complaints`}>Healthcare complaints</Link>} title={c.summary.subject} description={<span className="font-mono">{c.summary.reference} · {label(c.summary.kind)}</span>}
                meta={<span className="flex gap-2"><StatusBadge code={c.summary.status} testId="complaint-status" /><StatusBadge code={c.summary.priority} />{c.summary.escalationLevel > 0 && <Badge tone="danger">Escalated {c.summary.escalationLevel}</Badge>}</span>}
                actions={open ? (
                  <>
                    <Button onClick={() => setDialog("assign")} data-testid="complaint-assign">Assign</Button>
                    <Button variant="primary" onClick={() => setDialog("status")} data-testid="complaint-status-btn">Change status</Button>
                    {c.summary.escalationLevel < 3 && <Button variant="ghost" onClick={() => setDialog("escalate")}>Escalate</Button>}
                    <Button variant="ghost" onClick={() => setDialog("note")}>Add note</Button>
                  </>
                ) : undefined} />
              <div className="grid gap-4 lg:grid-cols-3">
                <Panel title="Complaint" className="lg:col-span-2">
                  <p className="text-body whitespace-pre-line">{c.description}</p>
                  <div className="mt-3">
                    <Facts items={[["From", c.summary.isAnonymous ? "Anonymous" : <WorkerCell key="w" worker={c.summary.worker} />], ["Received via", label(c.submittedVia)], ["Received", fmtTime(c.summary.createdAt)],
                      ["Assigned to", c.summary.assignedToEmail], ["Resolution", c.resolution], ["Resolved", fmtTime(c.resolvedAt)],
                      ["Worker's rating", c.feedbackRating != null ? `${c.feedbackRating} / 5` : null], ["Worker's feedback", c.feedback], ["Closed", fmtTime(c.closedAt)]]} />
                  </div>
                </Panel>
                <Panel title="Updates" testId="complaint-updates">
                  <ol className="space-y-2 text-caption">
                    {c.updates.map((u) => (
                      <li key={u.id}><span className="text-fg-tertiary">{fmtTime(u.at)}</span> · {label(u.kind)}{u.toStatus && <> → <StatusBadge code={u.toStatus} /></>}
                        {u.note && <span className="block whitespace-pre-line">{u.note}</span>}<span className="block text-fg-tertiary">{u.actorEmail}</span></li>
                    ))}
                  </ol>
                </Panel>
              </div>
              <AssignDialog open={dialog === "assign"} factoryId={c.summary.factoryId} busy={busy !== null} onClose={() => setDialog(null)} onSave={(uid, note) => void act({ action: "ASSIGN", assigneeUserId: uid, note }, "Assigned")} />
              <StatusDialog open={dialog === "status"} c={c} busy={busy !== null} onClose={() => setDialog(null)} onSave={(status, note, resolution) => void act({ action: "STATUS", status, note, resolution }, "Status changed")} />
              <TextPrompt open={dialog === "escalate"} title="Escalate" description="Raises the priority and notifies the medical admins." fieldLabel="Why" confirmLabel="Escalate" tone="danger" busy={busy !== null}
                onClose={() => setDialog(null)} onConfirm={(t) => void act({ action: "ESCALATE", note: t }, "Escalated")} />
              <TextPrompt open={dialog === "note"} title="Add a note" fieldLabel="Note" confirmLabel="Add" busy={busy !== null} onClose={() => setDialog(null)} onConfirm={(t) => void act({ action: "NOTE", note: t }, "Note added")} />
            </>
          );
        }}
      </Loaded>
    </div>
  );
}

function AssignDialog({ open, factoryId, busy, onClose, onSave }: { open: boolean; factoryId: string; busy: boolean; onClose: () => void; onSave: (userId: string, note: string | null) => void }) {
  const staff = useResource<MedStaff[]>(open ? medApi.staffPath({ factoryId, kind: "complaints" }) : null);
  const [uid, setUid] = useState("");
  const [note, setNote] = useState("");
  return (
    <Modal open={open} onClose={onClose} title="Assign" locked={busy}
      footer={<><Button variant="ghost" onClick={onClose}>Cancel</Button><Button variant="primary" disabled={busy || !uid} onClick={() => onSave(uid, note.trim() || null)} data-testid="assign-save">Assign</Button></>}>
      <div className="space-y-3">
        <Field label="Assign to">{({ id }) => <Select id={id} value={uid} onChange={(e) => setUid(e.target.value)} data-testid="assign-user"><option value="">Choose…</option>{staff.data?.map((u) => <option key={u.userId} value={u.userId}>{u.fullName ?? u.email}</option>)}</Select>}</Field>
        <Field label="Note (optional)">{({ id }) => <TextArea id={id} rows={2} value={note} onChange={(e) => setNote(e.target.value)} maxLength={1000} />}</Field>
      </div>
    </Modal>
  );
}

function StatusDialog({ open, c, busy, onClose, onSave }: { open: boolean; c: MedComplaintDetail; busy: boolean; onClose: () => void; onSave: (status: string, note: string | null, resolution: string | null) => void }) {
  const next = COMPLAINT_NEXT[c.summary.status] ?? [];
  const [status, setStatus] = useState("");
  const [note, setNote] = useState("");
  const [resolution, setResolution] = useState(c.resolution ?? "");
  useEffect(() => { if (open) { setStatus(next[0] ?? ""); setNote(""); setResolution(c.resolution ?? ""); } }, [open]); // eslint-disable-line react-hooks/exhaustive-deps
  return (
    <Modal open={open} onClose={onClose} title="Change status" locked={busy}
      footer={<><Button variant="ghost" onClick={onClose}>Cancel</Button><Button variant="primary" disabled={busy || !status || (status === "RESOLVED" && !resolution.trim())} onClick={() => onSave(status, note.trim() || null, resolution.trim() || null)} data-testid="complaint-status-save">Save</Button></>}>
      <div className="space-y-3">
        <Field label="New status">{({ id }) => <Select id={id} value={status} onChange={(e) => setStatus(e.target.value)} data-testid="complaint-next"><Options values={next} /></Select>}</Field>
        {status === "RESOLVED" && <Field label="Resolution (what was done)">{({ id }) => <TextArea id={id} rows={3} value={resolution} onChange={(e) => setResolution(e.target.value)} maxLength={4000} data-testid="complaint-resolution" />}</Field>}
        <Field label="Note (optional)">{({ id }) => <TextArea id={id} rows={2} value={note} onChange={(e) => setNote(e.target.value)} maxLength={1000} />}</Field>
      </div>
    </Modal>
  );
}
