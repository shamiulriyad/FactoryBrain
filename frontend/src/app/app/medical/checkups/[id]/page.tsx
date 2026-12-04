"use client";

// One checkup campaign: status (planned → in progress → completed), adding
// workers by department, line or name, measurements (in progress only),
// absence, and the doctor's review (a result other than normal needs a
// follow-up date and creates the follow-up).

import Link from "next/link";
import { useParams, useRouter } from "next/navigation";
import { useState } from "react";
import { Plus } from "lucide-react";
import { RequirePermission } from "@/components/auth/RequireRole";
import { PageHeader } from "@/components/ui/PageHeader";
import { Panel } from "@/components/ui/Panel";
import { Button } from "@/components/ui/Button";
import { Callout } from "@/components/ui/Callout";
import { Field, FilterSelect, Select, TextArea } from "@/components/ui/Field";
import { Input } from "@/components/ui/Input";
import { Modal } from "@/components/ui/Modal";
import { DataTable } from "@/components/analytics/shared";
import { Loaded } from "@/components/documents/shared";
import { Facts, MED, Options, StatusBadge, WorkerCell, WorkerPicker, fmtDay, todayDhaka, useAction } from "@/components/medical/shared";
import { useResource } from "@/lib/useResource";
import { useCan } from "@/lib/auth";
import { P } from "@/lib/access";
import { CAMPAIGN_NEXT, CHECKUP_RESULTS, label, medApi, type MedCampaignDetail, type MedCheckupRecord, type MedOrg, type MedWorker } from "@/lib/medical";

export default function CampaignPage() {
  return (
    <RequirePermission perms={[P.MedicalCheckupsManage, P.MedicalRecordsView]} what="Health checkups">
      <Campaign />
    </RequirePermission>
  );
}

const num = (v: string) => (v.trim() === "" ? null : Number(v));

