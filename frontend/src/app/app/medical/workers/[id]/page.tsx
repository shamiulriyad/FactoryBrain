"use client";

// One worker's medical record: profile (blood group, allergies, conditions,
// medications, history), consents, and the history of visits, prescriptions,
// referrals, follow-ups, checkups, appointments and documents.

import Link from "next/link";
import { useParams } from "next/navigation";
import { useEffect, useState } from "react";
import { errorMessage } from "@/lib/api";
import { HistoryRange, type Range } from "@/components/history/HistoryRange";
import { RequirePermission } from "@/components/auth/RequireRole";
import { PageHeader } from "@/components/ui/PageHeader";
import { Panel } from "@/components/ui/Panel";
import { Button } from "@/components/ui/Button";
import { Badge } from "@/components/ui/Badge";
import { Field, Select, TextArea } from "@/components/ui/Field";
import { Input } from "@/components/ui/Input";
import { Modal } from "@/components/ui/Modal";
import { Tabs } from "@/components/ui/Tabs";
import { DataTable } from "@/components/analytics/shared";
import { Loaded } from "@/components/documents/shared";
import { Facts, MED, Options, PrivacyNote, StatusBadge, fmtDay, fmtTime, useAction } from "@/components/medical/shared";
import { useResource } from "@/lib/useResource";
import { useCan } from "@/lib/auth";
import { P } from "@/lib/access";
import { BLOOD_GROUPS, CONSENT_KINDS, label, medApi, type MedProfileDetail } from "@/lib/medical";

type Tab = "visits" | "prescriptions" | "appointments" | "followups" | "referrals" | "checkups" | "documents" | "consents";

export default function WorkerHealthPage() {
  return (
    <RequirePermission perms={[P.MedicalRecordsView]} what="Worker health records">
      <WorkerHealth />
    </RequirePermission>
  );
}

