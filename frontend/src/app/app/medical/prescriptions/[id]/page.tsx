"use client";

// One prescription: lines with stock, allergy warning, editing while draft,
// finalisation by a prescriber (the allergy warning must be acknowledged),
// cancellation, a printable view and dispensing from stock (earliest expiry
// first; the server picks the batches and refuses more than prescribed).

import Link from "next/link";
import { useParams, useRouter } from "next/navigation";
import { useEffect, useState } from "react";
import { Printer } from "lucide-react";
import { RequirePermission } from "@/components/auth/RequireRole";
import { PageHeader } from "@/components/ui/PageHeader";
import { Panel } from "@/components/ui/Panel";
import { Button } from "@/components/ui/Button";
import { Callout } from "@/components/ui/Callout";
import { Field, TextArea } from "@/components/ui/Field";
import { Input } from "@/components/ui/Input";
import { Modal } from "@/components/ui/Modal";
import { DataTable } from "@/components/analytics/shared";
import { Loaded } from "@/components/documents/shared";
import { Facts, MED, PrivacyNote, StatusBadge, TextPrompt, WorkerCell, fmtDay, fmtTime, useAction } from "@/components/medical/shared";
import { ItemsEditor, toItemWrites, type ItemDraft } from "@/components/medical/forms";
import { useResource } from "@/lib/useResource";
import { P } from "@/lib/access";
import { isApiError } from "@/lib/api";
import { medApi, type MedPrescriptionDetail } from "@/lib/medical";
import { useToast } from "@/components/ui/Toast";

export default function PrescriptionPage() {
  return (
    <RequirePermission perms={[P.MedicalRecordsView, P.MedicalPharmacyDispense]} what="Prescriptions">
      <Prescription />
    </RequirePermission>
  );
}

