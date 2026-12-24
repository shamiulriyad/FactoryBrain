"use client";

// The worker's own health page (Bangla first): call for emergency help,
// request a medical appointment, see their own appointments, prescriptions
// (medicines and how to take them; no diagnosis), follow-ups, complaints and
// health awareness, and give feedback. Only the worker's own records.

import { useState } from "react";
import { HeartPulse, Siren } from "lucide-react";
import { errorMessage } from "@/lib/api";
import { HistoryRange, type Range } from "@/components/history/HistoryRange";
import { RequirePermission } from "@/components/auth/RequireRole";
import { PageHeader } from "@/components/ui/PageHeader";
import { Panel } from "@/components/ui/Panel";
import { Button } from "@/components/ui/Button";
import { Callout } from "@/components/ui/Callout";
import { Field, Select, TextArea } from "@/components/ui/Field";
import { Input } from "@/components/ui/Input";
import { Modal } from "@/components/ui/Modal";
import { Loaded } from "@/components/documents/shared";
import { FallbackCard, Options, StatusBadge, fmtDay, fmtTime, todayDhaka, useAction } from "@/components/medical/shared";
import { useResource } from "@/lib/useResource";
import { P } from "@/lib/access";
import { EMERGENCY_TYPES, label, medApi, type MedSelfOverview } from "@/lib/medical";

const KIND_BN: Record<string, string> = { CONSULTATION: "ডাক্তার দেখানো", FOLLOW_UP: "ফলো-আপ", CHECKUP: "স্বাস্থ্য পরীক্ষা", ASSISTANCE: "সহায়তা" };
const COMPLAINT_BN: Record<string, string> = { SERVICE_COMPLAINT: "চিকিৎসা সেবা নিয়ে অভিযোগ", MEDICAL_ASSISTANCE: "চিকিৎসা সহায়তা", WELFARE_ASSISTANCE: "কল্যাণ সহায়তা", FEEDBACK: "মতামত" };

export default function MyHealthPage() {
  return (
    <RequirePermission perms={[P.SelfView]} what="My health">
      <MyHealth />
    </RequirePermission>
  );
}

