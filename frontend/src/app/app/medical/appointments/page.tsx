"use client";

// Appointments (requests from workers or staff, scheduling with a clinician,
// check-in that opens a visit, no-show, cancel) and follow-ups (due dates
// from visits, checkups, emergencies and referrals). Reminders go out from
// the server 75 minutes before a scheduled appointment.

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
import { Tabs } from "@/components/ui/Tabs";
import { DataTable } from "@/components/analytics/shared";
import { Pagination } from "@/components/access/shared";
import { DateFilter } from "@/components/attendance/shared";
import { Loaded } from "@/components/documents/shared";
import { MED, NoFactory, Options, StatusBadge, TextPrompt, WorkerCell, WorkerPicker, dhakaIso, fmtDay, fmtTime, todayDhaka, useAction, useMedScope } from "@/components/medical/shared";
import { useResource } from "@/lib/useResource";
import { useCan } from "@/lib/auth";
import { P } from "@/lib/access";
import { APPOINTMENT_KINDS, APPOINTMENT_STATUSES, FOLLOWUP_STATUSES, label, medApi, type MedAppointment, type MedFollowUp, type MedPage, type MedStaff, type MedWorker } from "@/lib/medical";
import { HistoryRange } from "@/components/history/HistoryRange";

const BASE = `${MED}/appointments`;
type Tab = "appointments" | "followups";

export default function AppointmentsPage() {
  return (
    <RequirePermission perms={[P.MedicalAppointmentsManage, P.MedicalRecordsView]} what="Appointments">
      <Appointments />
    </RequirePermission>
  );
}

function Appointments() {
  const s = useMedScope(BASE);
  const tab = (s.q.get("tab") || "appointments") as Tab;
  return (
    <div className="page" data-testid="medical-appointments">
      <PageHeader eyebrow="Medical centre" title="Appointments & follow-ups" description="Requests, the schedule, check-in and the follow-ups that are due." actions={s.picker} />
      <Tabs<Tab> label="Section" value={tab} onChange={(v) => s.q.set({ tab: v })} items={[{ id: "appointments", label: "Appointments", testId: "tab-appointments" }, { id: "followups", label: "Follow-ups", testId: "tab-followups" }]} />
      <div className="mt-3">
        {s.noFactory ? <NoFactory /> : s.ready && (tab === "appointments" ? <AppointmentList s={s} /> : <FollowUpList s={s} />)}
      </div>
    </div>
  );
}

type Scope = ReturnType<typeof useMedScope>;

