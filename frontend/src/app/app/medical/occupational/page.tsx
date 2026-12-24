"use client";

// Occupational health: workplace injuries, accidents, exposures (heat,
// chemical, noise, dust), repetitive strain and near misses, with corrective
// actions. Managers and compliance see the anonymised trends only.

import Link from "next/link";
import { useState } from "react";
import { useRouter } from "next/navigation";
import { Plus } from "lucide-react";
import { RequirePermission } from "@/components/auth/RequireRole";
import { PageHeader } from "@/components/ui/PageHeader";
import { Panel } from "@/components/ui/Panel";
import { Button } from "@/components/ui/Button";
import { StatCard } from "@/components/ui/StatCard";
import { Field, FilterSelect, Select, TextArea } from "@/components/ui/Field";
import { Input } from "@/components/ui/Input";
import { Modal } from "@/components/ui/Modal";
import { Tabs, type TabItem } from "@/components/ui/Tabs";
import { DataTable } from "@/components/analytics/shared";
import { Pagination } from "@/components/access/shared";
import { Loaded } from "@/components/documents/shared";
import { CountBars, MED, NoFactory, Options, StatusBadge, WorkerCell, WorkerPicker, dhakaIso, fmtTime, useAction, useMedScope } from "@/components/medical/shared";
import { useResource } from "@/lib/useResource";
import { useCan } from "@/lib/auth";
import { P } from "@/lib/access";
import { OCCUPATIONAL_KINDS, OCCUPATIONAL_SEVERITIES, OCCUPATIONAL_STATUSES, label, medApi, type MedOccupationalListItem, type MedOccupationalTrends, type MedOrg, type MedPage, type MedWorker } from "@/lib/medical";
import { HistoryRange } from "@/components/history/HistoryRange";

const BASE = `${MED}/occupational`;
type Tab = "incidents" | "trends";

export default function OccupationalPage() {
  return (
    <RequirePermission perms={[P.MedicalOccupationalManage, P.MedicalReportsAggregate]} what="Occupational health">
      <Occupational />
    </RequirePermission>
  );
}

function Occupational() {
  const s = useMedScope(BASE);
  const manage = useCan(P.MedicalOccupationalManage);
  const items: TabItem<Tab>[] = [...(manage ? [{ id: "incidents" as Tab, label: "Incidents" }] : []), { id: "trends", label: "Trends", testId: "tab-trends" }];
  const tab = (items.find((i) => i.id === s.q.get("tab"))?.id ?? items[0].id) as Tab;
  return (
    <div className="page" data-testid="medical-occupational">
      <PageHeader eyebrow="Medical centre" title="Occupational health" description="Injuries, accidents and exposures at work, their causes and the actions that prevent them." actions={s.picker} />
      <Tabs<Tab> label="Section" value={tab} onChange={(v) => s.q.set({ tab: v })} items={items} />
      <div className="mt-3">{s.noFactory ? <NoFactory /> : s.ready && (tab === "incidents" ? <Incidents s={s} /> : <Trends factoryId={s.factoryId} />)}</div>
    </div>
  );
}

