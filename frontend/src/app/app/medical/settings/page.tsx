"use client";

// Medical centre settings (clinic hours, appointment length, expiry alert
// window, emergency phones, nearest hospital and the manual fallback
// procedure) and the medical access log: who opened or changed which record.

import { useEffect, useState } from "react";
import { RequirePermission } from "@/components/auth/RequireRole";
import { PageHeader } from "@/components/ui/PageHeader";
import { Panel } from "@/components/ui/Panel";
import { Button } from "@/components/ui/Button";
import { Callout } from "@/components/ui/Callout";
import { Field, Select, TextArea } from "@/components/ui/Field";
import { Input } from "@/components/ui/Input";
import { Tabs, type TabItem } from "@/components/ui/Tabs";
import { DataTable } from "@/components/analytics/shared";
import { Pagination } from "@/components/access/shared";
import { SearchBox } from "@/components/attendance/shared";
import { Loaded } from "@/components/documents/shared";
import { FallbackCard, MED, NoFactory, WorkerCell, fmtTime, useAction, useMedScope } from "@/components/medical/shared";
import { useResource } from "@/lib/useResource";
import { useCan } from "@/lib/auth";
import { P } from "@/lib/access";
import { medApi, type MedAiStatus, type MedAuditEntry, type MedHospital, type MedPage, type MedSettings } from "@/lib/medical";
import { HistoryRange } from "@/components/history/HistoryRange";

type Tab = "settings" | "access";

export default function MedicalSettingsPage() {
  return (
    <RequirePermission perms={[P.MedicalView]} what="Medical settings">
      <SettingsPage />
    </RequirePermission>
  );
}

function SettingsPage() {
  const s = useMedScope(`${MED}/settings`);
  const audit = useCan(P.MedicalAuditView);
  const items: TabItem<Tab>[] = [{ id: "settings", label: "Settings" }, ...(audit ? [{ id: "access" as Tab, label: "Access log", testId: "tab-access" }] : [])];
  const tab = (items.find((i) => i.id === s.q.get("tab"))?.id ?? "settings") as Tab;
  return (
    <div className="page" data-testid="medical-settings">
      <PageHeader eyebrow="Medical centre" title="Medical settings" description="How the medical centre runs, and who has opened medical records." actions={s.picker} />
      <Tabs<Tab> label="Section" value={tab} onChange={(v) => s.q.set({ tab: v })} items={items} />
      <div className="mt-3">{s.noFactory ? <NoFactory /> : s.ready && (tab === "settings" ? <SettingsForm factoryId={s.factoryId} /> : <AccessLog factoryId={s.factoryId} />)}</div>
    </div>
  );
}

