"use client";

// One emergency: timeline, response (acknowledge, status, severity, first
// aid, notes), opening a medical visit, hospital referral, closure and
// cancellation. Each action is offered only when the server says so (can.*)
// and the server checks it again.

import Link from "next/link";
import { useParams } from "next/navigation";
import { useState } from "react";
import { RequirePermission } from "@/components/auth/RequireRole";
import { PageHeader } from "@/components/ui/PageHeader";
import { Panel } from "@/components/ui/Panel";
import { Button } from "@/components/ui/Button";
import { Field, Select, TextArea } from "@/components/ui/Field";
import { Input } from "@/components/ui/Input";
import { Modal } from "@/components/ui/Modal";
import { Loaded } from "@/components/documents/shared";
import { Facts, FallbackCard, MED, Options, StatusBadge, TextPrompt, WorkerCell, fmtTime, todayDhaka, useAction } from "@/components/medical/shared";
import { useResource } from "@/lib/useResource";
import { useCan } from "@/lib/auth";
import { P } from "@/lib/access";
import { ACTIVE_EMERGENCY, EMERGENCY_NEXT, SEVERITIES, label, medApi, type MedEmergencyDetail } from "@/lib/medical";
import { ReferDialog } from "@/components/medical/forms";
import { useMedicalHub } from "@/lib/useMedicalHub";

export default function EmergencyPage() {
  return (
    <RequirePermission perms={[P.MedicalEmergencyReport, P.MedicalEmergencyRespond]} what="Medical emergencies">
      <Emergency />
    </RequirePermission>
  );
}