function Prescription() {
  const { id } = useParams<{ id: string }>();
  const router = useRouter();
  const toast = useToast();
  const res = useResource<MedPrescriptionDetail>(medApi.prescriptionPath(id));
  const { busy, run } = useAction();
  const [dialog, setDialog] = useState<null | "edit" | "cancel" | "dispense" | "allergy">(null);
  const apply = (p: MedPrescriptionDetail | null) => {
    if (p) {
      res.setData(p);
      setDialog(null);
    }
  };

  async function finalize(p: MedPrescriptionDetail, acknowledge: boolean) {
    try {
      const r = await medApi.finalizePrescription(p.id, { acknowledgeAllergyWarning: acknowledge, expectedVersion: p.version });
      toast.push({ title: "Prescription finalised", tone: "success" });
      apply(r);
    } catch (e) {
      if (isApiError(e) && (e.code === "allergy_warning" || (e.body as { code?: string } | null)?.code === "allergy_warning")) setDialog("allergy");
      else toast.push({ title: "Not finalised", description: e instanceof Error ? e.message : String(e), tone: "error" });
    }
  }

  return (
    <div className="page" data-testid="medical-prescription">
      <Loaded res={res} rows={6}>
        {(p) => (
          <>
            <div className="print:hidden">
              <PageHeader eyebrow={<Link href={`${MED}/prescriptions`} className="hover:underline">Prescriptions</Link>} title={<span className="font-mono">{p.reference}</span>}
                meta={<span className="flex items-center gap-3"><StatusBadge code={p.status} testId="rx-status" /><PrivacyNote /></span>}
                actions={
                  <>
                    {p.can.edit && <Button onClick={() => setDialog("edit")} data-testid="rx-edit">Edit</Button>}
                    {p.can.finalize && <Button variant="primary" disabled={busy !== null} onClick={() => void finalize(p, false)} data-testid="rx-finalize">Finalise</Button>}
                    {p.can.dispense && <Button variant="success" onClick={() => setDialog("dispense")} data-testid="rx-dispense">Dispense</Button>}
                    {p.status !== "DRAFT" && p.status !== "CANCELLED" && <Button variant="ghost" iconLeft={<Printer size={13} />} onClick={() => window.print()}>Print</Button>}
                    {p.status !== "DRAFT" && p.status !== "CANCELLED" && (
                      <Button variant="ghost" disabled={busy !== null} onClick={async () => {
                        const d = await run("doc", () => medApi.generate({ factoryId: p.factoryId, kind: "PRESCRIPTION", sourceId: p.id }), "Prescription PDF created");
                        if (d) router.push(`${MED}/documents/${d.document.id}`);
                      }}>PDF</Button>
                    )}
                    {p.can.cancel && <Button variant="ghost" onClick={() => setDialog("cancel")}>Cancel</Button>}
                  </>
                } />
            </div>
            <div className="hidden print:block mb-4">
              <h1 className="text-xl font-semibold">Prescription {p.reference}</h1>
              <p>{p.worker.fullName} ({p.worker.workerCode}) · {fmtDay(p.finalizedAt ?? p.createdAt)}</p>
            </div>
            {p.allergies && <Callout tone="danger" title="Recorded allergies" testId="rx-allergies">{p.allergies}</Callout>}
            <div className="grid gap-4 lg:grid-cols-3 mt-3">
              <Panel title="Medicines" flush className="lg:col-span-2" testId="rx-lines">
                <DataTable columns={["#", "Medicine", "Dose", "Frequency", "Days", "Quantity", "Instructions", "Dispensed", "In stock"]} empty="No line."
                  rows={p.items.map((i) => [i.position, i.medicineName, i.dose, i.frequency, i.durationDays, `${i.quantity}${i.medicineUnit ? ` ${i.medicineUnit}` : ""}`, i.instructions,
                    i.medicineId ? i.dispensedQuantity : "Outside store", i.medicineId ? i.inStock : null])} />
              </Panel>
              <Panel title="Details">
                <Facts cols={2} items={[
                  ["Worker", <WorkerCell key="w" worker={p.worker} />], ["Visit", p.visitId ? <Link className="font-mono hover:underline" href={`${MED}/visits/${p.visitId}`}>{p.visitReference}</Link> : null],
                  ["Written by", p.createdByEmail], ["Prescriber", p.prescriberEmail], ["Created", fmtTime(p.createdAt)], ["Finalised", fmtTime(p.finalizedAt)],
                  ["Cancelled", p.cancelledAt ? `${fmtTime(p.cancelledAt)}: ${p.cancelReason ?? ""}` : null], ["Notes", p.notes]
                ]} />
              </Panel>
            </div>
            <Panel title="Dispensing record" flush className="mt-4 print:hidden">
              <DataTable columns={["When", "Medicine", "Batch", "Expiry", "Quantity", "By", "Note"]} empty="Nothing dispensed yet."
                rows={p.dispensations.map((d) => [fmtTime(d.dispensedAt), d.medicineName, d.batchNumber, fmtDay(d.expiryDate), d.quantity, d.dispensedByEmail, d.note])} />
            </Panel>
            <EditDialog open={dialog === "edit"} p={p} busy={busy !== null} onClose={() => setDialog(null)}
              onSave={async (items, notes) => apply(await run("e", () => medApi.updatePrescription(p.id, { notes, items: toItemWrites(items), expectedVersion: p.version }), "Prescription saved"))} />
            <TextPrompt open={dialog === "cancel"} title="Cancel the prescription" confirmLabel="Cancel prescription" tone="danger" busy={busy !== null} onClose={() => setDialog(null)}
              onConfirm={async (t) => apply(await run("c", () => medApi.cancelPrescription(p.id, t), "Prescription cancelled"))} />
            <Modal open={dialog === "allergy"} onClose={() => setDialog(null)} title="Allergy warning" description="A medicine on this prescription matches the worker's recorded allergies."
              footer={<><Button variant="ghost" onClick={() => setDialog(null)}>Go back</Button><Button variant="danger" onClick={() => void finalize(p, true)} data-testid="rx-allergy-ack">I have checked; finalise</Button></>}>
              <Callout tone="danger" title="Allergies">{p.allergies}</Callout>
              <p className="mt-2 text-caption text-fg-secondary">This is a prompt, not a clinical rule. The prescriber decides; the acknowledgement is recorded.</p>
            </Modal>
            <DispenseDialog open={dialog === "dispense"} p={p} busy={busy !== null} onClose={() => setDialog(null)}
              onSave={async (lines, note) => apply(await run("d", () => medApi.dispense(p.id, { lines, note, expectedVersion: p.version }), "Dispensed"))} />
          </>
        )}
      </Loaded>
    </div>
  );
}

