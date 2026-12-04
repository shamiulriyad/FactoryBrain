"use client";

// One medical visit: initial assessment (vitals, triage), doctor consultation
// (notes, diagnosis, plan), completion with outcome and follow-up,
// prescriptions, hospital referral, the consultation summary PDF and an
// AI-drafted summary that is a draft only (never a clinical decision).

import Link from "next/link";
import { useParams, useRouter } from "next/navigation";
import { useEffect, useState } from "react";
import { AlertTriangle, Sparkles } from "lucide-react";
import { RequirePermission } from "@/components/auth/RequireRole";
import { PageHeader } from "@/components/ui/PageHeader";
import { Panel } from "@/components/ui/Panel";
import { Button } from "@/components/ui/Button";
import { Callout } from "@/components/ui/Callout";
import { Field, Select, TextArea } from "@/components/ui/Field";
import { Input } from "@/components/ui/Input";
import { Modal } from "@/components/ui/Modal";
import { DataTable } from "@/components/analytics/shared";
import { Loaded } from "@/components/documents/shared";
import { Facts, MED, Options, PrivacyNote, StatusBadge, TextPrompt, WorkerCell, fmtDay, fmtTime, todayDhaka, useAction } from "@/components/medical/shared";
import { ItemsEditor, ReferDialog, blankItem, toItemWrites, type ItemDraft } from "@/components/medical/forms";
import { useResource } from "@/lib/useResource";
import { P } from "@/lib/access";
import { TRIAGE, VISIT_OUTCOMES, label, medApi, type MedAiDraft, type MedAiStatus, type MedVisitDetail } from "@/lib/medical";

export default function VisitPage() {
  return (
    <RequirePermission perms={[P.MedicalRecordsView]} what="Medical visits">
      <Visit />
    </RequirePermission>
  );
}

const num = (v: string) => (v.trim() === "" ? null : Number(v));