function AppointmentList({ s }: { s: Scope }) {
  const router = useRouter();
  const manage = useCan(P.MedicalAppointmentsManage);
  const { busy, run } = useAction();
  const status = s.q.get("status");
  const list = useResource<MedPage<MedAppointment>>(medApi.appointmentsPath({ factoryId: s.factoryId, status, from: s.q.get("from"), to: s.q.get("to"), page: s.q.page, pageSize: 50 }), { pollMs: 60_000 });
  const [create, setCreate] = useState(false);
  const [schedule, setSchedule] = useState<MedAppointment | null>(null);
  const [cancel, setCancel] = useState<MedAppointment | null>(null);
  const done = () => void list.reload();

  return (
    <Panel flush right={manage ? <Button size="sm" variant="primary" iconLeft={<Plus size={13} />} onClick={() => setCreate(true)} data-testid="appt-new">New appointment</Button> : undefined}
      title="Appointments">
      <div className="flex flex-wrap items-center gap-3 p-3 border-b border-border-subtle">
        <FilterSelect label="Status" value={status} onChange={(v) => s.q.set({ status: v })}><Options values={APPOINTMENT_STATUSES} empty="All" /></FilterSelect>
        <DateFilter label="From" value={s.q.get("from")} onChange={(v) => s.q.set({ from: v })} />
        <DateFilter label="To" value={s.q.get("to")} onChange={(v) => s.q.set({ to: v })} />
      </div>
      <Loaded res={list}>
        {(p) => (
          <>
            <DataTable testId="appt-table" columns={["When", "Worker", "Kind", "Reason", "Clinician", "Status", ""]} empty="No appointment."
              rows={p.items.map((a) => [
                a.scheduledAt ? fmtTime(a.scheduledAt) : <span key="p" className="text-fg-tertiary">Wants {fmtDay(a.preferredDate)}</span>,
                <WorkerCell key="w" worker={a.worker} />, <span key="k">{label(a.kind)}{a.requestedBySelf && <Badge tone="info" className="ml-1">Self</Badge>}</span>,
                <span key="r" className="line-clamp-2 max-w-[14rem]">{a.reason}</span>, a.clinicianEmail, <StatusBadge key="s" code={a.status} />,
                manage && (a.status === "REQUESTED" || a.status === "SCHEDULED") ? (
                  <span key="a" className="flex flex-wrap gap-1">
                    <Button size="sm" onClick={() => setSchedule(a)} data-testid={`appt-schedule-${a.id}`}>{a.status === "REQUESTED" ? "Schedule" : "Reschedule"}</Button>
                    <Button size="sm" variant="primary" disabled={busy !== null} data-testid={`appt-checkin-${a.id}`} onClick={async () => {
                      const r = await run("in", () => medApi.checkIn(a.id), "Checked in; visit opened");
                      if (r) router.push(`${MED}/visits/${r.visitId}`);
                    }}>Check in</Button>
                    {a.status === "SCHEDULED" && <Button size="sm" variant="ghost" disabled={busy !== null} onClick={async () => { if (await run("ns", () => medApi.noShow(a.id), "Marked as no-show")) done(); }}>No-show</Button>}
                    <Button size="sm" variant="ghost" onClick={() => setCancel(a)}>Cancel</Button>
                  </span>
                ) : a.visitId ? <Link key="v" className="text-caption hover:underline" href={`${MED}/visits/${a.visitId}`}>Visit</Link> : null
              ])} />
            <Pagination page={p.page} pageSize={p.pageSize} total={p.total} onPage={(n) => s.q.set({ page: String(n) }, false)} />
          </>
        )}
      </Loaded>
      <CreateDialog open={create} factoryId={s.factoryId} onClose={() => setCreate(false)} onDone={() => { setCreate(false); done(); }} />
      <ScheduleDialog a={schedule} factoryId={s.factoryId} onClose={() => setSchedule(null)} onDone={() => { setSchedule(null); done(); }} />
      <TextPrompt open={cancel !== null} title="Cancel the appointment" confirmLabel="Cancel appointment" tone="danger" busy={busy !== null} onClose={() => setCancel(null)}
        onConfirm={async (t) => { if (cancel && (await run("c", () => medApi.cancelAppointment(cancel.id, t), "Appointment cancelled"))) { setCancel(null); done(); } }} />
    </Panel>
  );
}

function useClinicians(factoryId: string, open: boolean) {
  return useResource<MedStaff[]>(open ? medApi.staffPath({ factoryId, kind: "clinicians" }) : null);
}

function CreateDialog({ open, factoryId, onClose, onDone }: { open: boolean; factoryId: string; onClose: () => void; onDone: () => void }) {
  const { busy, run } = useAction();
  const staff = useClinicians(factoryId, open);
  const [worker, setWorker] = useState<MedWorker | null>(null);
  const [f, setF] = useState({ kind: "CONSULTATION", reason: "", preferredDate: "", scheduledAt: "", clinicianUserId: "" });
  return (
    <Modal open={open} onClose={onClose} title="New appointment" description="Give a time to schedule it now, or only a preferred date to keep it as a request." locked={busy !== null} testId="appt-new-dialog"
      footer={<><Button variant="ghost" onClick={onClose}>Cancel</Button><Button variant="primary" disabled={busy !== null || !worker} data-testid="appt-save"
        onClick={async () => {
          if (!worker) return;
          if (await run("n", () => medApi.createAppointment({ factoryId, workerId: worker.id, kind: f.kind, reason: f.reason.trim() || null, preferredDate: f.preferredDate || null,
            scheduledAt: dhakaIso(f.scheduledAt), clinicianUserId: f.clinicianUserId || null }), "Appointment saved")) onDone();
        }}>Save</Button></>}>
      <div className="space-y-3">
        <WorkerPicker factoryId={factoryId} value={worker} onChange={setWorker} testId="appt-worker" />
        <Field label="Kind">{({ id }) => <Select id={id} value={f.kind} onChange={(e) => setF({ ...f, kind: e.target.value })}><Options values={APPOINTMENT_KINDS} /></Select>}</Field>
        <Field label="Reason">{({ id }) => <TextArea id={id} rows={2} value={f.reason} onChange={(e) => setF({ ...f, reason: e.target.value })} maxLength={500} />}</Field>
        <div className="grid gap-3 sm:grid-cols-2">
          <Field label="Preferred date">{({ id }) => <Input id={id} type="date" min={todayDhaka()} value={f.preferredDate} onChange={(e) => setF({ ...f, preferredDate: e.target.value })} />}</Field>
          <Field label="Or schedule at (Dhaka time)">{({ id }) => <Input id={id} type="datetime-local" value={f.scheduledAt} onChange={(e) => setF({ ...f, scheduledAt: e.target.value })} data-testid="appt-at" />}</Field>
        </div>
        <Field label="Clinician">{({ id }) => <Select id={id} value={f.clinicianUserId} onChange={(e) => setF({ ...f, clinicianUserId: e.target.value })}><option value="">Any</option>{staff.data?.map((u) => <option key={u.userId} value={u.userId}>{u.fullName ?? u.email}</option>)}</Select>}</Field>
      </div>
    </Modal>
  );
}