function Emergency() {
  const { id } = useParams<{ id: string }>();
  const respond = useCan(P.MedicalEmergencyRespond);
  const res = useResource<MedEmergencyDetail>(medApi.emergencyPath(id), { pollMs: 30_000 });
  useMedicalHub((p) => p.id === id && void res.reload(), respond);
  const { busy, run } = useAction();
  const [dialog, setDialog] = useState<null | "update" | "note" | "refer" | "close" | "cancel">(null);
  const apply = (d: MedEmergencyDetail | null) => {
    if (d) {
      res.setData(d);
      setDialog(null);
    }
  };

  return (
    <div className="page" data-testid="medical-emergency">
      <Loaded res={res} rows={6}>
        {(e) => {
          const active = ACTIVE_EMERGENCY.includes(e.summary.status);
          const can = e.can.respond && active;
          return (
            <>
              <PageHeader
                eyebrow={<Link href={`${MED}/emergencies`} className="hover:underline">Medical emergencies</Link>}
                title={<span className="font-mono">{e.summary.reference}</span>}
                description={`${label(e.summary.emergencyType)} · ${e.summary.location}`}
                meta={<span className="flex gap-2"><StatusBadge code={e.summary.status} testId="em-status" />{e.summary.severity && <StatusBadge code={e.summary.severity} />}</span>}
                actions={can ? (
                  <>
                    {e.summary.status === "REPORTED" && <Button variant="primary" disabled={busy !== null} onClick={async () => apply(await run("ack", () => medApi.acknowledge(id), "Acknowledged"))} data-testid="em-ack">Acknowledge</Button>}
                    <Button onClick={() => setDialog("update")} data-testid="em-update">Update response</Button>
                    <Button variant="ghost" onClick={() => setDialog("note")}>Add note</Button>
                    {e.can.openVisit && !e.visitId && e.summary.worker && <Button variant="ghost" disabled={busy !== null} onClick={async () => apply(await run("visit", () => medApi.emergencyVisit(id), "Medical visit opened"))} data-testid="em-visit">Open medical visit</Button>}
                    {e.can.refer && !e.referralId && e.summary.worker && <Button variant="ghost" onClick={() => setDialog("refer")} data-testid="em-refer">Refer to hospital</Button>}
                    <Button variant="success" onClick={() => setDialog("close")} data-testid="em-close">Close</Button>
                    <Button variant="ghost" onClick={() => setDialog("cancel")}>Cancel (false alarm)</Button>
                  </>
                ) : undefined}
              />
              <div className="grid gap-4 lg:grid-cols-3">
                <div className="lg:col-span-2 space-y-4">
                  <Panel title="Details">
                    <Facts items={[
                      ["Person", e.summary.worker ? <WorkerCell worker={e.summary.worker} /> : e.summary.personDescription],
                      ["Line", e.summary.lineId], ["Reported", `${fmtTime(e.summary.reportedAt)} by ${e.summary.reportedByEmail}`],
                      ["Reporter phone", e.reporterPhone], ["Acknowledged", e.acknowledgedAt ? `${fmtTime(e.acknowledgedAt)}${e.summary.minutesToAcknowledge != null ? ` (${e.summary.minutesToAcknowledge} min)` : ""}` : null],
                      ["Responder", e.summary.responderEmail], ["On scene", fmtTime(e.onSceneAt)], ["First aid given", e.firstAidGiven],
                      ["Medical visit", e.visitId ? <Link className="font-mono hover:underline" href={`${MED}/visits/${e.visitId}`}>{e.visitReference}</Link> : null],
                      ["Referral", e.referralId ? <Link className="font-mono hover:underline" href={`${MED}/referrals/${e.referralId}`}>{e.referralReference}</Link> : null],
                      ["Closed", fmtTime(e.closedAt)], ["Closure note", e.closureNote]
                    ]} />
                    {e.description && <p className="mt-3 text-body whitespace-pre-line">{e.description}</p>}
                  </Panel>
                  <Panel title="Timeline" testId="em-timeline">
                    <ol className="space-y-2">
                      {e.timeline.map((t) => (
                        <li key={t.id} className="grid grid-cols-[8rem_1fr] gap-3 text-caption">
                          <span className="text-fg-tertiary tabular-nums">{fmtTime(t.at)}</span>
                          <span>
                            <span className="font-medium">{label(t.kind)}</span>
                            {t.toStatus && <> → <StatusBadge code={t.toStatus} /></>}
                            {t.note && <span className="block text-fg-secondary whitespace-pre-line">{t.note}</span>}
                            <span className="block text-fg-tertiary">{t.actorEmail}</span>
                          </span>
                        </li>
                      ))}
                    </ol>
                  </Panel>
                </div>
                <FallbackCard fallback={e.fallback} />
              </div>
              <UpdateDialog open={dialog === "update"} e={e} busy={busy !== null} onClose={() => setDialog(null)}
                onSave={async (b) => apply(await run("upd", () => medApi.updateEmergency(id, { ...b, expectedVersion: e.version }), "Emergency updated"))} />
              <TextPrompt open={dialog === "note"} title="Add a note" fieldLabel="Note" confirmLabel="Add note" busy={busy !== null} onClose={() => setDialog(null)}
                onConfirm={async (t) => apply(await run("note", () => medApi.emergencyNote(id, t), "Note added"))} />
              <TextPrompt open={dialog === "cancel"} title="Cancel this emergency" description="Only for false alarms or duplicates. It stays on record." confirmLabel="Cancel emergency" tone="danger" busy={busy !== null}
                onClose={() => setDialog(null)} onConfirm={async (t) => apply(await run("cancel", () => medApi.cancelEmergency(id, t), "Emergency cancelled"))} />
              <CloseDialog open={dialog === "close"} busy={busy !== null} needsSeverity={!e.summary.severity} onClose={() => setDialog(null)}
                onSave={async (b) => apply(await run("close", () => medApi.closeEmergency(id, { ...b, expectedVersion: e.version }), "Emergency closed"))} />
              <ReferDialog open={dialog === "refer"} factoryId={e.summary.factoryId} busy={busy !== null} onClose={() => setDialog(null)}
                onSave={async (b) => apply(await run("refer", () => medApi.emergencyRefer(id, b), "Referral created"))} />
            </>
          );
        }}
      </Loaded>
    </div>
  );
}