function Incidents({ s }: { s: ReturnType<typeof useMedScope> }) {
  const [open, setOpen] = useState(false);
  const list = useResource<MedPage<MedOccupationalListItem>>(medApi.occupationalPath({ factoryId: s.factoryId, kind: s.q.get("kind"), status: s.q.get("status"), from: s.q.get("from"), to: s.q.get("to"), page: s.q.page, pageSize: 25 }));
  return (
    <Panel flush title="Incidents" right={<Button size="sm" variant="primary" iconLeft={<Plus size={13} />} onClick={() => setOpen(true)} data-testid="incident-new">Record incident</Button>}>
      <div className="flex flex-wrap gap-3 p-3 border-b border-border-subtle">
        <FilterSelect label="Kind" value={s.q.get("kind")} onChange={(v) => s.q.set({ kind: v })}><Options values={OCCUPATIONAL_KINDS} empty="All" /></FilterSelect>
        <FilterSelect label="Status" value={s.q.get("status")} onChange={(v) => s.q.set({ status: v })}><Options values={OCCUPATIONAL_STATUSES} empty="All" /></FilterSelect>
            <HistoryRange from={s.q.get("from")} to={s.q.get("to")} onChange={(d) => s.q.set(d)} />
      </div>
      <Loaded res={list}>
        {(p) => (
          <>
            <DataTable testId="incident-table" columns={["Reference", "When", "Kind", "Worker", "Where", "Severity", "Status", "Days lost", "Open actions"]} empty="No incident recorded."
              rows={p.items.map((o) => [<Link key="r" className="font-mono hover:underline" href={`${BASE}/${o.id}`}>{o.reference}</Link>, fmtTime(o.occurredAt), label(o.kind), <WorkerCell key="w" worker={o.worker} />,
                [o.location, o.department].filter(Boolean).join(" · "), <StatusBadge key="sv" code={o.severity} />, <StatusBadge key="st" code={o.status} />, o.lostDays, o.openActions])} />
            <Pagination page={p.page} pageSize={p.pageSize} total={p.total} onPage={(n) => s.q.set({ page: String(n) }, false)} />
          </>
        )}
      </Loaded>
      <IncidentDialog open={open} factoryId={s.factoryId} onClose={() => setOpen(false)} />
    </Panel>
  );
}

function IncidentDialog({ open, factoryId, onClose }: { open: boolean; factoryId: string; onClose: () => void }) {
  const router = useRouter();
  const { busy, run } = useAction();
  const org = useResource<MedOrg>(open ? medApi.orgPath(factoryId) : null);
  const [worker, setWorker] = useState<MedWorker | null>(null);
  const [f, setF] = useState({ kind: "INJURY", occurredAt: "", location: "", lineId: "", departmentId: "", description: "", bodyPart: "", severity: "MINOR", lostDays: "", exposureLevel: "", exposureUnit: "" });
  const exposure = f.kind.endsWith("_EXPOSURE");
  return (
    <Modal open={open} onClose={onClose} title="Record an incident" locked={busy !== null} className="max-w-2xl" testId="incident-dialog"
      footer={<><Button variant="ghost" onClick={onClose}>Cancel</Button><Button variant="primary" disabled={busy !== null || !f.description.trim()} data-testid="incident-save"
        onClick={async () => {
          const d = await run("i", () => medApi.saveIncident(null, { factoryId, workerId: worker?.id ?? null, kind: f.kind, occurredAt: dhakaIso(f.occurredAt), location: f.location || null, lineId: f.lineId || null,
            departmentId: f.departmentId || null, description: f.description, bodyPart: f.bodyPart || null, severity: f.severity, lostDays: f.lostDays ? Number(f.lostDays) : null,
            exposureLevel: exposure && f.exposureLevel ? Number(f.exposureLevel) : null, exposureUnit: exposure ? f.exposureUnit || null : null }), "Incident recorded");
          if (d) router.push(`${BASE}/${d.summary.id}`);
        }}>Record</Button></>}>
      <div className="grid gap-3 sm:grid-cols-2">
        <Field label="Kind">{({ id }) => <Select id={id} value={f.kind} onChange={(e) => setF({ ...f, kind: e.target.value })} data-testid="incident-kind"><Options values={OCCUPATIONAL_KINDS} /></Select>}</Field>
        <Field label="Severity">{({ id }) => <Select id={id} value={f.severity} onChange={(e) => setF({ ...f, severity: e.target.value })}><Options values={OCCUPATIONAL_SEVERITIES} /></Select>}</Field>
        <Field label="When (Dhaka; empty = now)">{({ id }) => <Input id={id} type="datetime-local" value={f.occurredAt} onChange={(e) => setF({ ...f, occurredAt: e.target.value })} />}</Field>
        <Field label="Where">{({ id }) => <Input id={id} value={f.location} onChange={(e) => setF({ ...f, location: e.target.value })} maxLength={200} />}</Field>
        <Field label="Line">{({ id }) => <Select id={id} value={f.lineId} onChange={(e) => setF({ ...f, lineId: e.target.value })}><option value="">—</option>{org.data?.lines.map((l) => <option key={l.id} value={l.id}>{l.name}</option>)}</Select>}</Field>
        <Field label="Department">{({ id }) => <Select id={id} value={f.departmentId} onChange={(e) => setF({ ...f, departmentId: e.target.value })}><option value="">—</option>{org.data?.departments.map((x) => <option key={x.id} value={x.id}>{x.name}</option>)}</Select>}</Field>
        <div className="sm:col-span-2"><WorkerPicker factoryId={factoryId} value={worker} onChange={setWorker} label="Worker (empty for a near miss or a group exposure)" /></div>
        <Field label="Body part">{({ id }) => <Input id={id} value={f.bodyPart} onChange={(e) => setF({ ...f, bodyPart: e.target.value })} maxLength={100} />}</Field>
        <Field label="Days lost">{({ id }) => <Input id={id} type="number" min={0} max={365} value={f.lostDays} onChange={(e) => setF({ ...f, lostDays: e.target.value })} />}</Field>
        {exposure && <Field label="Exposure level">{({ id }) => <Input id={id} type="number" step="any" value={f.exposureLevel} onChange={(e) => setF({ ...f, exposureLevel: e.target.value })} />}</Field>}
        {exposure && <Field label="Unit">{({ id }) => <Input id={id} value={f.exposureUnit} onChange={(e) => setF({ ...f, exposureUnit: e.target.value })} placeholder="°C, dB, mg/m³" maxLength={20} />}</Field>}
      </div>
      <Field label="What happened" className="mt-3">{({ id }) => <TextArea id={id} rows={3} value={f.description} onChange={(e) => setF({ ...f, description: e.target.value })} maxLength={4000} data-testid="incident-description" />}</Field>
    </Modal>
  );
}