function ScheduleDialog({ a, factoryId, onClose, onDone }: { a: MedAppointment | null; factoryId: string; onClose: () => void; onDone: () => void }) {
  const { busy, run } = useAction();
  const staff = useClinicians(factoryId, a !== null);
  const [at, setAt] = useState("");
  const [minutes, setMinutes] = useState("");
  const [clinician, setClinician] = useState("");
  return (
    <Modal open={a !== null} onClose={onClose} title="Schedule appointment" description={a ? `${a.worker.fullName} · ${label(a.kind)}${a.preferredDate ? ` · wants ${fmtDay(a.preferredDate)}` : ""}` : undefined} locked={busy !== null} testId="appt-schedule-dialog"
      footer={<><Button variant="ghost" onClick={onClose}>Cancel</Button><Button variant="primary" disabled={busy !== null || !at} data-testid="appt-schedule-save"
        onClick={async () => { if (a && (await run("s", () => medApi.schedule(a.id, { scheduledAt: dhakaIso(at)!, durationMinutes: minutes ? Number(minutes) : null, clinicianUserId: clinician || null, expectedVersion: a.version }), "Appointment scheduled"))) onDone(); }}>Schedule</Button></>}>
      <div className="space-y-3">
        <Field label="Date and time (Dhaka)">{({ id }) => <Input id={id} type="datetime-local" value={at} onChange={(e) => setAt(e.target.value)} data-testid="appt-schedule-at" />}</Field>
        <Field label="Minutes" hint="Empty = the clinic's default length.">{({ id }) => <Input id={id} type="number" min={5} max={240} value={minutes} onChange={(e) => setMinutes(e.target.value)} />}</Field>
        <Field label="Clinician" hint="Overlapping appointments of the same clinician are refused.">{({ id }) => <Select id={id} value={clinician} onChange={(e) => setClinician(e.target.value)}><option value="">Any</option>{staff.data?.map((u) => <option key={u.userId} value={u.userId}>{u.fullName ?? u.email}</option>)}</Select>}</Field>
      </div>
    </Modal>
  );
}