function WorkerHealth() {
  const { id } = useParams<{ id: string }>();
  const res = useResource<MedProfileDetail>(medApi.profilePath(id));
  // The newest records come with the profile; a chosen period is read on its own.
  const [range, setRange] = useState<Range>({ from: "", to: "" });
  const chosen = Boolean(range.from || range.to);
  const past = useResource<MedProfileDetail>(chosen ? medApi.profilePath(id, range) : null);
  const canManage = useCan(P.MedicalRecordsManage);
  const { busy, run } = useAction();
  const [edit, setEdit] = useState(false);
  const [consent, setConsent] = useState(false);
  const [tab, setTab] = useState<Tab>("visits");

  return (
    <div className="page" data-testid="medical-worker">
      <Loaded res={res} rows={8}>
        {(d) => {
          const h = chosen && past.data ? past.data : d;
          return (
          <>
            <PageHeader eyebrow={<Link href={`${MED}/workers`} className="hover:underline">Worker health records</Link>} title={d.worker.fullName}
              description={<span className="font-mono">{d.worker.workerCode}{d.worker.department ? ` · ${d.worker.department}` : ""}{d.worker.designation ? ` · ${d.worker.designation}` : ""}</span>}
              meta={<PrivacyNote />}
              actions={canManage ? <><Button variant="primary" onClick={() => setEdit(true)} data-testid="profile-edit">Edit profile</Button><Button onClick={() => setConsent(true)} data-testid="consent-new">Record consent</Button></> : undefined} />
            <div className="grid gap-4 lg:grid-cols-3">
              <Panel title="Medical profile" className="lg:col-span-2" testId="profile-panel">
                <Facts items={[
                  ["Blood group", d.profile.bloodGroup], ["Age / gender", [d.worker.age, d.worker.gender].filter(Boolean).join(" · ")],
                  ["Allergies", d.profile.allergies ? <span className="text-[var(--risk-high)] font-medium">{d.profile.allergies}</span> : null],
                  ["Chronic conditions", d.profile.chronicConditions], ["Current medications", d.profile.currentMedications], ["Disabilities", d.profile.disabilities],
                  ["Past history", d.profile.pastHistory], ["Notes", d.profile.notes], ["Last updated", d.profile.updatedAt ? `${fmtTime(d.profile.updatedAt)} by ${d.profile.updatedByEmail}` : null]
                ]} />
              </Panel>
              <Panel title="Emergency contact">
                <Facts cols={2} items={[["Name", d.emergencyContact.name], ["Relation", d.emergencyContact.relation], ["Phone", d.emergencyContact.phone]]} />
                <p className="mt-2 text-caption text-fg-tertiary">From the HR worker record.</p>
              </Panel>
            </div>
            <div className="mt-4">
              <div className="surface p-3 mb-3"><HistoryRange from={range.from} to={range.to} onChange={setRange} label="Records of" testId="worker-health-range" openLabel="Newest records" />
                {chosen && past.error ? <p className="mt-2 text-caption text-risk-high">{errorMessage(past.error)}</p> : chosen && !past.data ? <p className="mt-2 text-caption text-fg-tertiary">Loading…</p> : null}
              </div>
              <Tabs<Tab> label="History" value={tab} onChange={setTab} items={[
                { id: "visits", label: "Visits", count: h.visits.length }, { id: "prescriptions", label: "Prescriptions", count: h.prescriptions.length },
                { id: "appointments", label: "Appointments", count: h.appointments.length }, { id: "followups", label: "Follow-ups", count: h.followUps.length },
                { id: "referrals", label: "Referrals", count: h.referrals.length }, { id: "checkups", label: "Checkups", count: h.checkups.length },
                { id: "documents", label: "Documents", count: h.documents.length }, { id: "consents", label: "Consents", count: d.consents.length }
              ]} />
              <Panel flush className="mt-2">
                {tab === "visits" && <DataTable columns={["Reference", "Arrived", "Type", "Complaint", "Status", "Outcome"]} empty="No visit." rows={h.visits.map((v) => [
                  <Link key="r" className="font-mono hover:underline" href={`${MED}/visits/${v.id}`}>{v.reference}</Link>, fmtTime(v.arrivedAt), label(v.visitType), v.chiefComplaint, <StatusBadge key="s" code={v.status} />, label(v.outcome)])} />}
                {tab === "prescriptions" && <DataTable columns={["Reference", "Status", "Items", "Prescriber", "Finalised"]} empty="No prescription." rows={h.prescriptions.map((p) => [
                  <Link key="r" className="font-mono hover:underline" href={`${MED}/prescriptions/${p.id}`}>{p.reference}</Link>, <StatusBadge key="s" code={p.status} />, p.items, p.prescriberEmail, fmtTime(p.finalizedAt)])} />}
                {tab === "appointments" && <DataTable columns={["When", "Kind", "Reason", "Status"]} empty="No appointment." rows={h.appointments.map((a) => [
                  a.scheduledAt ? fmtTime(a.scheduledAt) : `Preferred ${fmtDay(a.preferredDate)}`, label(a.kind), a.reason, <StatusBadge key="s" code={a.status} />])} />}
                {tab === "followups" && <DataTable columns={["Due", "Reason", "From", "Status"]} empty="No follow-up." rows={h.followUps.map((f) => [
                  fmtDay(f.dueDate), f.reason, f.sourceReference ?? label(f.sourceType), <StatusBadge key="s" code={f.status} />])} />}
                {tab === "referrals" && <DataTable columns={["Reference", "Hospital", "Urgency", "Status", "Created"]} empty="No referral." rows={h.referrals.map((r) => [
                  <Link key="r" className="font-mono hover:underline" href={`${MED}/referrals/${r.id}`}>{r.reference}</Link>, r.hospitalName, <StatusBadge key="u" code={r.urgency} />, <StatusBadge key="s" code={r.status} />, fmtTime(r.createdAt)])} />}
                {tab === "checkups" && <DataTable columns={["Campaign", "Date", "BP", "BMI", "Result", "Status"]} empty="No checkup." rows={h.checkups.map((c) => [
                  <Link key="c" className="hover:underline" href={`${MED}/checkups/${c.campaignId}`}>{c.campaignTitle}</Link>, fmtDay(c.scheduledOn), c.systolicBp ? `${c.systolicBp}/${c.diastolicBp}` : null, c.bmi, <StatusBadge key="r" code={c.result} />, <StatusBadge key="s" code={c.status} />])} />}
                {tab === "documents" && <DataTable columns={["Document", "Type", "Status", "Created"]} empty="No document." rows={h.documents.map((x) => [
                  <Link key="d" className="hover:underline" href={`${MED}/documents/${x.id}`}>{x.title}</Link>, x.kindName, <StatusBadge key="s" code={x.status} />, fmtTime(x.createdAt)])} />}
                {tab === "consents" && <DataTable columns={["Kind", "Given", "Note", "Recorded", "Withdrawn", ""]} empty="No consent recorded." rows={d.consents.map((c) => [
                  label(c.kind), c.granted ? <Badge tone="success">Yes</Badge> : <Badge tone="danger">Refused</Badge>, c.note, `${fmtTime(c.recordedAt)} · ${c.recordedByEmail}`,
                  c.withdrawnAt ? `${fmtTime(c.withdrawnAt)} · ${c.withdrawnByEmail}` : null,
                  canManage && !c.withdrawnAt && c.granted ? <Button key="w" size="sm" variant="ghost" disabled={busy !== null} onClick={async () => { if (await run("w", () => medApi.withdrawConsent(c.id), "Consent withdrawn")) void res.reload(); }}>Withdraw</Button> : null])} />}
              </Panel>
            </div>
            <ProfileDialog open={edit} d={d} busy={busy !== null} onClose={() => setEdit(false)}
              onSave={async (b) => { const r = await run("p", () => medApi.saveProfile(d.worker.id, { ...b, expectedVersion: d.profile.version }), "Profile saved"); if (r) { res.setData(r); setEdit(false); } }} />
            <ConsentDialog open={consent} busy={busy !== null} onClose={() => setConsent(false)}
              onSave={async (b) => { if (await run("c", () => medApi.recordConsent(d.worker.id, b), "Consent recorded")) { setConsent(false); void res.reload(); } }} />
          </>
          );
        }}
      </Loaded>
    </div>
  );
}