function MyHealth() {
  const res = useResource<MedSelfOverview>(medApi.mePath());
  const [range, setRange] = useState<Range>({ from: "", to: "" });
  const chosen = Boolean(range.from || range.to);
  const past = useResource<MedSelfOverview>(chosen ? medApi.mePath(range) : null);
  const { busy, run } = useAction();
  const [dialog, setDialog] = useState<null | "emergency" | "appointment" | "complaint">(null);
  const [feedback, setFeedback] = useState<{ kind: "complaint" | "session"; id: string; title: string } | null>(null);
  const done = () => { setDialog(null); setFeedback(null); void res.reload(); if (chosen) void past.reload(); };

  return (
    <div className="page page-narrow" data-testid="my-health">
      <PageHeader eyebrow="আমার স্বাস্থ্য · My health" title="আমার স্বাস্থ্য" description="ফ্যাক্টরির মেডিকেল সেন্টার: সাহায্য চান, অ্যাপয়েন্টমেন্ট নিন, আপনার ওষুধ দেখুন। Your medical information is private."
        actions={<Button variant="danger" iconLeft={<Siren size={14} />} onClick={() => setDialog("emergency")} data-testid="me-emergency">জরুরি সাহায্য · Emergency</Button>} />
      <Loaded res={res} rows={6}>
        {(now) => {
          // Fallback numbers, follow-ups and health tips stay current; the records are those of the chosen period.
          const d = chosen && past.data ? { ...now, appointments: past.data.appointments, prescriptions: past.data.prescriptions, complaints: past.data.complaints, sessions: past.data.sessions } : now;
          return (
          <div className="space-y-4">
            {!d.worker && <Callout tone="info" title="No worker record">Your account is not linked to a worker record, so there is no medical history to show. You can still call for emergency help.</Callout>}
            <FallbackCard fallback={d.fallback} />
            {d.worker && (
              <>
                <div className="surface p-3"><HistoryRange from={range.from} to={range.to} onChange={setRange} label="সময়কাল · Period" testId="my-health-range" openLabel="সর্বশেষ · Newest" />
                  {chosen && past.error ? <p className="mt-2 text-caption text-risk-high">{errorMessage(past.error)}</p> : chosen && !past.data ? <p className="mt-2 text-caption text-fg-tertiary">লোড হচ্ছে… Loading…</p> : null}
                </div>
                <Panel title="অ্যাপয়েন্টমেন্ট · Appointments" right={<Button size="sm" variant="primary" iconLeft={<HeartPulse size={13} />} onClick={() => setDialog("appointment")} data-testid="me-appt-new">অ্যাপয়েন্টমেন্ট চাই</Button>}>
                  {d.appointments.length === 0 ? <p className="text-caption text-fg-tertiary">কোনো অ্যাপয়েন্টমেন্ট নেই। No appointment.</p> : (
                    <ul className="divide-y divide-border-subtle">
                      {d.appointments.map((a) => (
                        <li key={a.id} className="py-2 flex items-center justify-between gap-2">
                          <span>
                            <span className="font-medium">{KIND_BN[a.kind] ?? label(a.kind)}</span>
                            <span className="block text-caption text-fg-tertiary">{a.scheduledAt ? fmtTime(a.scheduledAt) : `চাওয়া তারিখ ${fmtDay(a.preferredDate)}`}{a.reason ? ` · ${a.reason}` : ""}</span>
                          </span>
                          <span className="flex items-center gap-2">
                            <StatusBadge code={a.status} />
                            {(a.status === "REQUESTED" || a.status === "SCHEDULED") && <Button size="sm" variant="ghost" disabled={busy !== null} onClick={async () => { if (await run("c", () => medApi.cancelMyAppointment(a.id), "Cancelled")) done(); }}>বাতিল</Button>}
                          </span>
                        </li>
                      ))}
                    </ul>
                  )}
                </Panel>
                <Panel title="আমার ওষুধ · My medicines">
                  {d.prescriptions.length === 0 ? <p className="text-caption text-fg-tertiary">কোনো প্রেসক্রিপশন নেই। No prescription.</p> : d.prescriptions.map((p) => (
                    <div key={p.id} className="py-2 border-b border-border-subtle last:border-0">
                      <p className="text-caption text-fg-tertiary">{p.reference} · {fmtDay(p.finalizedAt)} · <StatusBadge code={p.status} /></p>
                      <ul className="mt-1 space-y-1">
                        {p.items.map((i, k) => <li key={k} className="text-body"><span className="font-medium">{i.medicineName}</span>: {i.dose}, {i.frequency}, {i.durationDays} দিন{i.instructions ? ` · ${i.instructions}` : ""}</li>)}
                      </ul>
                    </div>
                  ))}
                </Panel>
                {d.followUps.length > 0 && (
                  <Panel title="ফলো-আপ · Follow-ups">
                    <ul className="space-y-1">{d.followUps.map((f) => <li key={f.id} className="text-body">{fmtDay(f.dueDate)}: {f.reason} <StatusBadge code={f.status} /></li>)}</ul>
                  </Panel>
                )}
                <Panel title="অভিযোগ ও সহায়তা · Complaints & help" right={<Button size="sm" onClick={() => setDialog("complaint")} data-testid="me-complaint-new">নতুন অভিযোগ / অনুরোধ</Button>}>
                  {d.complaints.length === 0 ? <p className="text-caption text-fg-tertiary">কিছু নেই। Nothing yet. (Anonymous complaints are not listed here.)</p> : (
                    <ul className="divide-y divide-border-subtle">
                      {d.complaints.map((c) => (
                        <li key={c.id} className="py-2 flex items-center justify-between gap-2">
                          <span><span className="font-medium">{c.subject}</span><span className="block text-caption text-fg-tertiary">{COMPLAINT_BN[c.kind] ?? label(c.kind)} · {fmtTime(c.createdAt)}</span></span>
                          <span className="flex items-center gap-2"><StatusBadge code={c.status} />{c.status === "RESOLVED" && <Button size="sm" variant="ghost" onClick={() => setFeedback({ kind: "complaint", id: c.id, title: c.subject })}>মতামত দিন</Button>}</span>
                        </li>
                      ))}
                    </ul>
                  )}
                </Panel>
                {d.sessions.length > 0 && (
                  <Panel title="স্বাস্থ্য সচেতনতা সেশন · Awareness sessions">
                    <ul className="divide-y divide-border-subtle">
                      {d.sessions.map((x) => (
                        <li key={x.id} className="py-2 flex items-center justify-between gap-2">
                          <span><span className="font-medium">{x.title}</span><span className="block text-caption text-fg-tertiary">{fmtDay(x.sessionDate)}{x.location ? ` · ${x.location}` : ""}</span></span>
                          {x.status === "HELD" && <Button size="sm" variant="ghost" onClick={() => setFeedback({ kind: "session", id: x.id, title: x.title })}>মতামত দিন</Button>}
                        </li>
                      ))}
                    </ul>
                  </Panel>
                )}
              </>
            )}
            {d.awareness.length > 0 && (
              <Panel title="স্বাস্থ্য পরামর্শ · Health tips">
                <div className="space-y-4">
                  {d.awareness.map((c) => (
                    <article key={c.id} lang="bn">
                      <h3 className="font-semibold">{c.titleBn}</h3>
                      <p className="mt-1 text-body whitespace-pre-line">{c.bodyBn}</p>
                    </article>
                  ))}
                </div>
              </Panel>
            )}
          </div>
          );
        }}
      </Loaded>
      <EmergencyDialog open={dialog === "emergency"} onClose={() => setDialog(null)} onDone={done} />
      <AppointmentDialog open={dialog === "appointment"} onClose={() => setDialog(null)} onDone={done} />
      <ComplaintDialog open={dialog === "complaint"} onClose={() => setDialog(null)} onDone={done} />
      <FeedbackDialog value={feedback} onClose={() => setFeedback(null)} onDone={done} />
    </div>
  );
}