function Campaign() {
  const { id } = useParams<{ id: string }>();
  const router = useRouter();
  const res = useResource<MedCampaignDetail>(medApi.campaignPath(id));
  const manage = useCan(P.MedicalCheckupsManage);
  const decide = useCan(P.MedicalClinicalDecide);
  const { busy, run } = useAction();
  const [add, setAdd] = useState(false);
  const [measure, setMeasure] = useState<MedCheckupRecord | null>(null);
  const [review, setReview] = useState<MedCheckupRecord | null>(null);
  const [filter, setFilter] = useState("");
  const patch = (r: MedCheckupRecord | null) => r && res.setData((cur) => cur && { ...cur, records: cur.records.map((x) => (x.id === r.id ? r : x)) });

  return (
    <div className="page" data-testid="medical-campaign">
      <Loaded res={res} rows={6}>
        {(d) => {
          const c = d.campaign;
          const rows = d.records.filter((r) => !filter || r.status === filter);
          return (
            <>
              <PageHeader eyebrow={<Link className="hover:underline" href={`${MED}/checkups`}>Health checkups</Link>} title={c.title} description={`${label(c.kind)} · ${fmtDay(c.startDate)} – ${fmtDay(c.endDate)}`}
                meta={<StatusBadge code={c.status} testId="campaign-status" />}
                actions={
                  <>
                    {manage && (CAMPAIGN_NEXT[c.status] ?? []).map((to) => (
                      <Button key={to} variant={to === "CANCELLED" ? "ghost" : "primary"} disabled={busy !== null} data-testid={`campaign-to-${to}`}
                        onClick={async () => { const r = await run(to, () => medApi.campaignStatus(c.id, to), `Campaign ${label(to).toLowerCase()}`); if (r) res.setData(r); }}>
                        {to === "IN_PROGRESS" ? "Start" : to === "COMPLETED" ? "Complete" : "Cancel"}
                      </Button>
                    ))}
                    {manage && (c.status === "PLANNED" || c.status === "IN_PROGRESS") && <Button iconLeft={<Plus size={13} />} onClick={() => setAdd(true)} data-testid="campaign-add">Add workers</Button>}
                    {(manage || decide) && c.measured > 0 && (
                      <Button variant="ghost" disabled={busy !== null} onClick={async () => { const x = await run("doc", () => medApi.generate({ factoryId: c.factoryId, kind: "CHECKUP_REPORT", sourceId: c.id }), "Checkup report created"); if (x) router.push(`${MED}/documents/${x.document.id}`); }}>Report PDF</Button>
                    )}
                  </>
                } />
              <Panel>
                <Facts cols={4} items={[["Scheduled", c.scheduled], ["Measured", c.measured], ["Reviewed", c.reviewed], ["Absent", c.absent], ["Needs follow-up", c.needsFollowUp], ["Created by", c.createdByEmail], ["Description", c.description]]} />
              </Panel>
              {!d.clinicalVisible && <Callout tone="info" title="Measurements hidden" className="mt-3">You manage the schedule; measurements and results are visible to the clinical team only.</Callout>}
              <Panel flush className="mt-4" title="Workers" right={<FilterSelect label="Status" value={filter} onChange={setFilter}><Options values={["SCHEDULED", "MEASURED", "REVIEWED", "ABSENT"]} empty="All" /></FilterSelect>}>
                <DataTable testId="record-table" columns={["Worker", "Date", "Status", "BP", "Pulse", "BMI", "Hb", "Sugar", "Result", ""]} empty="No worker added yet."
                  rows={rows.map((r) => [
                    <WorkerCell key="w" worker={r.worker} />, fmtDay(r.scheduledOn), <StatusBadge key="s" code={r.status} />, r.systolicBp ? `${r.systolicBp}/${r.diastolicBp}` : null, r.pulseBpm, r.bmi, r.hemoglobinGdl, r.bloodSugarMmol,
                    <StatusBadge key="r" code={r.result} />,
                    <span key="a" className="flex gap-1">
                      {manage && c.status === "IN_PROGRESS" && (r.status === "SCHEDULED" || r.status === "MEASURED") && <Button size="sm" onClick={() => setMeasure(r)} data-testid={`measure-${r.id}`}>Measure</Button>}
                      {manage && c.status === "IN_PROGRESS" && r.status === "SCHEDULED" && <Button size="sm" variant="ghost" disabled={busy !== null} onClick={async () => patch(await run("ab", () => medApi.absent(r.id), "Marked absent"))}>Absent</Button>}
                      {decide && r.status === "MEASURED" && <Button size="sm" variant="primary" onClick={() => setReview(r)} data-testid={`review-${r.id}`}>Review</Button>}
                    </span>
                  ])} />
              </Panel>
              <AddWorkersDialog open={add} d={d} onClose={() => setAdd(false)} onDone={(x) => { res.setData(x); setAdd(false); }} />
              <MeasureDialog r={measure} onClose={() => setMeasure(null)} onDone={(x) => { patch(x); setMeasure(null); void res.reload(); }} />
              <ReviewDialog r={review} onClose={() => setReview(null)} onDone={(x) => { patch(x); setReview(null); void res.reload(); }} />
            </>
          );
        }}
      </Loaded>
    </div>
  );
}