function Visit() {
  const { id } = useParams<{ id: string }>();
  const router = useRouter();
  const res = useResource<MedVisitDetail>(medApi.visitPath(id));
  const { busy, run } = useAction();
  const [dialog, setDialog] = useState<null | "assess" | "complete" | "cancel" | "rx" | "refer" | "ai">(null);
  const apply = (v: MedVisitDetail | null) => {
    if (v) {
      res.setData(v);
      setDialog(null);
    }
  };

  return (
    <div className="page" data-testid="medical-visit">
      <Loaded res={res} rows={8}>
        {(v) => {
          const open = ["REGISTERED", "ASSESSED", "IN_CONSULTATION"].includes(v.status);
          return (
            <>
              <PageHeader
                eyebrow={<Link href={`${MED}/visits`} className="hover:underline">Medical visits</Link>}
                title={<span className="font-mono">{v.reference}</span>}
                description={<>{label(v.visitType)} visit · arrived {fmtTime(v.arrivedAt)}</>}
                meta={<span className="flex items-center gap-3"><StatusBadge code={v.status} testId="visit-status" /><PrivacyNote /></span>}
                actions={
                  <>
                    {v.can.assess && <Button onClick={() => setDialog("assess")} data-testid="visit-assess">Record vitals</Button>}
                    {v.can.complete && <Button variant="success" onClick={() => setDialog("complete")} data-testid="visit-complete">Complete visit</Button>}
                    {(v.can.prescribe || v.can.draftPrescription) && open && <Button onClick={() => setDialog("rx")} data-testid="visit-rx">Prescription</Button>}
                    {v.can.refer && <Button variant="ghost" onClick={() => setDialog("refer")} data-testid="visit-refer">Refer to hospital</Button>}
                    {v.can.consult && <Button variant="ghost" iconLeft={<Sparkles size={13} />} onClick={() => setDialog("ai")}>AI summary draft</Button>}
                    {v.status === "COMPLETED" && v.can.consult && (
                      <Button variant="ghost" disabled={busy !== null} onClick={async () => {
                        const d = await run("doc", () => medApi.generate({ factoryId: v.factoryId, kind: "CONSULTATION_SUMMARY", sourceId: v.id }), "Consultation summary created");
                        if (d) router.push(`${MED}/documents/${d.document.id}`);
                      }}>Consultation summary PDF</Button>
                    )}
                    {v.can.cancel && <Button variant="ghost" onClick={() => setDialog("cancel")}>Cancel visit</Button>}
                  </>
                }
              />
              <div className="grid gap-4 lg:grid-cols-3">
                <div className="lg:col-span-2 space-y-4">
                  <Panel title="Worker">
                    <Facts items={[
                      ["Worker", <WorkerCell key="w" worker={v.worker} href={`${MED}/workers/${v.worker.id}`} />], ["Age / gender", [v.worker.age, v.worker.gender].filter(Boolean).join(" · ")],
                      ["Designation", v.worker.designation], ["Registered by", v.registeredByEmail], ["Clinician", v.clinicianEmail],
                      ["Linked", v.emergencyReference ? <Link href={`${MED}/emergencies/${v.emergencyId}`} className="font-mono hover:underline">{v.emergencyReference}</Link> : v.appointmentId ? "Appointment" : null]
                    ]} />
                    {v.allergies && (
                      <Callout tone="danger" title="Allergies" testId="visit-allergies"><AlertTriangle size={13} className="inline mr-1" aria-hidden />{v.allergies}</Callout>
                    )}
                    <div className="mt-3"><Facts cols={2} items={[["Chronic conditions", v.chronicConditions], ["Current medications", v.currentMedications]]} /></div>
                  </Panel>
                  <Panel title="Chief complaint"><p className="text-body whitespace-pre-line">{v.chiefComplaint}</p></Panel>
                  <Panel title="Assessments" flush testId="visit-assessments">
                    <DataTable columns={["Time", "Temp °C", "Pulse", "BP", "Resp.", "SpO₂", "Weight", "Pain", "Triage", "Notes", "By"]} empty="No vitals recorded yet."
                      rows={v.assessments.map((a) => [fmtTime(a.recordedAt), a.temperatureC, a.pulseBpm, a.systolicBp ? `${a.systolicBp}/${a.diastolicBp ?? "?"}` : null, a.respiratoryRate, a.spO2 != null ? `${a.spO2} %` : null,
                        a.weightKg, a.painScore, <StatusBadge key="t" code={a.triage} />, a.notes, a.recordedByEmail])} />
                  </Panel>
                  <Consultation v={v} busy={busy !== null} onSave={async (b) => apply(await run("consult", () => medApi.consult(v.id, { ...b, expectedVersion: v.version }), "Consultation saved"))} />
                  <Panel title="Prescriptions" flush>
                    <DataTable columns={["Reference", "Status", "Items", "Prescriber", "Created"]} empty="No prescription for this visit."
                      rows={v.prescriptions.map((p) => [<Link key="r" className="font-mono hover:underline" href={`${MED}/prescriptions/${p.id}`}>{p.reference}</Link>, <StatusBadge key="s" code={p.status} />, p.items, p.prescriberEmail ?? p.createdByEmail, fmtTime(p.createdAt)])} />
                  </Panel>
                </div>
                <div className="space-y-4">
                  {v.status === "COMPLETED" && <Panel title="Outcome"><Facts cols={2} items={[["Outcome", label(v.outcome)], ["Completed", fmtTime(v.completedAt)]]} /></Panel>}
                  {v.cancelReason && <Callout tone="warning" title="Cancelled">{v.cancelReason}</Callout>}
                  <Panel title="Referrals">
                    {v.referrals.length === 0 ? <p className="text-caption text-fg-tertiary">None.</p> : v.referrals.map((r) => (
                      <p key={r.id} className="text-caption"><Link className="font-mono hover:underline" href={`${MED}/referrals/${r.id}`}>{r.reference}</Link> · {r.hospitalName} · <StatusBadge code={r.status} /></p>
                    ))}
                  </Panel>
                  <Panel title="Follow-ups">
                    {v.followUps.length === 0 ? <p className="text-caption text-fg-tertiary">None.</p> : v.followUps.map((f) => (
                      <p key={f.id} className="text-caption">{fmtDay(f.dueDate)} · {f.reason} · <StatusBadge code={f.status} /></p>
                    ))}
                  </Panel>
                  <Panel title="Documents">
                    {v.documents.length === 0 ? <p className="text-caption text-fg-tertiary">None.</p> : v.documents.map((d) => (
                      <p key={d.id} className="text-caption"><Link className="hover:underline" href={`${MED}/documents/${d.id}`}>{d.title}</Link> · <StatusBadge code={d.status} /></p>
                    ))}
                  </Panel>
                </div>
              </div>
              <AssessDialog open={dialog === "assess"} busy={busy !== null} onClose={() => setDialog(null)} onSave={async (b) => apply(await run("assess", () => medApi.assess(v.id, b), "Vitals recorded"))} />
              <CompleteDialog open={dialog === "complete"} v={v} busy={busy !== null} onClose={() => setDialog(null)}
                onSave={async (b) => apply(await run("complete", () => medApi.completeVisit(v.id, { ...b, expectedVersion: v.version }), "Visit completed"))} />
              <TextPrompt open={dialog === "cancel"} title="Cancel this visit" description="For example: registered by mistake, the worker left." confirmLabel="Cancel visit" tone="danger" busy={busy !== null}
                onClose={() => setDialog(null)} onConfirm={async (t) => apply(await run("cancel", () => medApi.cancelVisit(v.id, t), "Visit cancelled"))} />
              <PrescriptionDialog open={dialog === "rx"} v={v} busy={busy !== null} onClose={() => setDialog(null)}
                onSave={async (items, notes) => {
                  const p = await run("rx", () => medApi.createPrescription({ factoryId: v.factoryId, workerId: v.worker.id, visitId: v.id, notes, items: toItemWrites(items) }), "Prescription drafted");
                  if (p) router.push(`${MED}/prescriptions/${p.id}`);
                }} />
              <ReferDialog open={dialog === "refer"} factoryId={v.factoryId} busy={busy !== null} withSummary onClose={() => setDialog(null)}
                onSave={async (b) => {
                  const r = await run("refer", () => medApi.createReferral({ factoryId: v.factoryId, workerId: v.worker.id, hospitalId: b.hospitalId, visitId: v.id, urgency: b.urgency, reason: b.reason, clinicalSummary: b.clinicalSummary }), "Referral created");
                  if (r) router.push(`${MED}/referrals/${r.summary.id}`);
                }} />
              <AiDialog open={dialog === "ai"} visitId={v.id} onClose={() => setDialog(null)} />
            </>
          );
        }}
      </Loaded>
    </div>
  );
}