function EmergencyDialog({ open, onClose, onDone }: { open: boolean; onClose: () => void; onDone: () => void }) {
  const { busy, run } = useAction();
  const [f, setF] = useState({ location: "", emergencyType: "OTHER", description: "", reporterPhone: "" });
  return (
    <Modal open={open} onClose={onClose} title="জরুরি সাহায্য · Emergency help" description="মেডিকেল টিমকে এখনই জানানো হবে। The medical team is alerted at once." locked={busy !== null} testId="me-emergency-dialog"
      footer={<><Button variant="ghost" onClick={onClose}>বাতিল</Button><Button variant="danger" disabled={busy !== null || !f.location.trim()} data-testid="me-emergency-send"
        onClick={async () => { if (await run("e", () => medApi.reportMyEmergency({ location: f.location, emergencyType: f.emergencyType, description: f.description || null, reporterPhone: f.reporterPhone || null }), "সাহায্য আসছে · Help is coming")) { setF({ location: "", emergencyType: "OTHER", description: "", reporterPhone: "" }); onDone(); } }}>সাহায্য চাই · Send</Button></>}>
      <div className="space-y-3">
        <Field label="কোথায়? · Where (floor, line)">{({ id }) => <Input id={id} value={f.location} onChange={(e) => setF({ ...f, location: e.target.value })} maxLength={200} data-testid="me-emergency-where" />}</Field>
        <Field label="কী হয়েছে? · What kind">{({ id }) => <Select id={id} value={f.emergencyType} onChange={(e) => setF({ ...f, emergencyType: e.target.value })}><Options values={EMERGENCY_TYPES} /></Select>}</Field>
        <Field label="বিস্তারিত (ঐচ্ছিক) · Details">{({ id }) => <TextArea id={id} rows={2} value={f.description} onChange={(e) => setF({ ...f, description: e.target.value })} maxLength={1000} />}</Field>
        <Field label="ফোন (ঐচ্ছিক) · Phone">{({ id }) => <Input id={id} value={f.reporterPhone} onChange={(e) => setF({ ...f, reporterPhone: e.target.value })} maxLength={30} />}</Field>
      </div>
    </Modal>
  );
}

function AppointmentDialog({ open, onClose, onDone }: { open: boolean; onClose: () => void; onDone: () => void }) {
  const { busy, run } = useAction();
  const [f, setF] = useState({ kind: "CONSULTATION", reason: "", preferredDate: todayDhaka() });
  return (
    <Modal open={open} onClose={onClose} title="অ্যাপয়েন্টমেন্ট চাই · Request an appointment" description="মেডিকেল সেন্টার সময় জানিয়ে দেবে। The medical centre will give you a time." locked={busy !== null} testId="me-appt-dialog"
      footer={<><Button variant="ghost" onClick={onClose}>বাতিল</Button><Button variant="primary" disabled={busy !== null} data-testid="me-appt-send"
        onClick={async () => { if (await run("a", () => medApi.requestAppointment({ kind: f.kind, reason: f.reason || null, preferredDate: f.preferredDate || null }), "অনুরোধ পাঠানো হয়েছে · Request sent")) onDone(); }}>পাঠান · Send</Button></>}>
      <div className="space-y-3">
        <Field label="কী জন্য · For">{({ id }) => <Select id={id} value={f.kind} onChange={(e) => setF({ ...f, kind: e.target.value })}>{Object.entries(KIND_BN).map(([k, v]) => <option key={k} value={k}>{v} · {label(k)}</option>)}</Select>}</Field>
        <Field label="কারণ (ঐচ্ছিক) · Reason">{({ id }) => <TextArea id={id} rows={2} value={f.reason} onChange={(e) => setF({ ...f, reason: e.target.value })} maxLength={500} />}</Field>
        <Field label="পছন্দের তারিখ · Preferred date">{({ id }) => <Input id={id} type="date" min={todayDhaka()} value={f.preferredDate} onChange={(e) => setF({ ...f, preferredDate: e.target.value })} />}</Field>
      </div>
    </Modal>
  );
}

