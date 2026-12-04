"use client";

// One referral: arrangement (transport, escort, hospital appointment), the
// hospital visit and findings, outcome, follow-up, attachments (discharge
// papers, test reports) and the printable referral form.

import Link from "next/link";
import { useParams, useRouter } from "next/navigation";
import { useEffect, useState } from "react";
import { Upload } from "lucide-react";
import { RequirePermission } from "@/components/auth/RequireRole";
import { PageHeader } from "@/components/ui/PageHeader";
import { Panel } from "@/components/ui/Panel";
import { Button } from "@/components/ui/Button";
import { Field, Select, TextArea } from "@/components/ui/Field";
import { Input } from "@/components/ui/Input";
import { Modal } from "@/components/ui/Modal";
import { Loaded } from "@/components/documents/shared";
import { Facts, MED, Options, PrivacyNote, StatusBadge, TextPrompt, WorkerCell, dhakaIso, fmtDay, fmtTime, todayDhaka, useAction } from "@/components/medical/shared";
import { useResource } from "@/lib/useResource";
import { P } from "@/lib/access";
import { useCan } from "@/lib/auth";
import { REFERRAL_NEXT, medApi, type MedReferralDetail } from "@/lib/medical";

export default function ReferralPage() {
  return (
    <RequirePermission perms={[P.MedicalReferralsManage, P.MedicalRecordsView]} what="Hospital referrals">
      <Referral />
    </RequirePermission>
  );
}

function Referral() {
  const { id } = useParams<{ id: string }>();
  const router = useRouter();
  const res = useResource<MedReferralDetail>(medApi.referralPath(id));
  const canUpload = useCan(P.MedicalRecordsManage, P.MedicalReferralsManage);
  const { busy, run } = useAction();
  const [dialog, setDialog] = useState<null | "update" | "cancel" | "upload">(null);
  const apply = (r: MedReferralDetail | null) => { if (r) { res.setData(r); setDialog(null); } };
  return (
    <div className="page" data-testid="medical-referral">
      <Loaded res={res} rows={6}>
        {(r) => {
          const open = r.summary.status !== "CLOSED" && r.summary.status !== "CANCELLED";
          return (
            <>
              <PageHeader eyebrow={<Link className="hover:underline" href={`${MED}/referrals`}>Hospital referrals</Link>} title={<span className="font-mono">{r.summary.reference}</span>}
                description={`${r.summary.hospitalName} · ${r.summary.urgency.toLowerCase()}`}
                meta={<span className="flex items-center gap-3"><StatusBadge code={r.summary.status} testId="referral-status" /><PrivacyNote /></span>}
                actions={
                  <>
                    {r.can.coordinate && open && <Button variant="primary" onClick={() => setDialog("update")} data-testid="referral-update">Update</Button>}
                    {canUpload && <Button iconLeft={<Upload size={13} />} onClick={() => setDialog("upload")}>Attach file</Button>}
                    <Button variant="ghost" disabled={busy !== null} onClick={async () => { const d = await run("doc", () => medApi.generate({ factoryId: r.summary.factoryId, kind: "REFERRAL_FORM", sourceId: r.summary.id }), "Referral form created"); if (d) router.push(`${MED}/documents/${d.document.id}`); }}>Referral form PDF</Button>
                    {r.can.cancel && open && <Button variant="ghost" onClick={() => setDialog("cancel")}>Cancel</Button>}
                  </>
                } />
              <div className="grid gap-4 lg:grid-cols-3">
                <Panel title="Referral" className="lg:col-span-2">
                  <Facts items={[
                    ["Worker", <WorkerCell key="w" worker={r.summary.worker} />], ["Referred", `${fmtTime(r.summary.createdAt)} · ${r.summary.referredByEmail}`], ["Coordinator", r.coordinatorEmail],
                    ["Reason", r.reason], ["Clinical summary", r.clinicalSummary], ["Transport", r.transport], ["Escort", r.escort],
                    ["Hospital appointment", fmtTime(r.summary.appointmentAt)], ["Hospital visit", fmtDay(r.hospitalVisitDate)], ["Findings", r.hospitalFindings], ["Outcome", r.outcome],
                    ["Visit", r.visitId ? <Link className="font-mono hover:underline" href={`${MED}/visits/${r.visitId}`}>{r.visitReference}</Link> : null],
                    ["Emergency", r.emergencyId ? <Link className="font-mono hover:underline" href={`${MED}/emergencies/${r.emergencyId}`}>{r.emergencyReference}</Link> : null],
                    ["Closed", fmtTime(r.closedAt)], ["Cancelled", r.cancelReason]
                  ]} />
                </Panel>
                <div className="space-y-4">
                  {r.hospital && (
                    <Panel title="Hospital">
                      <Facts cols={2} items={[["Name", r.hospital.name], ["Phone", r.hospital.phone], ["Emergency", r.hospital.emergencyPhone], ["Address", r.hospital.address]]} />
                    </Panel>
                  )}
                  <Panel title="Documents">
                    {r.documents.length === 0 ? <p className="text-caption text-fg-tertiary">None yet.</p> : r.documents.map((d) => (
                      <p key={d.id} className="text-caption"><Link className="hover:underline" href={`${MED}/documents/${d.id}`}>{d.title}</Link> · <StatusBadge code={d.status} /></p>
                    ))}
                  </Panel>
                </div>
              </div>
              <UpdateDialog open={dialog === "update"} r={r} busy={busy !== null} onClose={() => setDialog(null)}
                onSave={async (b) => apply(await run("u", () => medApi.updateReferral(r.summary.id, { ...b, expectedVersion: r.version }), "Referral updated"))} />
              <TextPrompt open={dialog === "cancel"} title="Cancel the referral" confirmLabel="Cancel referral" tone="danger" busy={busy !== null} onClose={() => setDialog(null)}
                onConfirm={async (t) => apply(await run("c", () => medApi.cancelReferral(r.summary.id, t), "Referral cancelled"))} />
              <UploadDialog open={dialog === "upload"} onClose={() => setDialog(null)} onUpload={async (file, title) => {
                if (await run("up", () => medApi.upload({ factoryId: r.summary.factoryId, workerId: r.summary.worker.id, sourceType: "REFERRAL", sourceId: r.summary.id, title, file }), "File attached")) { setDialog(null); void res.reload(); }
              }} busy={busy !== null} />
            </>
          );
        }}
      </Loaded>
    </div>
  );
}