function Consultation({ v, busy, onSave }: { v: MedVisitDetail; busy: boolean; onSave: (b: { clinicalNotes: string | null; diagnosis: string | null; treatmentPlan: string | null }) => void }) {
  const [f, setF] = useState({ clinicalNotes: v.clinicalNotes ?? "", diagnosis: v.diagnosis ?? "", treatmentPlan: v.treatmentPlan ?? "" });
  useEffect(() => setF({ clinicalNotes: v.clinicalNotes ?? "", diagnosis: v.diagnosis ?? "", treatmentPlan: v.treatmentPlan ?? "" }), [v.version, v.clinicalNotes, v.diagnosis, v.treatmentPlan]);
  if (!v.can.consult)
    return (
      <Panel title="Consultation">
        <Facts cols={2} items={[["Diagnosis", v.diagnosis], ["Treatment plan", v.treatmentPlan], ["Clinical notes", v.clinicalNotes]]} />
      </Panel>
    );
  return (
    <Panel title="Consultation" subtitle="Doctor / medical officer only" testId="visit-consultation"
      right={<Button size="sm" variant="primary" disabled={busy} onClick={() => onSave({ clinicalNotes: f.clinicalNotes.trim() || null, diagnosis: f.diagnosis.trim() || null, treatmentPlan: f.treatmentPlan.trim() || null })} data-testid="consult-save">Save</Button>}>
      <div className="space-y-3">
        <Field label="Clinical notes">{({ id }) => <TextArea id={id} rows={4} value={f.clinicalNotes} onChange={(e) => setF({ ...f, clinicalNotes: e.target.value })} maxLength={8000} />}</Field>
        <Field label="Diagnosis / clinical impression">{({ id }) => <TextArea id={id} rows={2} value={f.diagnosis} onChange={(e) => setF({ ...f, diagnosis: e.target.value })} maxLength={2000} data-testid="consult-diagnosis" />}</Field>
        <Field label="Treatment plan">{({ id }) => <TextArea id={id} rows={3} value={f.treatmentPlan} onChange={(e) => setF({ ...f, treatmentPlan: e.target.value })} maxLength={4000} />}</Field>
      </div>
    </Panel>
  );
}