function Trends({ factoryId }: { factoryId: string }) {
  const [months, setMonths] = useState("12");
  const res = useResource<MedOccupationalTrends>(medApi.trendsPath({ factoryId, months }));
  return (
    <Loaded res={res}>
      {(t) => {
        const byKind = Object.entries(t.byMonthAndKind.reduce<Record<string, number>>((a, r) => ({ ...a, [r.key]: (a[r.key] ?? 0) + r.count }), {})).map(([key, count]) => ({ key, count }));
        const byMonth = Object.entries(t.byMonthAndKind.reduce<Record<string, number>>((a, r) => ({ ...a, [r.period]: (a[r.period] ?? 0) + r.count }), {})).sort().map(([key, count]) => ({ key, count }));
        return (
          <div className="space-y-4" data-testid="occupational-trends">
            <div className="flex items-center justify-between gap-3">
              <p className="text-caption text-fg-tertiary">Anonymised: groups under {t.suppressedBelow} are folded into &quot;Other&quot; or left out.</p>
              <FilterSelect label="Period" value={months} onChange={setMonths}><option value="3">3 months</option><option value="6">6 months</option><option value="12">12 months</option><option value="24">24 months</option></FilterSelect>
            </div>
            <div className="grid gap-3 sm:grid-cols-3">
              <StatCard label="Days lost" value={t.lostDays} />
              <StatCard label="Open corrective actions" value={t.openActions} tone={t.openActions > 0 ? "warn" : "good"} />
              <StatCard label="Overdue actions" value={t.overdueActions} tone={t.overdueActions > 0 ? "bad" : "good"} />
            </div>
            <div className="grid gap-4 lg:grid-cols-3">
              <Panel title="By month"><CountBars rows={byMonth} /></Panel>
              <Panel title="By kind"><CountBars rows={byKind} /></Panel>
              <Panel title="By department"><CountBars rows={t.byDepartment.map((r) => ({ key: r.key, count: r.count }))} /></Panel>
            </div>
            <Panel title="By severity"><CountBars rows={t.bySeverity.map((r) => ({ key: r.key, count: r.count }))} /></Panel>
          </div>
        );
      }}
    </Loaded>
  );
}
