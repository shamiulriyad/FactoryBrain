"use client";

// Hospital referrals and the hospital directory. A doctor / medical officer
// creates the referral (usually from a visit or an emergency); the external
// referral coordinator arranges transport, records the hospital visit and
// closes it after the worker is back.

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
import { Loaded } from "@/components/documents/shared";
import { MED, NoFactory, Options, StatusBadge, WorkerCell, WorkerPicker, fmtTime, useAction, useMedScope } from "@/components/medical/shared";
import { ReferDialog } from "@/components/medical/forms";
import { useResource } from "@/lib/useResource";
import { useCan } from "@/lib/auth";
import { P } from "@/lib/access";
import { HOSPITAL_KINDS, REFERRAL_STATUSES, label, medApi, type MedHospital, type MedPage, type MedReferralListItem, type MedWorker } from "@/lib/medical";
import { HistoryRange } from "@/components/history/HistoryRange";

const BASE = `${MED}/referrals`;
type Tab = "referrals" | "hospitals";

export default function ReferralsPage() {
  return (
    <RequirePermission perms={[P.MedicalReferralsManage, P.MedicalRecordsView]} what="Hospital referrals">
      <Referrals />
    </RequirePermission>
  );
}

function Referrals() {
  const s = useMedScope(BASE);
  const tab = (s.q.get("tab") || "referrals") as Tab;
  return (
    <div className="page" data-testid="medical-referrals">
      <PageHeader eyebrow="Medical centre" title="Hospital referrals" description="Referral, transport, the hospital visit and the worker's return." actions={s.picker} />
      <Tabs<Tab> label="Section" value={tab} onChange={(v) => s.q.set({ tab: v })} items={[{ id: "referrals", label: "Referrals" }, { id: "hospitals", label: "Hospitals", testId: "tab-hospitals" }]} />
      <div className="mt-3">{s.noFactory ? <NoFactory /> : s.ready && (tab === "referrals" ? <ReferralList s={s} /> : <Hospitals factoryId={s.factoryId} />)}</div>
    </div>
  );
}

function ReferralList({ s }: { s: ReturnType<typeof useMedScope> }) {
  const router = useRouter();
  const decide = useCan(P.MedicalClinicalDecide);
  const { busy, run } = useAction();
  const [worker, setWorker] = useState<MedWorker | null>(null);
  const [picking, setPicking] = useState(false);
  const list = useResource<MedPage<MedReferralListItem>>(medApi.referralsPath({ factoryId: s.factoryId, status: s.q.get("status"), from: s.q.get("from"), to: s.q.get("to"), page: s.q.page, pageSize: 25 }));
  return (
    <Panel flush title="Referrals" right={decide ? <Button size="sm" variant="primary" iconLeft={<Plus size={13} />} onClick={() => setPicking(true)} data-testid="referral-new">New referral</Button> : undefined}>
      <div className="flex flex-wrap items-center gap-3 p-3 border-b border-border-subtle">
        <FilterSelect label="Status" value={s.q.get("status")} onChange={(v) => s.q.set({ status: v })}><Options values={REFERRAL_STATUSES} empty="All" /></FilterSelect>
            <HistoryRange from={s.q.get("from")} to={s.q.get("to")} onChange={(d) => s.q.set(d)} />
      </div>
      <Loaded res={list}>
        {(p) => (
          <>
            <DataTable testId="referral-table" columns={["Reference", "Worker", "Hospital", "Urgency", "Status", "Hospital appointment", "Referred"]} empty="No referral."
              rows={p.items.map((r) => [<Link key="r" className="font-mono hover:underline" href={`${BASE}/${r.id}`}>{r.reference}</Link>, <WorkerCell key="w" worker={r.worker} />, r.hospitalName,
                <StatusBadge key="u" code={r.urgency} />, <StatusBadge key="s" code={r.status} />, fmtTime(r.appointmentAt), `${fmtTime(r.createdAt)} · ${r.referredByEmail}`])} />
            <Pagination page={p.page} pageSize={p.pageSize} total={p.total} onPage={(n) => s.q.set({ page: String(n) }, false)} />
          </>
        )}
      </Loaded>
      <Modal open={picking && !worker} onClose={() => setPicking(false)} title="Refer which worker?">
        <WorkerPicker factoryId={s.factoryId} value={null} onChange={(w) => setWorker(w)} testId="referral-worker" />
      </Modal>
      <ReferDialog open={worker !== null} factoryId={s.factoryId} busy={busy !== null} withSummary onClose={() => { setWorker(null); setPicking(false); }}
        onSave={async (b) => {
          if (!worker) return;
          const r = await run("n", () => medApi.createReferral({ factoryId: s.factoryId, workerId: worker.id, hospitalId: b.hospitalId, urgency: b.urgency, reason: b.reason, clinicalSummary: b.clinicalSummary }), "Referral created");
          if (r) router.push(`${BASE}/${r.summary.id}`);
        }} />
    </Panel>
  );
}

