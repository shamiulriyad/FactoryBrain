"use client";

// Prescriptions register. Nurses draft, only prescribers (doctor, medical
// officer) finalise; the medicine store sees finalised prescriptions to
// dispense, never the diagnosis behind them.

import Link from "next/link";
import { useState } from "react";
import { useRouter } from "next/navigation";
import { Plus } from "lucide-react";
import { RequirePermission } from "@/components/auth/RequireRole";
import { PageHeader } from "@/components/ui/PageHeader";
import { Panel } from "@/components/ui/Panel";
import { Button } from "@/components/ui/Button";
import { FilterSelect, Field, TextArea } from "@/components/ui/Field";
import { Modal } from "@/components/ui/Modal";
import { DataTable } from "@/components/analytics/shared";
import { Pagination } from "@/components/access/shared";
import { Loaded } from "@/components/documents/shared";
import { MED, NoFactory, Options, PrivacyNote, StatusBadge, WorkerCell, WorkerPicker, fmtTime, useAction, useMedScope } from "@/components/medical/shared";
import { ItemsEditor, blankItem, toItemWrites, type ItemDraft } from "@/components/medical/forms";
import { useResource } from "@/lib/useResource";
import { useCan } from "@/lib/auth";
import { P } from "@/lib/access";
import { PRESCRIPTION_STATUSES, medApi, type MedPage, type MedPrescriptionListItem, type MedWorker } from "@/lib/medical";
import { HistoryRange } from "@/components/history/HistoryRange";

const BASE = `${MED}/prescriptions`;

export default function PrescriptionsPage() {
  return (
    <RequirePermission perms={[P.MedicalRecordsView, P.MedicalPharmacyDispense]} what="Prescriptions">
      <Prescriptions />
    </RequirePermission>
  );
}

function Prescriptions() {
  const s = useMedScope(BASE);
  const canDraft = useCan(P.MedicalRecordsManage, P.MedicalPrescribe);
  const [open, setOpen] = useState(false);
  const list = useResource<MedPage<MedPrescriptionListItem>>(s.ready ? medApi.prescriptionsPath({ factoryId: s.factoryId, status: s.q.get("status"), from: s.q.get("from"), to: s.q.get("to"), page: s.q.page, pageSize: 25 }) : null);
  return (
    <div className="page" data-testid="medical-prescriptions">
      <PageHeader eyebrow="Medical centre" title="Prescriptions" description="Drafted by the medical team, finalised by a prescriber, dispensed by the medicine store."
        actions={<>{s.picker}{canDraft && <Button variant="primary" iconLeft={<Plus size={14} />} onClick={() => setOpen(true)} data-testid="rx-new">New prescription</Button>}</>} meta={<PrivacyNote />} />
      {s.noFactory ? <NoFactory /> : (
        <Panel flush>
          <div className="flex flex-wrap items-center gap-3 p-3 border-b border-border-subtle">
            <FilterSelect label="Status" value={s.q.get("status")} onChange={(v) => s.q.set({ status: v })}><Options values={PRESCRIPTION_STATUSES} empty="All" /></FilterSelect>
            <HistoryRange from={s.q.get("from")} to={s.q.get("to")} onChange={(d) => s.q.set(d)} />
          </div>
          <Loaded res={list}>
            {(p) => (
              <>
                <DataTable testId="rx-table" columns={["Reference", "Worker", "Status", "Items", "Visit", "Prescriber", "Created", "Finalised"]} empty="No prescription."
                  rows={p.items.map((x) => [
                    <Link key="r" className="font-mono hover:underline" href={`${BASE}/${x.id}`}>{x.reference}</Link>, <WorkerCell key="w" worker={x.worker} />, <StatusBadge key="s" code={x.status} />, x.items,
                    x.visitId ? <Link key="v" className="font-mono hover:underline" href={`${MED}/visits/${x.visitId}`}>{x.visitReference}</Link> : null, x.prescriberEmail, fmtTime(x.createdAt), fmtTime(x.finalizedAt)
                  ])} />
                <Pagination page={p.page} pageSize={p.pageSize} total={p.total} onPage={(n) => s.q.set({ page: String(n) }, false)} />
              </>
            )}
          </Loaded>
        </Panel>
      )}
      {s.ready && <NewPrescription open={open} factoryId={s.factoryId} onClose={() => setOpen(false)} />}
    </div>
  );
}

function NewPrescription({ open, factoryId, onClose }: { open: boolean; factoryId: string; onClose: () => void }) {
  const router = useRouter();
  const { busy, run } = useAction();
  const [worker, setWorker] = useState<MedWorker | null>(null);
  const [items, setItems] = useState<ItemDraft[]>([blankItem()]);
  const [notes, setNotes] = useState("");
  return (
    <Modal open={open} onClose={onClose} title="New prescription" description="Usually written from the visit. Saved as a draft." locked={busy !== null} className="max-w-3xl"
      footer={<><Button variant="ghost" onClick={onClose}>Cancel</Button><Button variant="primary" disabled={busy !== null || !worker} data-testid="rx-new-save"
        onClick={async () => {
          if (!worker) return;
          const p = await run("n", () => medApi.createPrescription({ factoryId, workerId: worker.id, notes: notes.trim() || null, items: toItemWrites(items) }), "Prescription drafted");
          if (p) router.push(`${BASE}/${p.id}`);
        }}>Save draft</Button></>}>
      <div className="space-y-3">
        <WorkerPicker factoryId={factoryId} value={worker} onChange={setWorker} />
        <ItemsEditor factoryId={factoryId} items={items} onChange={setItems} />
        <Field label="Notes (optional)">{({ id }) => <TextArea id={id} rows={2} value={notes} onChange={(e) => setNotes(e.target.value)} maxLength={1000} />}</Field>
      </div>
    </Modal>
  );
}