function ProfileDialog({ open, d, busy, onClose, onSave }: { open: boolean; d: MedProfileDetail; busy: boolean; onClose: () => void; onSave: (b: Record<string, string | null>) => void }) {
  const init = () => ({
    bloodGroup: d.profile.bloodGroup ?? "", allergies: d.profile.allergies ?? "", chronicConditions: d.profile.chronicConditions ?? "", currentMedications: d.profile.currentMedications ?? "",
    pastHistory: d.profile.pastHistory ?? "", disabilities: d.profile.disabilities ?? "", notes: d.profile.notes ?? ""
  });
  const [f, setF] = useState(init);
  useEffect(() => { if (open) setF(init()); }, [open]); // eslint-disable-line react-hooks/exhaustive-deps
  const area = (k: keyof ReturnType<typeof init>, lbl: string) => (
    <Field label={lbl}>{({ id }) => <TextArea id={id} rows={2} value={f[k]} onChange={(e) => setF({ ...f, [k]: e.target.value })} maxLength={2000} data-testid={`profile-${k}`} />}</Field>
  );
  return (
    <Modal open={open} onClose={onClose} title="Edit medical profile" locked={busy} testId="profile-dialog" className="max-w-2xl"
      footer={<><Button variant="ghost" onClick={onClose}>Cancel</Button><Button variant="primary" disabled={busy} data-testid="profile-save"
        onClick={() => onSave(Object.fromEntries(Object.entries(f).map(([k, v]) => [k, v.trim() || null])))}>Save</Button></>}>
      <div className="space-y-3">
        <Field label="Blood group">{({ id }) => <Select id={id} value={f.bloodGroup} onChange={(e) => setF({ ...f, bloodGroup: e.target.value })}><Options values={BLOOD_GROUPS} empty="Unknown" /></Select>}</Field>
        {area("allergies", "Allergies")}{area("chronicConditions", "Chronic conditions")}{area("currentMedications", "Current medications")}
        {area("pastHistory", "Past medical history")}{area("disabilities", "Disabilities")}{area("notes", "Notes")}
      </div>
    </Modal>
  );
}

function ConsentDialog({ open, busy, onClose, onSave }: { open: boolean; busy: boolean; onClose: () => void; onSave: (b: { kind: string; granted: boolean; note: string | null }) => void }) {
  const [kind, setKind] = useState("TREATMENT");
  const [granted, setGranted] = useState("yes");
  const [note, setNote] = useState("");
  return (
    <Modal open={open} onClose={onClose} title="Record consent" description="What the worker agreed to (or refused), in their own words if possible." locked={busy}
      footer={<><Button variant="ghost" onClick={onClose}>Cancel</Button><Button variant="primary" disabled={busy} onClick={() => onSave({ kind, granted: granted === "yes", note: note.trim() || null })} data-testid="consent-save">Record</Button></>}>
      <div className="space-y-3">
        <Field label="Consent for">{({ id }) => <Select id={id} value={kind} onChange={(e) => setKind(e.target.value)}><Options values={CONSENT_KINDS} /></Select>}</Field>
        <Field label="Answer">{({ id }) => <Select id={id} value={granted} onChange={(e) => setGranted(e.target.value)}><option value="yes">Given</option><option value="no">Refused</option></Select>}</Field>
        <Field label="Note">{({ id }) => <Input id={id} value={note} onChange={(e) => setNote(e.target.value)} maxLength={500} />}</Field>
      </div>
    </Modal>
  );
}
