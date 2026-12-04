"use client";

// One awareness session: mark it held or cancelled, record attendance by
// department or worker, feedback per participant, and the campaign report.

import Link from "next/link";
import { useParams, useRouter } from "next/navigation";
import { useState } from "react";
import { RequirePermission } from "@/components/auth/RequireRole";
import { PageHeader } from "@/components/ui/PageHeader";
import { Panel } from "@/components/ui/Panel";
import { Button } from "@/components/ui/Button";
import { Badge } from "@/components/ui/Badge";
import { Field, Select } from "@/components/ui/Field";
import { Input } from "@/components/ui/Input";
import { Modal } from "@/components/ui/Modal";
import { DataTable } from "@/components/analytics/shared";
import { Loaded } from "@/components/documents/shared";
import { Facts, MED, StatusBadge, WorkerCell, WorkerPicker, fmtDay, todayDhaka, useAction } from "@/components/medical/shared";
import { useResource } from "@/lib/useResource";
import { label, medApi, type MedAwarenessSessionDetail, type MedOrg, type MedParticipation, type MedWorker } from "@/lib/medical";

export default function SessionPage() {
  return (
    <RequirePermission perms={["medical.awareness.manage"]} what="Health awareness">
      <Session />
    </RequirePermission>
  );
}

function Session() {
  const { id } = useParams<{ id: string }>();
  const router = useRouter();
  const res = useResource<MedAwarenessSessionDetail>(medApi.sessionPath(id));
  const { busy, run } = useAction();
  const [attend, setAttend] = useState(false);
  const [feedback, setFeedback] = useState<MedParticipation | null>(null);
  return (
    <div className="page" data-testid="medical-session">
      <Loaded res={res} rows={6}>
        {(d) => {
          const c = d.campaign;
          const status = (to: string) => run(to, () => medApi.saveSession(c.id, { status: to, expectedVersion: c.version }), `Session ${label(to).toLowerCase()}`).then((x) => x && res.setData(x));
          return (
            <>
              <PageHeader eyebrow={<Link className="hover:underline" href={`${MED}/awareness`}>Health awareness</Link>} title={c.title} description={`${label(c.category)} · ${fmtDay(c.sessionDate)}${c.location ? ` · ${c.location}` : ""}`}
                meta={<StatusBadge code={c.status} testId="session-status" />}
                actions={
                  <>
                    {c.status === "PLANNED" && <Button variant="success" disabled={busy !== null || c.sessionDate > todayDhaka()} title={c.sessionDate > todayDhaka() ? "Mark it held on or after the session date" : undefined} onClick={() => void status("HELD")} data-testid="session-held">Mark held</Button>}
                    {c.status === "PLANNED" && <Button variant="ghost" disabled={busy !== null} onClick={() => void status("CANCELLED")}>Cancel session</Button>}
                    {c.status !== "CANCELLED" && <Button onClick={() => setAttend(true)} data-testid="session-attendance">Record attendance</Button>}
                    {c.status === "HELD" && <Button variant="ghost" disabled={busy !== null} onClick={async () => { const x = await run("doc", () => medApi.generate({ factoryId: c.factoryId, kind: "CAMPAIGN_REPORT", sourceId: c.id }), "Report created"); if (x) router.push(`${MED}/documents/${x.document.id}`); }}>Report PDF</Button>}
                  </>
                } />
              <div className="grid gap-4 lg:grid-cols-3">
                <Panel title="Session" className="lg:col-span-2">
                  <Facts items={[["Department", c.targetDepartment ?? "All"], ["Facilitator", c.facilitator], ["Participants", c.participants], ["Attended", c.attended],
                    ["Average rating", c.averageRating != null ? `${c.averageRating.toFixed(1)} / 5` : null], ["Notes", c.notes]]} />
                </Panel>
                {d.content && (
                  <Panel title="Content">
                    <p className="font-semibold" lang="bn">{d.content.titleBn}</p>
                    <p className="mt-1 text-body whitespace-pre-line" lang="bn">{d.content.bodyBn}</p>
                  </Panel>
                )}
              </div>
              <Panel title="Participants" flush className="mt-4">
                <DataTable testId="participant-table" columns={["Worker", "Attended", "Rating", "Feedback", ""]} empty="No attendance recorded."
                  rows={d.participants.map((p) => [<WorkerCell key="w" worker={p.worker} />, p.attended ? <Badge tone="success">Yes</Badge> : <Badge>No</Badge>, p.rating, p.feedback,
                    p.attended ? <Button key="f" size="sm" variant="ghost" onClick={() => setFeedback(p)}>Feedback</Button> : null])} />
              </Panel>
              <AttendanceDialog open={attend} factoryId={c.factoryId} onClose={() => setAttend(false)}
                onSave={async (b) => { const x = await run("a", () => medApi.attendance(c.id, b), "Attendance recorded"); if (x) { res.setData(x); setAttend(false); } }} busy={busy !== null} />
              <FeedbackDialog p={feedback} busy={busy !== null} onClose={() => setFeedback(null)}
                onSave={async (rating, text) => { if (!feedback) return; const x = await run("f", () => medApi.participationFeedback(feedback.id, { rating, feedback: text }), "Feedback saved"); if (x) { res.setData(x); setFeedback(null); } }} />
            </>
          );
        }}
      </Loaded>
    </div>
  );
}