function UpdateDialog({ open, r, busy, onClose, onSave }: { open: boolean; r: MedReferralDetail; busy: boolean; onClose: () => void; onSave: (b: Record<string, string | null>) => void }) {
  const init = () => ({ status: "", transport: r.transport ?? "", escort: r.escort ?? "", appointmentAt: "", hospitalVisitDate: r.hospitalVisitDate ?? "", hospitalFindings: r.hospitalFindings ?? "", outcome: r.outcome ?? "", followUpDate: "", followUpReason: "" });
  const [f, setF] = useState(init);
  useEffect(() => { if (open) setF(init()); }, [open]); // eslint-disable-line react-hooks/exhaustive-deps
  const next = REFERRAL_NEXT[r.summary.status] ?? [];
  const area = (k: "hospitalFindings" | "outcome", lbl: string) => <Field label={lbl}>{({ id }) => <TextArea id={id} rows={2} value={f[k]} onChange={(e) => setF({ ...f, [k]: e.target.value })} maxLength={4000} data-testid={`ref-${k}`} />}</Field>;
  return (
    <Modal open={open} onClose={onClose} title="Update referral" locked={busy} testId="referral-update-dialog" className="max-w-2xl"
      footer={<><Button variant="ghost" onClick={onClose}>Cancel</Button><Button variant="primary" disabled={busy} data-testid="ref-save"
        onClick={() => onSave({ status: f.status || null, transport: f.transport || null, escort: f.escort || null, appointmentAt: dhakaIso(f.appointmentAt), hospitalVisitDate: f.hospitalVisitDate || null,
          hospitalFindings: f.hospitalFindings || null, outcome: f.outcome || null, followUpDate: f.followUpDate || null, followUpReason: f.followUpReason || null })}>Save</Button></>}>
      <div className="grid gap-3 sm:grid-cols-2">
        <Field label="Move to">{({ id }) => <Select id={id} value={f.status} onChange={(e) => setF({ ...f, status: e.target.value })} data-testid="ref-status"><Options values={next} empty="(no change)" /></Select>}</Field>
        <Field label="Hospital appointment (Dhaka)">{({ id }) => <Input id={id} type="datetime-local" value={f.appointmentAt} onChange={(e) => setF({ ...f, appointmentAt: e.target.value })} />}</Field>
        <Field label="Transport">{({ id }) => <Input id={id} value={f.transport} onChange={(e) => setF({ ...f, transport: e.target.value })} maxLength={200} />}</Field>
        <Field label="Escort">{({ id }) => <Input id={id} value={f.escort} onChange={(e) => setF({ ...f, escort: e.target.value })} maxLength={200} />}</Field>
        <Field label="Hospital visit date">{({ id }) => <Input id={id} type="date" max={todayDhaka()} value={f.hospitalVisitDate} onChange={(e) => setF({ ...f, hospitalVisitDate: e.target.value })} />}</Field>
      </div>
      <div className="mt-3 space-y-3">
        {area("hospitalFindings", "Hospital findings")}{area("outcome", "Outcome (required to close)")}
        <div className="grid gap-3 sm:grid-cols-2">
          <Field label="Follow-up date">{({ id }) => <Input id={id} type="date" min={todayDhaka()} value={f.followUpDate} onChange={(e) => setF({ ...f, followUpDate: e.target.value })} />}</Field>
          <Field label="Follow-up reason">{({ id }) => <Input id={id} value={f.followUpReason} disabled={!f.followUpDate} onChange={(e) => setF({ ...f, followUpReason: e.target.value })} maxLength={300} />}</Field>
        </div>
      </div>
    </Modal>
  );
}

function UploadDialog({ open, busy, onClose, onUpload }: { open: boolean; busy: boolean; onClose: () => void; onUpload: (file: File, title: string | null) => void }) {
  const [file, setFile] = useState<File | null>(null);
  const [title, setTitle] = useState("");
  useEffect(() => { if (open) { setFile(null); setTitle(""); } }, [open]);
  return (
    <Modal open={open} onClose={onClose} title="Attach a file" description="PDF, JPG, PNG or WebP up to 15 MB. Stored privately; every opening is logged." locked={busy}
      footer={<><Button variant="ghost" onClick={onClose}>Cancel</Button><Button variant="primary" disabled={busy || !file} onClick={() => file && onUpload(file, title.trim() || null)}>Upload</Button></>}>
      <div className="space-y-3">
        <Field label="File">{({ id }) => <input id={id} type="file" accept=".pdf,.jpg,.jpeg,.png,.webp,application/pdf,image/*" onChange={(e) => setFile(e.target.files?.[0] ?? null)} />}</Field>
        <Field label="Title (optional)">{({ id }) => <Input id={id} value={title} onChange={(e) => setTitle(e.target.value)} maxLength={200} placeholder="Discharge summary" />}</Field>
      </div>
    </Modal>
  );
}