function AddWorkersDialog({ open, d, onClose, onDone }: { open: boolean; d: MedCampaignDetail; onClose: () => void; onDone: (x: MedCampaignDetail) => void }) {
  const { busy, run } = useAction();
  const org = useResource<MedOrg>(open ? medApi.orgPath(d.campaign.factoryId) : null);
  const [depts, setDepts] = useState<string[]>([]);
  const [line, setLine] = useState("");
  const [workers, setWorkers] = useState<MedWorker[]>([]);
  const [picking, setPicking] = useState<MedWorker | null>(null);
  const [on, setOn] = useState(d.campaign.startDate > todayDhaka() ? d.campaign.startDate : todayDhaka());
  return (
    <Modal open={open} onClose={onClose} title="Add workers" description="Only active workers are added; workers already in the campaign are skipped." locked={busy !== null} testId="add-workers-dialog"
      footer={<><Button variant="ghost" onClick={onClose}>Cancel</Button><Button variant="primary" disabled={busy !== null || (depts.length === 0 && !line && workers.length === 0)} data-testid="add-workers-save"
        onClick={async () => { const x = await run("a", () => medApi.addCampaignWorkers(d.campaign.id, { departmentIds: depts, workerIds: workers.map((w) => w.id), lineId: line || null, scheduledOn: on }), "Workers added"); if (x) onDone(x); }}>Add</Button></>}>
      <div className="space-y-3">
        <Field label="Departments">
          {() => (
            <div className="flex flex-wrap gap-2 max-h-40 overflow-auto">
              {org.data?.departments.length === 0 && <span className="text-caption text-fg-tertiary">No department set up.</span>}
              {org.data?.departments.map((x) => (
                <label key={x.id} className="flex items-center gap-1.5 text-caption">
                  <input type="checkbox" checked={depts.includes(x.id)} onChange={(e) => setDepts(e.target.checked ? [...depts, x.id] : depts.filter((y) => y !== x.id))} /> {x.name}
                </label>
              ))}
            </div>
          )}
        </Field>
        <Field label="Line">{({ id }) => <Select id={id} value={line} onChange={(e) => setLine(e.target.value)}><option value="">—</option>{org.data?.lines.map((l) => <option key={l.id} value={l.id}>{l.name}</option>)}</Select>}</Field>
        <WorkerPicker factoryId={d.campaign.factoryId} value={picking} onChange={(w) => { if (w && !workers.some((x) => x.id === w.id)) setWorkers([...workers, w]); setPicking(null); }} label="Individual workers" />
        {workers.length > 0 && <p className="text-caption">{workers.map((w) => w.fullName).join(", ")}</p>}
        <Field label="Scheduled on">{({ id }) => <Input id={id} type="date" min={d.campaign.startDate} max={d.campaign.endDate} value={on} onChange={(e) => setOn(e.target.value)} />}</Field>
      </div>
    </Modal>
  );
}

