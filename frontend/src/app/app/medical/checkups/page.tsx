"use client";

// Health checkup campaigns: annual checks and screenings (BP, eye, anaemia…).

import Link from "next/link";
import { useState } from "react";
import { useRouter } from "next/navigation";
import { Plus } from "lucide-react";
import { HistoryRange } from "@/components/history/HistoryRange";
import { RequirePermission } from "@/components/auth/RequireRole";
import { PageHeader } from "@/components/ui/PageHeader";
import { Panel } from "@/components/ui/Panel";
import { Button } from "@/components/ui/Button";
import { Field, FilterSelect, Select, TextArea } from "@/components/ui/Field";
import { Input } from "@/components/ui/Input";
import { Modal } from "@/components/ui/Modal";
import { DataTable } from "@/components/analytics/shared";
import { Loaded } from "@/components/documents/shared";
import { MED, NoFactory, Options, StatusBadge, fmtDay, todayDhaka, useAction, useMedScope } from "@/components/medical/shared";
import { useResource } from "@/lib/useResource";
import { useCan } from "@/lib/auth";
import { P } from "@/lib/access";
import { CAMPAIGN_KINDS, label, medApi, type MedCampaign } from "@/lib/medical";

const BASE = `${MED}/checkups`;

export default function CheckupsPage() {
  return (
    <RequirePermission perms={[P.MedicalCheckupsManage, P.MedicalRecordsView]} what="Health checkups">
      <Checkups />
    </RequirePermission>
  );
}

function Checkups() {
  const s = useMedScope(BASE);
  const manage = useCan(P.MedicalCheckupsManage);
  const [open, setOpen] = useState(false);
  const list = useResource<MedCampaign[]>(s.ready ? medApi.campaignsPath({ factoryId: s.factoryId, status: s.q.get("status"), from: s.q.get("from"), to: s.q.get("to") }) : null);
  return (
    <div className="page" data-testid="medical-checkups">
      <PageHeader eyebrow="Medical centre" title="Health checkups" description="Plan a campaign, add workers by department or line, record measurements and review the results."
        actions={<>{s.picker}{manage && <Button variant="primary" iconLeft={<Plus size={14} />} onClick={() => setOpen(true)} data-testid="campaign-new">New campaign</Button>}</>} />
      {s.noFactory ? <NoFactory /> : (
        <Panel flush>
          <div className="p-3 border-b border-border-subtle flex flex-wrap items-center gap-3">
            <FilterSelect label="Status" value={s.q.get("status")} onChange={(v) => s.q.set({ status: v })}><Options values={["PLANNED", "IN_PROGRESS", "COMPLETED", "CANCELLED"]} empty="All" /></FilterSelect>
            <HistoryRange from={s.q.get("from")} to={s.q.get("to")} onChange={(d) => s.q.set(d)} label="Dates" testId="campaigns-range" ahead />
          </div>
          <Loaded res={list}>
            {(rows) => (
              <DataTable testId="campaign-table" columns={["Campaign", "Kind", "Dates", "Status", "Scheduled", "Measured", "Reviewed", "Absent", "Needs follow-up"]} empty={s.q.get("from") || s.q.get("to") || s.q.get("status") ? "No campaign matches." : "No campaign yet."}
                rows={rows.map((c) => [<Link key="t" className="hover:underline font-medium" href={`${BASE}/${c.id}`}>{c.title}</Link>, label(c.kind), `${fmtDay(c.startDate)} – ${fmtDay(c.endDate)}`,
                  <StatusBadge key="s" code={c.status} />, c.scheduled, c.measured, c.reviewed, c.absent, c.needsFollowUp])} />
            )}
          </Loaded>
        </Panel>
      )}
      {s.ready && <CampaignDialog open={open} factoryId={s.factoryId} onClose={() => setOpen(false)} />}
    </div>
  );
}

function CampaignDialog({ open, factoryId, onClose }: { open: boolean; factoryId: string; onClose: () => void }) {
  const router = useRouter();
  const { busy, run } = useAction();
  const [f, setF] = useState({ title: "", kind: "GENERAL", description: "", startDate: todayDhaka(), endDate: todayDhaka() });
  return (
    <Modal open={open} onClose={onClose} title="New checkup campaign" locked={busy !== null} testId="campaign-dialog"
      footer={<><Button variant="ghost" onClick={onClose}>Cancel</Button><Button variant="primary" disabled={busy !== null || !f.title.trim()} data-testid="campaign-save"
        onClick={async () => { const d = await run("c", () => medApi.saveCampaign(null, { factoryId, ...f, description: f.description || null }), "Campaign created"); if (d) router.push(`${BASE}/${d.campaign.id}`); }}>Create</Button></>}>
      <div className="space-y-3">
        <Field label="Title">{({ id }) => <Input id={id} value={f.title} onChange={(e) => setF({ ...f, title: e.target.value })} maxLength={200} placeholder="Annual health check 2026" data-testid="campaign-title" />}</Field>
        <Field label="Kind">{({ id }) => <Select id={id} value={f.kind} onChange={(e) => setF({ ...f, kind: e.target.value })}><Options values={CAMPAIGN_KINDS} /></Select>}</Field>
        <div className="grid gap-3 sm:grid-cols-2">
          <Field label="Start">{({ id }) => <Input id={id} type="date" value={f.startDate} onChange={(e) => setF({ ...f, startDate: e.target.value })} />}</Field>
          <Field label="End">{({ id }) => <Input id={id} type="date" value={f.endDate} onChange={(e) => setF({ ...f, endDate: e.target.value })} />}</Field>
        </div>
        <Field label="Description">{({ id }) => <TextArea id={id} rows={2} value={f.description} onChange={(e) => setF({ ...f, description: e.target.value })} maxLength={2000} />}</Field>
      </div>
    </Modal>
  );
}
