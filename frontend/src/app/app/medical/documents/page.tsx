"use client";

// Medical documents: generated registers and reports, record documents
// (consultation summary, prescription, referral form, accident report,
// checkup and awareness reports) and uploaded attachments. Each type has its
// own readers; the list only shows what the caller may read.

import Link from "next/link";
import { useState } from "react";
import { useRouter } from "next/navigation";
import { FilePlus2 } from "lucide-react";
import { RequirePermission } from "@/components/auth/RequireRole";
import { PageHeader } from "@/components/ui/PageHeader";
import { Panel } from "@/components/ui/Panel";
import { Button } from "@/components/ui/Button";
import { Callout } from "@/components/ui/Callout";
import { Field, FilterSelect, Select } from "@/components/ui/Field";
import { Input } from "@/components/ui/Input";
import { Modal } from "@/components/ui/Modal";
import { DataTable } from "@/components/analytics/shared";
import { Pagination } from "@/components/access/shared";
import { Loaded } from "@/components/documents/shared";
import { MED, NoFactory, StatusBadge, WorkerCell, fmtDay, fmtTime, todayDhaka, useAction, useMedScope } from "@/components/medical/shared";
import { useResource } from "@/lib/useResource";
import { P } from "@/lib/access";
import { label, medApi, type MedDocumentListItem, type MedDocumentType, type MedPage } from "@/lib/medical";
import { HistoryRange } from "@/components/history/HistoryRange";

const BASE = `${MED}/documents`;
const DOC_PERMS = [P.MedicalRecordsView, P.MedicalPharmacyDispense, P.MedicalEmergencyRespond, P.MedicalOccupationalManage, P.MedicalReferralsManage, P.MedicalAwarenessManage, P.MedicalDocumentsApprove];

export default function MedicalDocumentsPage() {
  return (
    <RequirePermission perms={DOC_PERMS} what="Medical documents">
      <Documents />
    </RequirePermission>
  );
}

function Documents() {
  const s = useMedScope(BASE);
  const types = useResource<MedDocumentType[]>(medApi.docTypesPath);
  const [open, setOpen] = useState(false);
  const list = useResource<MedPage<MedDocumentListItem>>(s.ready ? medApi.documentsPath({ factoryId: s.factoryId, kind: s.q.get("kind"), status: s.q.get("status"), from: s.q.get("from"), to: s.q.get("to"), page: s.q.page, pageSize: 25 }) : null);
  const periodTypes = (types.data ?? []).filter((t) => t.period && t.canCreate);
  return (
    <div className="page" data-testid="medical-documents">
      <PageHeader eyebrow="Medical centre" title="Medical documents" description="Registers, reports and forms as PDF, with revisions and approval. Files are stored privately and every opening is logged."
        actions={<>{s.picker}{periodTypes.length > 0 && <Button variant="primary" iconLeft={<FilePlus2 size={14} />} onClick={() => setOpen(true)} data-testid="doc-generate">Generate register / report</Button>}</>} />
      {s.noFactory ? <NoFactory /> : (
        <Panel flush>
          <div className="flex flex-wrap gap-3 p-3 border-b border-border-subtle">
            <FilterSelect label="Type" value={s.q.get("kind")} onChange={(v) => s.q.set({ kind: v })}><option value="">All</option>{types.data?.map((t) => <option key={t.code} value={t.code}>{t.name}</option>)}</FilterSelect>
            <FilterSelect label="Status" value={s.q.get("status")} onChange={(v) => s.q.set({ status: v })}><option value="">All</option>{["DRAFT", "SUBMITTED", "APPROVED", "REJECTED"].map((x) => <option key={x} value={x}>{label(x)}</option>)}</FilterSelect>
            <HistoryRange from={s.q.get("from")} to={s.q.get("to")} onChange={(d) => s.q.set(d)} />
          </div>
          <Loaded res={list}>
            {(p) => (
              <>
                <DataTable testId="doc-table" columns={["Reference", "Document", "Type", "Worker / period", "Status", "Rev.", "Created"]} empty="No document you can read."
                  rows={p.items.map((d) => [<Link key="r" className="font-mono hover:underline" href={`${BASE}/${d.id}`}>{d.reference}</Link>, d.title, d.kindName,
                    d.worker ? <WorkerCell key="w" worker={d.worker} /> : d.periodFrom ? `${fmtDay(d.periodFrom)} – ${fmtDay(d.periodTo)}` : null,
                    <StatusBadge key="s" code={d.status} />, d.currentRevision, `${fmtTime(d.createdAt)} · ${d.createdByEmail}`])} />
                <Pagination page={p.page} pageSize={p.pageSize} total={p.total} onPage={(n) => s.q.set({ page: String(n) }, false)} />
              </>
            )}
          </Loaded>
        </Panel>
      )}
      {s.ready && <GenerateDialog open={open} factoryId={s.factoryId} types={periodTypes} onClose={() => setOpen(false)} />}
    </div>
  );
}

function GenerateDialog({ open, factoryId, types, onClose }: { open: boolean; factoryId: string; types: MedDocumentType[]; onClose: () => void }) {
  const router = useRouter();
  const { busy, run } = useAction();
  const today = todayDhaka();
  const [kind, setKind] = useState("");
  const [from, setFrom] = useState(`${today.slice(0, 8)}01`);
  const [to, setTo] = useState(today);
  const t = types.find((x) => x.code === kind);
  return (
    <Modal open={open} onClose={onClose} title="Generate a register or report" locked={busy !== null} testId="doc-generate-dialog"
      footer={<><Button variant="ghost" onClick={onClose}>Cancel</Button><Button variant="primary" disabled={busy !== null || !kind || !from || !to} data-testid="doc-generate-save"
        onClick={async () => { const d = await run("g", () => medApi.generate({ factoryId, kind, from, to }), "Document generated"); if (d) router.push(`${BASE}/${d.document.id}`); }}>Generate PDF</Button></>}>
      <div className="space-y-3">
        <Field label="Type">{({ id }) => <Select id={id} value={kind} onChange={(e) => setKind(e.target.value)} data-testid="doc-kind"><option value="">Choose…</option>{types.map((x) => <option key={x.code} value={x.code}>{x.name}</option>)}</Select>}</Field>
        {t && <p className="text-caption text-fg-secondary">{t.description}</p>}
        <div className="grid gap-3 sm:grid-cols-2">
          <Field label="From">{({ id }) => <Input id={id} type="date" value={from} onChange={(e) => setFrom(e.target.value)} />}</Field>
          <Field label="To">{({ id }) => <Input id={id} type="date" value={to} onChange={(e) => setTo(e.target.value)} />}</Field>
        </div>
        <Callout tone="info" title="Record documents">Consultation summaries, prescriptions, referral forms, accident and checkup reports are made from their record&apos;s page.</Callout>
      </div>
    </Modal>
  );
}