function EditDialog({ open, p, busy, onClose, onSave }: { open: boolean; p: MedPrescriptionDetail; busy: boolean; onClose: () => void; onSave: (items: ItemDraft[], notes: string | null) => void }) {
  const init = (): ItemDraft[] => p.items.map((i) => ({ medicineId: i.medicineId ?? "", medicineName: i.medicineId ? "" : i.medicineName, dose: i.dose, frequency: i.frequency, durationDays: String(i.durationDays), quantity: String(i.quantity), instructions: i.instructions ?? "" }));
  const [items, setItems] = useState<ItemDraft[]>(init);
  const [notes, setNotes] = useState(p.notes ?? "");
  useEffect(() => { if (open) { setItems(init()); setNotes(p.notes ?? ""); } }, [open]); // eslint-disable-line react-hooks/exhaustive-deps
  return (
    <Modal open={open} onClose={onClose} title="Edit prescription" locked={busy} className="max-w-3xl"
      footer={<><Button variant="ghost" onClick={onClose}>Cancel</Button><Button variant="primary" disabled={busy} onClick={() => onSave(items, notes.trim() || null)} data-testid="rx-edit-save">Save</Button></>}>
      <ItemsEditor factoryId={p.factoryId} items={items} onChange={setItems} />
      <Field label="Notes" className="mt-3">{({ id }) => <TextArea id={id} rows={2} value={notes} onChange={(e) => setNotes(e.target.value)} maxLength={1000} />}</Field>
    </Modal>
  );
}

function DispenseDialog({ open, p, busy, onClose, onSave }: { open: boolean; p: MedPrescriptionDetail; busy: boolean; onClose: () => void; onSave: (lines: { itemId: string; quantity: number }[], note: string | null) => void }) {
  const lines = p.items.filter((i) => i.medicineId && i.dispensedQuantity < i.quantity);
  const [qty, setQty] = useState<Record<string, string>>({});
  const [note, setNote] = useState("");
  useEffect(() => { if (open) setQty(Object.fromEntries(lines.map((i) => [i.id, String(Math.min(i.quantity - i.dispensedQuantity, i.inStock ?? 0))]))); }, [open]); // eslint-disable-line react-hooks/exhaustive-deps
  const chosen = lines.map((i) => ({ itemId: i.id, quantity: Number(qty[i.id]) || 0 })).filter((x) => x.quantity > 0);
  return (
    <Modal open={open} onClose={onClose} title="Dispense" description="Stock is taken from the batch that expires first. Expired batches are never used." locked={busy} testId="rx-dispense-dialog"
      footer={<><Button variant="ghost" onClick={onClose}>Cancel</Button><Button variant="success" disabled={busy || chosen.length === 0} onClick={() => onSave(chosen, note.trim() || null)} data-testid="rx-dispense-save">Dispense</Button></>}>
      {lines.length === 0 ? <p className="text-caption text-fg-tertiary">Every store medicine is already fully dispensed.</p> : (
        <div className="space-y-2">
          {lines.map((i) => (
            <div key={i.id} className="grid grid-cols-[1fr_7rem] items-end gap-3">
              <div className="text-body">{i.medicineName}<span className="block text-caption text-fg-tertiary">Remaining {i.quantity - i.dispensedQuantity} · in stock {i.inStock ?? 0}</span></div>
              <Field label="Give now">{({ id }) => <Input id={id} type="number" min={0} step="any" max={i.quantity - i.dispensedQuantity} value={qty[i.id] ?? ""} onChange={(e) => setQty({ ...qty, [i.id]: e.target.value })} data-testid={`disp-qty-${i.position}`} />}</Field>
            </div>
          ))}
          <Field label="Note (optional)">{({ id }) => <Input id={id} value={note} onChange={(e) => setNote(e.target.value)} maxLength={300} />}</Field>
        </div>
      )}
    </Modal>
  );
}