function AttendanceDialog({ open, factoryId, busy, onClose, onSave }: { open: boolean; factoryId: string; busy: boolean; onClose: () => void; onSave: (b: { workerIds: string[]; departmentId: string | null; attended: boolean }) => void }) {
  const org = useResource<MedOrg>(open ? medApi.orgPath(factoryId) : null);
  const [dept, setDept] = useState("");
  const [workers, setWorkers] = useState<MedWorker[]>([]);
  const [attended, setAttended] = useState("yes");
  return (
    <Modal open={open} onClose={onClose} title="Record attendance" description="A whole department, or chosen workers." locked={busy}
      footer={<><Button variant="ghost" onClick={onClose}>Cancel</Button><Button variant="primary" disabled={busy || (!dept && workers.length === 0)} data-testid="attendance-save"
        onClick={() => onSave({ workerIds: workers.map((w) => w.id), departmentId: dept || null, attended: attended === "yes" })}>Save</Button></>}>
      <div className="space-y-3">
        <Field label="Department">{({ id }) => <Select id={id} value={dept} onChange={(e) => setDept(e.target.value)}><option value="">—</option>{org.data?.departments.map((x) => <option key={x.id} value={x.id}>{x.name}</option>)}</Select>}</Field>
        <WorkerPicker factoryId={factoryId} value={null} onChange={(w) => w && !workers.some((x) => x.id === w.id) && setWorkers([...workers, w])} label="Add workers" />
        {workers.length > 0 && <p className="text-caption">{workers.map((w) => w.fullName).join(", ")}</p>}
        <Field label="Mark as">{({ id }) => <Select id={id} value={attended} onChange={(e) => setAttended(e.target.value)}><option value="yes">Attended</option><option value="no">Did not attend</option></Select>}</Field>
      </div>
    </Modal>
  );
}

function FeedbackDialog({ p, busy, onClose, onSave }: { p: MedParticipation | null; busy: boolean; onClose: () => void; onSave: (rating: number, text: string | null) => void }) {
  const [rating, setRating] = useState("4");
  const [text, setText] = useState("");
  return (
    <Modal open={p !== null} onClose={onClose} title={p ? `Feedback: ${p.worker.fullName}` : ""} locked={busy}
      footer={<><Button variant="ghost" onClick={onClose}>Cancel</Button><Button variant="primary" disabled={busy} onClick={() => onSave(Number(rating), text.trim() || null)}>Save</Button></>}>
      <div className="space-y-3">
        <Field label="Rating (1–5)">{({ id }) => <Select id={id} value={rating} onChange={(e) => setRating(e.target.value)}>{[5, 4, 3, 2, 1].map((n) => <option key={n} value={n}>{n}</option>)}</Select>}</Field>
        <Field label="Comment">{({ id }) => <Input id={id} value={text} onChange={(e) => setText(e.target.value)} maxLength={500} />}</Field>
      </div>
    </Modal>
  );
}