function Hospitals({ factoryId }: { factoryId: string }) {
  const manage = useCan(P.MedicalReferralsManage, P.MedicalSettingsManage);
  const [inactive, setInactive] = useState(false);
  const list = useResource<MedHospital[]>(medApi.hospitalsPath({ factoryId, includeInactive: inactive }));
  const [edit, setEdit] = useState<MedHospital | "new" | null>(null);
  return (
    <Panel flush title="Hospital directory" right={manage ? <Button size="sm" variant="primary" iconLeft={<Plus size={13} />} onClick={() => setEdit("new")} data-testid="hospital-new">Add hospital</Button> : undefined}>
      <div className="p-3 border-b border-border-subtle">
        <label className="flex items-center gap-2 text-caption text-fg-secondary"><input type="checkbox" checked={inactive} onChange={(e) => setInactive(e.target.checked)} /> Show inactive</label>
      </div>
      <Loaded res={list}>
        {(rows) => (
          <DataTable testId="hospital-table" columns={["Hospital", "Kind", "Phone", "Emergency", "Distance", "Services", ""]} empty="No hospital yet."
            rows={rows.map((h) => [<span key="n">{h.name}{h.address && <span className="block text-fg-tertiary">{h.address}</span>}</span>, label(h.kind), h.phone, h.emergencyPhone,
              h.distanceKm != null ? `${h.distanceKm} km` : null, h.services,
              <span key="a" className="flex gap-1">{!h.isActive && <Badge>Inactive</Badge>}{manage && <Button size="sm" variant="ghost" onClick={() => setEdit(h)}>Edit</Button>}</span>])} />
        )}
      </Loaded>
      <HospitalDialog value={edit} factoryId={factoryId} onClose={() => setEdit(null)} onDone={() => { setEdit(null); void list.reload(); }} />
    </Panel>
  );
}

function HospitalDialog({ value, factoryId, onClose, onDone }: { value: MedHospital | "new" | null; factoryId: string; onClose: () => void; onDone: () => void }) {
  const { busy, run } = useAction();
  const h = value && value !== "new" ? value : null;
  const init = () => ({ name: h?.name ?? "", kind: h?.kind ?? "GOVERNMENT", address: h?.address ?? "", phone: h?.phone ?? "", emergencyPhone: h?.emergencyPhone ?? "",
    distanceKm: h?.distanceKm != null ? String(h.distanceKm) : "", services: h?.services ?? "", isActive: h?.isActive ?? true });
  const [f, setF] = useState(init);
  const [key, setKey] = useState<unknown>(null);
  if (key !== value) { setKey(value); setF(init()); }
  const t = (k: "name" | "address" | "phone" | "emergencyPhone", lbl: string) => <Field label={lbl}>{({ id }) => <Input id={id} value={f[k]} onChange={(e) => setF({ ...f, [k]: e.target.value })} maxLength={200} data-testid={`hospital-${k}`} />}</Field>;
  return (
    <Modal open={value !== null} onClose={onClose} title={h ? `Edit ${h.name}` : "Add hospital"} locked={busy !== null}
      footer={<><Button variant="ghost" onClick={onClose}>Cancel</Button><Button variant="primary" disabled={busy !== null || !f.name.trim()} data-testid="hospital-save"
        onClick={async () => { if (await run("h", () => medApi.saveHospital(h?.id ?? null, { factoryId, name: f.name, kind: f.kind, address: f.address || null, phone: f.phone || null, emergencyPhone: f.emergencyPhone || null,
          distanceKm: f.distanceKm ? Number(f.distanceKm) : null, services: f.services || null, isActive: f.isActive, expectedVersion: h?.version }), "Hospital saved")) onDone(); }}>Save</Button></>}>
      <div className="grid gap-3 sm:grid-cols-2">
        {t("name", "Name")}
        <Field label="Kind">{({ id }) => <Select id={id} value={f.kind} onChange={(e) => setF({ ...f, kind: e.target.value })}><Options values={HOSPITAL_KINDS} /></Select>}</Field>
        {t("address", "Address")}{t("phone", "Phone")}{t("emergencyPhone", "Emergency phone")}
        <Field label="Distance (km)">{({ id }) => <Input id={id} type="number" min={0} step="0.1" value={f.distanceKm} onChange={(e) => setF({ ...f, distanceKm: e.target.value })} />}</Field>
      </div>
      <Field label="Services" className="mt-3">{({ id }) => <TextArea id={id} rows={2} value={f.services} onChange={(e) => setF({ ...f, services: e.target.value })} maxLength={1000} />}</Field>
      {h && <label className="mt-3 flex items-center gap-2 text-caption"><input type="checkbox" checked={f.isActive} onChange={(e) => setF({ ...f, isActive: e.target.checked })} /> Active</label>}
    </Modal>
  );
}