function UpdateDialog({ open, e, busy, onClose, onSave }: { open: boolean; e: MedEmergencyDetail; busy: boolean; onClose: () => void; onSave: (b: { status: string | null; severity: string | null; note: string | null; firstAidGiven: string | null }) => void }) {
  const [status, setStatus] = useState("");
  const [severity, setSeverity] = useState(e.summary.severity ?? "");
  const [firstAid, setFirstAid] = useState(e.firstAidGiven ?? "");
  const [note, setNote] = useState("");
  const next = EMERGENCY_NEXT[e.summary.status] ?? [];
  return (
    <Modal open={open} onClose={onClose} title="Update the response" locked={busy} testId="em-update-dialog"
      footer={<><Button variant="ghost" onClick={onClose}>Cancel</Button><Button variant="primary" disabled={busy}
        onClick={() => onSave({ status: status || null, severity: severity && severity !== e.summary.severity ? severity : null, note: note.trim() || null, firstAidGiven: firstAid.trim() && firstAid !== e.firstAidGiven ? firstAid.trim() : null })}
        data-testid="em-update-save">Save</Button></>}>
      <div className="space-y-3">
        <div className="grid gap-3 sm:grid-cols-2">
          <Field label="New status">{({ id }) => <Select id={id} value={status} onChange={(x) => setStatus(x.target.value)} data-testid="em-next-status"><Options values={next} empty="(no change)" /></Select>}</Field>
          <Field label="Severity">{({ id }) => <Select id={id} value={severity} onChange={(x) => setSeverity(x.target.value)} data-testid="em-severity"><Options values={SEVERITIES} empty="(not classified)" /></Select>}</Field>
        </div>
        <Field label="First aid given">{({ id }) => <TextArea id={id} rows={2} value={firstAid} onChange={(x) => setFirstAid(x.target.value)} maxLength={1000} />}</Field>
        <Field label="Note (optional)">{({ id }) => <TextArea id={id} rows={2} value={note} onChange={(x) => setNote(x.target.value)} maxLength={1000} />}</Field>
      </div>
    </Modal>
  );
}

function CloseDialog({ open, busy, needsSeverity, onClose, onSave }: { open: boolean; busy: boolean; needsSeverity: boolean; onClose: () => void; onSave: (b: { closureNote: string; followUpDate: string | null; followUpReason: string | null }) => void }) {
  const [note, setNote] = useState("");
  const [fu, setFu] = useState("");
  const [reason, setReason] = useState("");
  return (
    <Modal open={open} onClose={onClose} title="Close the emergency" description={needsSeverity ? "Classify the severity first (Update response)." : "Record the outcome. A follow-up date creates a follow-up for the worker."} locked={busy}
      footer={<><Button variant="ghost" onClick={onClose}>Cancel</Button><Button variant="success" disabled={busy || !note.trim()} onClick={() => onSave({ closureNote: note.trim(), followUpDate: fu || null, followUpReason: reason.trim() || null })} data-testid="em-close-save">Close emergency</Button></>}>
      <div className="space-y-3">
        <Field label="Closure note">{({ id }) => <TextArea id={id} rows={3} value={note} onChange={(x) => setNote(x.target.value)} maxLength={2000} data-testid="em-close-note" />}</Field>
        <div className="grid gap-3 sm:grid-cols-2">
          <Field label="Follow-up date (optional)">{({ id }) => <Input id={id} type="date" min={todayDhaka()} value={fu} onChange={(x) => setFu(x.target.value)} />}</Field>
          <Field label="Follow-up reason">{({ id }) => <Input id={id} value={reason} onChange={(x) => setReason(x.target.value)} maxLength={300} disabled={!fu} />}</Field>
        </div>
      </div>
    </Modal>
  );
}
