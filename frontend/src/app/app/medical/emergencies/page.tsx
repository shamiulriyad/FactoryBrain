"use client";

// Medical emergencies. Anyone allowed to report (supervisors, security, HR,
// the medical team) can raise one; reporters follow only their own, the
// medical responders see all of the factory's, live over /hubs/medical with
// polling as the fallback. The manual procedure card is always on the page.

import Link from "next/link";
import { useEffect, useState } from "react";
import { useRouter, useSearchParams } from "next/navigation";
import { Siren } from "lucide-react";
import { RequirePermission } from "@/components/auth/RequireRole";
import { PageHeader } from "@/components/ui/PageHeader";
import { Panel } from "@/components/ui/Panel";
import { Button } from "@/components/ui/Button";
import { Callout } from "@/components/ui/Callout";
import { Field, FilterSelect, Select, TextArea } from "@/components/ui/Field";
import { Input } from "@/components/ui/Input";
import { Modal } from "@/components/ui/Modal";
import { DataTable } from "@/components/analytics/shared";
import { Pagination } from "@/components/access/shared";
import { Loaded } from "@/components/documents/shared";
import { FallbackCard, MED, NoFactory, Options, StatusBadge, WorkerCell, WorkerPicker, fmtTime, useAction, useMedScope } from "@/components/medical/shared";
import { useResource } from "@/lib/useResource";
import { useCan } from "@/lib/auth";
import { P } from "@/lib/access";
import { EMERGENCY_TYPES, label, medApi, type MedEmergencyListItem, type MedFallback, type MedOrg, type MedPage, type MedWorker } from "@/lib/medical";
import { useMedicalHub } from "@/lib/useMedicalHub";
import { useToast } from "@/components/ui/Toast";
import { HistoryRange } from "@/components/history/HistoryRange";

const BASE = `${MED}/emergencies`;

export default function EmergenciesPage() {
  return (
    <RequirePermission perms={[P.MedicalEmergencyReport, P.MedicalEmergencyRespond]} what="Medical emergencies">
      <Emergencies />
    </RequirePermission>
  );
}

function Emergencies() {
  const s = useMedScope(BASE);
  const respond = useCan(P.MedicalEmergencyRespond);
  const report = useCan(P.MedicalEmergencyReport);
  const toast = useToast();
  const search = useSearchParams();
  const view = s.q.get("view") || "active";
  const list = useResource<MedPage<MedEmergencyListItem>>(
    s.ready ? medApi.emergenciesPath({ factoryId: s.factoryId, active: view === "active", from: s.q.get("from"), to: s.q.get("to"), page: s.q.page, pageSize: 25 }) : null,
    { pollMs: respond ? 30_000 : 60_000 }
  );
  const fallback = useResource<MedFallback>(s.ready ? medApi.fallbackPath(s.factoryId) : null);
  const hub = useMedicalHub((p) => {
    if (p.factoryId === s.factoryId && p.change === "reported") toast.push({ title: `Emergency ${p.reference}: ${label(p.emergencyType)}`, description: p.location, tone: "error" });
    void list.reload();
  }, respond);
  const [open, setOpen] = useState(false);
  useEffect(() => {
    if (search?.get("report") === "1" && report) setOpen(true);
  }, [search, report]);

  return (
    <div className="page" data-testid="medical-emergencies">
      <PageHeader
        eyebrow="Medical centre"
        title="Medical emergencies"
        description={respond ? "Every emergency of the factory. New reports arrive live and are also sent as notifications." : "Raise an emergency so the medical team is alerted at once. You see the emergencies you reported."}
        actions={
          <>
            {s.picker}
            <FilterSelect label="Show" value={view} onChange={(v) => s.q.set(v === "all" ? { view: v } : { view: v, from: null, to: null })} testId="em-view">
              <option value="active">Active</option>
              <option value="all">All</option>
            </FilterSelect>
            {view === "all" && <HistoryRange from={s.q.get("from")} to={s.q.get("to")} onChange={(d) => s.q.set(d)} label="Reported" />}
            {report && <Button variant="danger" iconLeft={<Siren size={14} />} onClick={() => setOpen(true)} data-testid="em-report">Report emergency</Button>}
          </>
        }
        meta={respond ? <span className="text-caption text-fg-tertiary" data-testid="em-live">Live: {hub.state}{hub.state !== "live" ? " (the list refreshes every 30 s)" : ""}</span> : undefined}
      />
      {s.noFactory ? <NoFactory /> : (
        <div className="grid gap-4 lg:grid-cols-3">
          <div className="lg:col-span-2">
            <Panel title={view === "active" ? "Active emergencies" : "All emergencies"} flush>
              <Loaded res={list}>
                {(p) => (
                  <>
                    <DataTable testId="em-table" columns={["Reference", "Person", "Where", "Type", "Severity", "Status", "Reported", "Acknowledged in"]} empty={view === "active" ? "No active emergency." : "No emergency recorded."}
                      rows={p.items.map((e) => [
                        <Link key="r" className="font-mono hover:underline" href={`${BASE}/${e.id}`}>{e.reference}</Link>,
                        e.worker ? <WorkerCell worker={e.worker} /> : e.personDescription, e.location, label(e.emergencyType),
                        <StatusBadge key="sv" code={e.severity} />, <StatusBadge key="st" code={e.status} />, fmtTime(e.reportedAt),
                        e.minutesToAcknowledge != null ? `${e.minutesToAcknowledge} min` : "—"
                      ])} />
                    <Pagination page={p.page} pageSize={p.pageSize} total={p.total} onPage={(n) => s.q.set({ page: String(n) }, false)} />
                  </>
                )}
              </Loaded>
            </Panel>
          </div>
          <FallbackCard fallback={fallback.data} />
        </div>
      )}
      {s.ready && <ReportDialog open={open} factoryId={s.factoryId} onClose={() => setOpen(false)} />}
    </div>
  );
}