function AssessDialog({ open, busy, onClose, onSave }: { open: boolean; busy: boolean; onClose: () => void; onSave: (b: Record<string, unknown>) => void }) {
  const blank = { temperatureC: "", pulseBpm: "", systolicBp: "", diastolicBp: "", respiratoryRate: "", spO2: "", weightKg: "", heightCm: "", painScore: "", triage: "ROUTINE", notes: "" };
  const [f, setF] = useState(blank);
  useEffect(() => { if (open) setF(blank); }, [open]); // eslint-disable-line react-hooks/exhaustive-deps
  const n = (k: keyof typeof blank, lbl: string, step = "1") => (
    <Field label={lbl}>{({ id }) => <Input id={id} type="number" step={step} value={f[k]} onChange={(e) => setF({ ...f, [k]: e.target.value })} data-testid={`vit-${k}`} />}</Field>
  );
  return (
    <Modal open={open} onClose={onClose} title="Initial assessment" description="Record what you measured; leave the rest empty." locked={busy} testId="visit-assess-dialog"
      footer={<><Button variant="ghost" onClick={onClose}>Cancel</Button><Button variant="primary" disabled={busy} data-testid="vit-save"
        onClick={() => onSave({ temperatureC: num(f.temperatureC), pulseBpm: num(f.pulseBpm), systolicBp: num(f.systolicBp), diastolicBp: num(f.diastolicBp), respiratoryRate: num(f.respiratoryRate),
          spO2: num(f.spO2), weightKg: num(f.weightKg), heightCm: num(f.heightCm), painScore: num(f.painScore), triage: f.triage, notes: f.notes.trim() || null })}>Save</Button></>}>
      <div className="grid gap-3 grid-cols-2 sm:grid-cols-3">
        {n("temperatureC", "Temperature °C", "0.1")}{n("pulseBpm", "Pulse /min")}{n("respiratoryRate", "Respiration /min")}
        {n("systolicBp", "BP systolic")}{n("diastolicBp", "BP diastolic")}{n("spO2", "SpO₂ %")}
        {n("weightKg", "Weight kg", "0.1")}{n("heightCm", "Height cm", "0.1")}{n("painScore", "Pain 0–10")}
      </div>
      <div className="mt-3 space-y-3">
        <Field label="Triage">{({ id }) => <Select id={id} value={f.triage} onChange={(e) => setF({ ...f, triage: e.target.value })}><Options values={TRIAGE} /></Select>}</Field>
        <Field label="Notes">{({ id }) => <TextArea id={id} rows={2} value={f.notes} onChange={(e) => setF({ ...f, notes: e.target.value })} maxLength={2000} />}</Field>
      </div>
    </Modal>
  );
}

function CompleteDialog({ open, v, busy, onClose, onSave }: { open: boolean; v: MedVisitDetail; busy: boolean; onClose: () => void;
  onSave: (b: { diagnosis: string | null; treatmentPlan: string | null; clinicalNotes: string | null; outcome: string; followUpDate: string | null; followUpReason: string | null }) => void }) {
  const [f, setF] = useState({ diagnosis: v.diagnosis ?? "", treatmentPlan: v.treatmentPlan ?? "", outcome: "RETURNED_TO_WORK", followUpDate: "", followUpReason: "" });
  useEffect(() => { if (open) setF((x) => ({ ...x, diagnosis: v.diagnosis ?? "", treatmentPlan: v.treatmentPlan ?? "" })); }, [open, v.diagnosis, v.treatmentPlan]);
  return (
    <Modal open={open} onClose={onClose} title="Complete the visit" locked={busy} testId="visit-complete-dialog"
      footer={<><Button variant="ghost" onClick={onClose}>Cancel</Button><Button variant="success" disabled={busy || !f.diagnosis.trim()} data-testid="complete-save"
        onClick={() => onSave({ diagnosis: f.diagnosis.trim(), treatmentPlan: f.treatmentPlan.trim() || null, clinicalNotes: null, outcome: f.outcome, followUpDate: f.followUpDate || null, followUpReason: f.followUpReason.trim() || null })}>Complete</Button></>}>
      <div className="space-y-3">
        <Field label="Diagnosis / clinical impression">{({ id }) => <TextArea id={id} rows={2} value={f.diagnosis} onChange={(e) => setF({ ...f, diagnosis: e.target.value })} maxLength={2000} data-testid="complete-diagnosis" />}</Field>
        <Field label="Treatment plan">{({ id }) => <TextArea id={id} rows={2} value={f.treatmentPlan} onChange={(e) => setF({ ...f, treatmentPlan: e.target.value })} maxLength={4000} />}</Field>
        <Field label="Outcome">{({ id }) => <Select id={id} value={f.outcome} onChange={(e) => setF({ ...f, outcome: e.target.value })} data-testid="complete-outcome"><Options values={VISIT_OUTCOMES} /></Select>}</Field>
        <div className="grid gap-3 sm:grid-cols-2">
          <Field label="Follow-up date (optional)">{({ id }) => <Input id={id} type="date" min={todayDhaka()} value={f.followUpDate} onChange={(e) => setF({ ...f, followUpDate: e.target.value })} />}</Field>
          <Field label="Follow-up reason">{({ id }) => <Input id={id} value={f.followUpReason} disabled={!f.followUpDate} onChange={(e) => setF({ ...f, followUpReason: e.target.value })} maxLength={300} />}</Field>
        </div>
        <p className="text-caption text-fg-tertiary">The outcome is a medical-centre record. It is not a fitness-for-work or employment decision.</p>
      </div>
    </Modal>
  );
}