function ComplaintDialog({ open, onClose, onDone }: { open: boolean; onClose: () => void; onDone: () => void }) {
  const { busy, run } = useAction();
  const [f, setF] = useState({ kind: "MEDICAL_ASSISTANCE", subject: "", description: "", anonymous: false });
  return (
    <Modal open={open} onClose={onClose} title="অভিযোগ বা অনুরোধ · Complaint or request" locked={busy !== null} testId="me-complaint-dialog"
      footer={<><Button variant="ghost" onClick={onClose}>বাতিল</Button><Button variant="primary" disabled={busy !== null || !f.subject.trim() || !f.description.trim()} data-testid="me-complaint-send"
        onClick={async () => { if (await run("c", () => medApi.myComplaint(f), "পাঠানো হয়েছে · Sent")) { setF({ kind: "MEDICAL_ASSISTANCE", subject: "", description: "", anonymous: false }); onDone(); } }}>পাঠান · Send</Button></>}>
      <div className="space-y-3">
        <Field label="ধরন · Kind">{({ id }) => <Select id={id} value={f.kind} onChange={(e) => setF({ ...f, kind: e.target.value })}>{Object.entries(COMPLAINT_BN).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select>}</Field>
        <Field label="বিষয় · Subject">{({ id }) => <Input id={id} value={f.subject} onChange={(e) => setF({ ...f, subject: e.target.value })} maxLength={200} data-testid="me-complaint-subject" />}</Field>
        <Field label="বিস্তারিত · Details">{({ id }) => <TextArea id={id} rows={4} value={f.description} onChange={(e) => setF({ ...f, description: e.target.value })} maxLength={4000} data-testid="me-complaint-details" />}</Field>
        <label className="flex items-center gap-2 text-caption"><input type="checkbox" checked={f.anonymous} onChange={(e) => setF({ ...f, anonymous: e.target.checked })} /> নাম ছাড়া পাঠান (Anonymous: your name is not stored, and you will not see replies)</label>
      </div>
    </Modal>
  );
}

function FeedbackDialog({ value, onClose, onDone }: { value: { kind: "complaint" | "session"; id: string; title: string } | null; onClose: () => void; onDone: () => void }) {
  const { busy, run } = useAction();
  const [rating, setRating] = useState("5");
  const [text, setText] = useState("");
  return (
    <Modal open={value !== null} onClose={onClose} title={`মতামত · Feedback${value ? `: ${value.title}` : ""}`} locked={busy !== null}
      footer={<><Button variant="ghost" onClick={onClose}>বাতিল</Button><Button variant="primary" disabled={busy !== null} onClick={async () => {
        if (!value) return;
        const body = { rating: Number(rating), feedback: text.trim() || null };
        const ok = value.kind === "complaint" ? await run("f", () => medApi.myComplaintFeedback(value.id, body), "ধন্যবাদ · Thank you") : await run("f", () => medApi.mySessionFeedback(value.id, body), "ধন্যবাদ · Thank you");
        if (ok) { setText(""); onDone(); }
      }}>পাঠান · Send</Button></>}>
      <div className="space-y-3">
        <Field label="রেটিং (১–৫) · Rating">{({ id }) => <Select id={id} value={rating} onChange={(e) => setRating(e.target.value)}>{[5, 4, 3, 2, 1].map((n) => <option key={n} value={n}>{n}</option>)}</Select>}</Field>
        <Field label="মন্তব্য · Comment">{({ id }) => <Input id={id} value={text} onChange={(e) => setText(e.target.value)} maxLength={500} />}</Field>
      </div>
    </Modal>
  );
}