function ReportDialog({ open, factoryId, onClose }: { open: boolean; factoryId: string; onClose: () => void }) {
  const router = useRouter();
  const { busy, run } = useAction();
  const org = useResource<MedOrg>(open ? medApi.orgPath(factoryId) : null);
  const [worker, setWorker] = useState<MedWorker | null>(null);
  const [f, setF] = useState({ personDescription: "", lineId: "", location: "", emergencyType: "INJURY", description: "", reporterPhone: "" });
  const set = (k: keyof typeof f) => (e: { target: { value: string } }) => setF({ ...f, [k]: e.target.value });

  async function submit() {
    const r = await run("report", () => medApi.reportEmergency({
      factoryId, workerId: worker?.id ?? null, personDescription: worker ? null : f.personDescription || null, lineId: f.lineId || null,
      location: f.location, emergencyType: f.emergencyType, description: f.description || null, reporterPhone: f.reporterPhone || null
    }), "Emergency reported. The medical team has been alerted.");
    if (r) {
      onClose();
      router.push(`${BASE}/${r.summary.id}`);
    }
  }

  return (
    <Modal open={open} onClose={onClose} title="Report a medical emergency" description="Say who and where first. Call the medical centre too if you can." locked={busy !== null} testId="em-report-dialog"
      footer={<><Button variant="ghost" onClick={onClose}>Cancel</Button><Button variant="danger" disabled={busy !== null || !f.location.trim() || (!worker && !f.personDescription.trim())} onClick={submit} data-testid="em-report-submit">Alert the medical team</Button></>}>
      <div className="space-y-3">
        <WorkerPicker factoryId={factoryId} value={worker} onChange={setWorker} label="Worker (if known)" testId="em-worker" />
        {!worker && <Field label="Or describe the person" hint="e.g. visitor, female, about 30">{({ id }) => <Input id={id} value={f.personDescription} onChange={set("personDescription")} maxLength={200} data-testid="em-person" />}</Field>}
        <div className="grid gap-3 sm:grid-cols-2">
          <Field label="Kind of emergency">{({ id }) => <Select id={id} value={f.emergencyType} onChange={set("emergencyType")} data-testid="em-type"><Options values={EMERGENCY_TYPES} /></Select>}</Field>
          <Field label="Line (optional)">{({ id }) => <Select id={id} value={f.lineId} onChange={set("lineId")}><option value="">—</option>{org.data?.lines.map((l) => <option key={l.id} value={l.id}>{l.name}</option>)}</Select>}</Field>
        </div>
        <Field label="Where exactly">{({ id }) => <Input id={id} value={f.location} onChange={set("location")} placeholder="Floor, line, section" maxLength={200} data-testid="em-location" />}</Field>
        <Field label="What happened (optional)">{({ id }) => <TextArea id={id} rows={2} value={f.description} onChange={set("description")} maxLength={1000} />}</Field>
        <Field label="Your phone (optional)">{({ id }) => <Input id={id} value={f.reporterPhone} onChange={set("reporterPhone")} maxLength={30} />}</Field>
        {org.error && <Callout tone="warning" title="Lines not loaded">You can still report without choosing a line.</Callout>}
      </div>
    </Modal>
  );
}