function SettingsForm({ factoryId }: { factoryId: string }) {
  const manage = useCan(P.MedicalSettingsManage);
  const res = useResource<MedSettings>(medApi.settingsPath(factoryId));
  const hospitals = useResource<MedHospital[]>(manage ? medApi.hospitalsPath({ factoryId }) : null);
  const fallback = useResource<{ ambulancePhone?: string | null }>(medApi.fallbackPath(factoryId));
  const ai = useResource<MedAiStatus>(medApi.aiStatusPath);
  const { busy, run } = useAction();
  const init = (x: MedSettings | null) => ({
    clinicOpensAt: x?.clinicOpensAt ?? "", clinicClosesAt: x?.clinicClosesAt ?? "", appointmentMinutes: String(x?.appointmentMinutes ?? 15), expiryAlertDays: String(x?.expiryAlertDays ?? 60),
    ambulancePhone: x?.ambulancePhone ?? "", medicalCentrePhone: x?.medicalCentrePhone ?? "", nearestHospitalId: x?.nearestHospitalId ?? "", emergencyFallback: x?.emergencyFallback ?? ""
  });
  const [f, setF] = useState(init(null));
  useEffect(() => setF(init(res.data)), [res.data]);
  const text = (k: "clinicOpensAt" | "clinicClosesAt" | "ambulancePhone" | "medicalCentrePhone", lbl: string, type = "text") => (
    <Field label={lbl}>{({ id }) => <Input id={id} type={type} value={f[k]} disabled={!manage} onChange={(e) => setF({ ...f, [k]: e.target.value })} maxLength={40} data-testid={`set-${k}`} />}</Field>
  );
  return (
    <div className="grid gap-4 lg:grid-cols-3">
      <Loaded res={res}>
        {(x) => (
          <Panel title="Medical centre" className="lg:col-span-2" testId="settings-form"
            right={manage ? <Button size="sm" variant="primary" disabled={busy !== null} data-testid="settings-save"
              onClick={async () => { const r = await run("s", () => medApi.saveSettings({ factoryId, clinicOpensAt: f.clinicOpensAt || null, clinicClosesAt: f.clinicClosesAt || null,
                appointmentMinutes: Number(f.appointmentMinutes) || 15, expiryAlertDays: Number(f.expiryAlertDays) || 60, ambulancePhone: f.ambulancePhone || null, medicalCentrePhone: f.medicalCentrePhone || null,
                nearestHospitalId: f.nearestHospitalId || null, emergencyFallback: f.emergencyFallback || null, expectedVersion: x.version }), "Settings saved"); if (r) { res.setData(r); void fallback.reload(); } }}>Save</Button> : undefined}>
            {!manage && <Callout tone="info" title="Read only">Only the medical admin or an administrator changes these settings.</Callout>}
            <div className="grid gap-3 sm:grid-cols-2 mt-2">
              {text("clinicOpensAt", "Clinic opens", "time")}{text("clinicClosesAt", "Clinic closes", "time")}
              <Field label="Appointment length (minutes)">{({ id }) => <Input id={id} type="number" min={5} max={120} disabled={!manage} value={f.appointmentMinutes} onChange={(e) => setF({ ...f, appointmentMinutes: e.target.value })} />}</Field>
              <Field label="Expiry alert (days before)">{({ id }) => <Input id={id} type="number" min={7} max={365} disabled={!manage} value={f.expiryAlertDays} onChange={(e) => setF({ ...f, expiryAlertDays: e.target.value })} />}</Field>
              {text("ambulancePhone", "Ambulance phone")}{text("medicalCentrePhone", "Medical centre phone")}
              <Field label="Nearest hospital" className="sm:col-span-2">{({ id }) => (
                <Select id={id} value={f.nearestHospitalId} disabled={!manage} onChange={(e) => setF({ ...f, nearestHospitalId: e.target.value })}>
                  <option value="">—</option>{(hospitals.data ?? []).map((h) => <option key={h.id} value={h.id}>{h.name}</option>)}
                  {!manage && x.nearestHospitalId && <option value={x.nearestHospitalId}>(set)</option>}
                </Select>
              )}</Field>
            </div>
            <Field label="Manual emergency procedure (shown when the system is down)" className="mt-3">{({ id }) => <TextArea id={id} rows={5} disabled={!manage} value={f.emergencyFallback} onChange={(e) => setF({ ...f, emergencyFallback: e.target.value })} maxLength={4000} data-testid="set-fallback" />}</Field>
            {x.updatedAt && <p className="mt-2 text-caption text-fg-tertiary">Last changed {fmtTime(x.updatedAt)} by {x.updatedByEmail}</p>}
          </Panel>
        )}
      </Loaded>
      <div className="space-y-4">
        <FallbackCard fallback={fallback.data} />
        <Panel title="AI assistance">
          {ai.data ? (ai.data.configured ? <p className="text-caption">Available ({ai.data.provider} / {ai.data.model}). Drafts only: visit summaries and awareness content. It never diagnoses, prescribes or decides fitness for work.</p>
            : <p className="text-caption text-fg-tertiary">Not configured{ai.data.reason ? `: ${ai.data.reason}` : ""}.</p>) : <p className="text-caption text-fg-tertiary">…</p>}
        </Panel>
      </div>
    </div>
  );
}

function AccessLog({ factoryId }: { factoryId: string }) {
  const [action, setAction] = useState("");
  const [range, setRange] = useState({ from: "", to: "" });
  const [page, setPage] = useState(1);
  const res = useResource<MedPage<MedAuditEntry>>(medApi.auditPath({ factoryId, action, ...range, page, pageSize: 50 }));
  return (
    <Panel flush title="Medical access log" subtitle="Append-only. Opening a profile, a visit or a document is recorded here.">
      <div className="flex flex-wrap items-center gap-3 p-3 border-b border-border-subtle"><SearchBox value={action} onChange={(v) => { setAction(v); setPage(1); }} placeholder="Action, e.g. profile.viewed" label="Filter by action" /><HistoryRange from={range.from} to={range.to} onChange={(d) => { setRange(d); setPage(1); }} /></div>
      <Loaded res={res}>
        {(p) => (
          <>
            <DataTable testId="audit-table" columns={["When", "Who", "Role", "Action", "Record", "Worker", "Change", "Detail"]} empty="Nothing recorded."
              rows={p.items.map((a) => [fmtTime(a.occurredAt), a.actorEmail || "(anonymous)", a.actorRole, a.action, a.entityType, a.worker ? <WorkerCell key="w" worker={a.worker} /> : null,
                a.fromState || a.toState ? `${a.fromState ?? "—"} → ${a.toState ?? "—"}` : null, a.detail])} />
            <Pagination page={p.page} pageSize={p.pageSize} total={p.total} onPage={setPage} />
          </>
        )}
      </Loaded>
    </Panel>
  );
}