function PrescriptionDialog({ open, v, busy, onClose, onSave }: { open: boolean; v: MedVisitDetail; busy: boolean; onClose: () => void; onSave: (items: ItemDraft[], notes: string | null) => void }) {
  const [items, setItems] = useState<ItemDraft[]>([blankItem()]);
  const [notes, setNotes] = useState("");
  useEffect(() => { if (open) { setItems([blankItem()]); setNotes(""); } }, [open]);
  return (
    <Modal open={open} onClose={onClose} title="New prescription" description={v.can.prescribe ? "Saved as a draft; finalise it on the next page." : "Saved as a draft for a prescriber to review and finalise."} locked={busy} testId="visit-rx-dialog" className="max-w-3xl"
      footer={<><Button variant="ghost" onClick={onClose}>Cancel</Button><Button variant="primary" disabled={busy} onClick={() => onSave(items, notes.trim() || null)} data-testid="rx-save">Save draft</Button></>}>
      {v.allergies && <Callout tone="danger" title="Allergies">{v.allergies}</Callout>}
      <div className="mt-3 space-y-3">
        <ItemsEditor factoryId={v.factoryId} items={items} onChange={setItems} />
        <Field label="Notes (optional)">{({ id }) => <TextArea id={id} rows={2} value={notes} onChange={(e) => setNotes(e.target.value)} maxLength={1000} />}</Field>
      </div>
    </Modal>
  );
}

function AiDialog({ open, visitId, onClose }: { open: boolean; visitId: string; onClose: () => void }) {
  const status = useResource<MedAiStatus>(open ? medApi.aiStatusPath : null);
  const { busy, run } = useAction();
  const [draft, setDraft] = useState<MedAiDraft | null>(null);
  const [lang, setLang] = useState<"en" | "bn">("en");
  useEffect(() => { if (open) setDraft(null); }, [open]);
  return (
    <Modal open={open} onClose={onClose} title="AI summary draft" description="An administrative draft of this visit's record. It does not diagnose or decide anything; check every line before using it." className="max-w-2xl"
      footer={<><Button variant="ghost" onClick={onClose}>Close</Button>
        <Button variant="primary" iconLeft={<Sparkles size={13} />} disabled={busy !== null || status.data?.configured === false} onClick={async () => setDraft(await run("ai", () => medApi.aiVisitSummary(visitId, lang)))}>Draft</Button></>}>
      {status.data?.configured === false && <Callout tone="warning" title="AI is not configured">{status.data.reason ?? "Ask an administrator to set up an AI provider."}</Callout>}
      <Field label="Language">{({ id }) => <Select id={id} value={lang} onChange={(e) => setLang(e.target.value as "en" | "bn")}><option value="en">English</option><option value="bn">বাংলা</option></Select>}</Field>
      {draft && (
        <div className="mt-3 space-y-2">
          <p className="font-semibold">{draft.title}</p>
          <p className="whitespace-pre-line text-body">{draft.body}</p>
          {draft.checkBeforeUse.length > 0 && <Callout tone="warning" title="Check before use"><ul className="list-disc pl-5">{draft.checkBeforeUse.map((c, i) => <li key={i}>{c}</li>)}</ul></Callout>}
          <p className="text-caption text-fg-tertiary">Drafted by {draft.provider} / {draft.model}. Nothing was saved.</p>
        </div>
      )}
    </Modal>
  );
}