function FollowUpList({ s }: { s: Scope }) {
  const manage = useCan(P.MedicalRecordsManage);
  const { busy, run } = useAction();
  const status = s.q.get("fstatus") || "OPEN";
  const due = s.q.get("due") === "1";
  const list = useResource<MedPage<MedFollowUp>>(medApi.followUpsPath({ factoryId: s.factoryId, status: status === "ALL" ? null : status, dueOnly: due, from: s.q.get("dueFrom"), to: s.q.get("dueTo"), page: s.q.page, pageSize: 50 }));
  const [create, setCreate] = useState(false);
  const [change, setChange] = useState<{ f: MedFollowUp; to: string } | null>(null);
  return (
    <Panel flush title="Follow-ups" right={manage ? <Button size="sm" variant="primary" iconLeft={<Plus size={13} />} onClick={() => setCreate(true)} data-testid="fu-new">New follow-up</Button> : undefined}>
      <div className="flex flex-wrap items-center gap-3 p-3 border-b border-border-subtle">
        <FilterSelect label="Status" value={status} onChange={(v) => s.q.set({ fstatus: v })}><option value="OPEN">Open</option><option value="ALL">All</option>{FOLLOWUP_STATUSES.map((x) => <option key={x} value={x}>{label(x)}</option>)}</FilterSelect>
        <label className="flex items-center gap-2 text-caption text-fg-secondary"><input type="checkbox" checked={due} onChange={(e) => s.q.set({ due: e.target.checked ? "1" : null })} /> Due within 3 days</label>
        <HistoryRange from={s.q.get("dueFrom")} to={s.q.get("dueTo")} onChange={(d) => s.q.set({ dueFrom: d.from, dueTo: d.to })} label="Due" ahead />
      </div>
      <Loaded res={list}>
        {(p) => (
          <>
            <DataTable testId="fu-table" columns={["Due", "Worker", "Reason", "From", "Status", "Note", ""]} empty="No follow-up."
              rows={p.items.map((f) => [
                <span key="d" className={f.overdue ? "text-[var(--risk-high)] font-medium" : ""}>{fmtDay(f.dueDate)}{f.overdue ? " (overdue)" : ""}</span>, <WorkerCell key="w" worker={f.worker} />, f.reason,
                f.sourceReference ?? label(f.sourceType), <StatusBadge key="s" code={f.status} />, f.note,
                manage && (f.status === "PENDING" || f.status === "SCHEDULED") ? (
                  <span key="a" className="flex gap-1">
                    <Button size="sm" variant="success" disabled={busy !== null} onClick={async () => { if (await run("d", () => medApi.followUpStatus(f.id, "DONE"), "Follow-up done")) void list.reload(); }}>Done</Button>
                    <Button size="sm" variant="ghost" onClick={() => setChange({ f, to: "MISSED" })}>Missed</Button>
                    <Button size="sm" variant="ghost" onClick={() => setChange({ f, to: "CANCELLED" })}>Cancel</Button>
                  </span>
                ) : null
              ])} />
            <Pagination page={p.page} pageSize={p.pageSize} total={p.total} onPage={(n) => s.q.set({ page: String(n) }, false)} />
          </>
        )}
      </Loaded>
      <FollowUpDialog open={create} factoryId={s.factoryId} onClose={() => setCreate(false)} onDone={() => { setCreate(false); void list.reload(); }} />
      <TextPrompt open={change !== null} title={change ? `Mark as ${label(change.to).toLowerCase()}` : ""} fieldLabel="Why" confirmLabel="Save" busy={busy !== null} onClose={() => setChange(null)}
        onConfirm={async (t) => { if (change && (await run("x", () => medApi.followUpStatus(change.f.id, change.to, t), "Follow-up updated"))) { setChange(null); void list.reload(); } }} />
    </Panel>
  );
}

function FollowUpDialog({ open, factoryId, onClose, onDone }: { open: boolean; factoryId: string; onClose: () => void; onDone: () => void }) {
  const { busy, run } = useAction();
  const [worker, setWorker] = useState<MedWorker | null>(null);
  const [due, setDue] = useState("");
  const [reason, setReason] = useState("");
  return (
    <Modal open={open} onClose={onClose} title="New follow-up" locked={busy !== null}
      footer={<><Button variant="ghost" onClick={onClose}>Cancel</Button><Button variant="primary" disabled={busy !== null || !worker || !due || !reason.trim()} data-testid="fu-save"
        onClick={async () => { if (worker && (await run("n", () => medApi.createFollowUp({ factoryId, workerId: worker.id, dueDate: due, reason: reason.trim(), sourceType: "OTHER" }), "Follow-up created"))) onDone(); }}>Create</Button></>}>
      <div className="space-y-3">
        <WorkerPicker factoryId={factoryId} value={worker} onChange={setWorker} />
        <Field label="Due date">{({ id }) => <Input id={id} type="date" min={todayDhaka()} value={due} onChange={(e) => setDue(e.target.value)} />}</Field>
        <Field label="Reason">{({ id }) => <Input id={id} value={reason} onChange={(e) => setReason(e.target.value)} maxLength={300} />}</Field>
      </div>
    </Modal>
  );
}