function MeasureDialog({ r, onClose, onDone }: { r: MedCheckupRecord | null; onClose: () => void; onDone: (x: MedCheckupRecord | null) => void }) {
  const { busy, run } = useAction();
  const blank = { systolicBp: "", diastolicBp: "", pulseBpm: "", temperatureC: "", heightCm: "", weightKg: "", visionLeft: "", visionRight: "", hemoglobinGdl: "", bloodSugarMmol: "", examinationFindings: "" };
  const [f, setF] = useState(blank);
  const [key, setKey] = useState<string | null>(null);
  if (r && key !== r.id) {
    setKey(r.id);
    setF({ ...blank, ...Object.fromEntries(Object.keys(blank).map((k) => [k, (r as unknown as Record<string, unknown>)[k] == null ? "" : String((r as unknown as Record<string, unknown>)[k])])) });
  }
  const n = (k: keyof typeof blank, lbl: string, step = "1") => <Field label={lbl}>{({ id }) => <Input id={id} type="number" step={step} value={f[k]} onChange={(e) => setF({ ...f, [k]: e.target.value })} data-testid={`m-${k}`} />}</Field>;
  return (
    <Modal open={r !== null} onClose={onClose} title={r ? `Measurements: ${r.worker.fullName}` : ""} locked={busy !== null} testId="measure-dialog" className="max-w-2xl"
      footer={<><Button variant="ghost" onClick={onClose}>Cancel</Button><Button variant="primary" disabled={busy !== null} data-testid="measure-save"
        onClick={async () => { if (r) onDone(await run("m", () => medApi.measure(r.id, { systolicBp: num(f.systolicBp), diastolicBp: num(f.diastolicBp), pulseBpm: num(f.pulseBpm), temperatureC: num(f.temperatureC),
          heightCm: num(f.heightCm), weightKg: num(f.weightKg), visionLeft: f.visionLeft || null, visionRight: f.visionRight || null, hemoglobinGdl: num(f.hemoglobinGdl), bloodSugarMmol: num(f.bloodSugarMmol),
          examinationFindings: f.examinationFindings || null, expectedVersion: r.version }), "Measurements saved")); }}>Save</Button></>}>
      <div className="grid gap-3 grid-cols-2 sm:grid-cols-3">
        {n("systolicBp", "BP systolic")}{n("diastolicBp", "BP diastolic")}{n("pulseBpm", "Pulse")}{n("temperatureC", "Temp °C", "0.1")}{n("heightCm", "Height cm", "0.1")}{n("weightKg", "Weight kg", "0.1")}
        <Field label="Vision left">{({ id }) => <Input id={id} value={f.visionLeft} onChange={(e) => setF({ ...f, visionLeft: e.target.value })} placeholder="6/6" maxLength={20} />}</Field>
        <Field label="Vision right">{({ id }) => <Input id={id} value={f.visionRight} onChange={(e) => setF({ ...f, visionRight: e.target.value })} placeholder="6/9" maxLength={20} />}</Field>
        {n("hemoglobinGdl", "Hb g/dL", "0.1")}{n("bloodSugarMmol", "Blood sugar mmol/L", "0.1")}
      </div>
      <Field label="Examination findings" className="mt-3">{({ id }) => <TextArea id={id} rows={2} value={f.examinationFindings} onChange={(e) => setF({ ...f, examinationFindings: e.target.value })} maxLength={2000} />}</Field>
      <p className="mt-2 text-caption text-fg-tertiary">BMI is calculated by the server from height and weight.</p>
    </Modal>
  );
}

function ReviewDialog({ r, onClose, onDone }: { r: MedCheckupRecord | null; onClose: () => void; onDone: (x: MedCheckupRecord | null) => void }) {
  const { busy, run } = useAction();
  const [result, setResult] = useState("NORMAL");
  const [note, setNote] = useState("");
  const [fu, setFu] = useState("");
  return (
    <Modal open={r !== null} onClose={onClose} title={r ? `Review: ${r.worker.fullName}` : ""} description="Doctor / medical officer review. Not normal → a follow-up is created." locked={busy !== null} testId="review-dialog"
      footer={<><Button variant="ghost" onClick={onClose}>Cancel</Button><Button variant="primary" disabled={busy !== null || (result !== "NORMAL" && !fu)} data-testid="review-save"
        onClick={async () => { if (r) onDone(await run("r", () => medApi.review(r.id, { result, reviewNote: note || null, followUpDate: fu || null, expectedVersion: r.version }), "Review saved")); }}>Save review</Button></>}>
      {r && <Facts cols={4} items={[["BP", r.systolicBp ? `${r.systolicBp}/${r.diastolicBp}` : null], ["BMI", r.bmi], ["Hb", r.hemoglobinGdl], ["Sugar", r.bloodSugarMmol], ["Vision", [r.visionLeft, r.visionRight].filter(Boolean).join(" / ")], ["Findings", r.examinationFindings]]} />}
      <div className="mt-3 space-y-3">
        <Field label="Result">{({ id }) => <Select id={id} value={result} onChange={(e) => setResult(e.target.value)} data-testid="review-result"><Options values={CHECKUP_RESULTS} /></Select>}</Field>
        {result !== "NORMAL" && <Field label="Follow-up date">{({ id }) => <Input id={id} type="date" min={todayDhaka()} value={fu} onChange={(e) => setFu(e.target.value)} data-testid="review-fu" />}</Field>}
        <Field label="Review note">{({ id }) => <TextArea id={id} rows={2} value={note} onChange={(e) => setNote(e.target.value)} maxLength={2000} />}</Field>
      </div>
    </Modal>
  );
}
