"use client";

// Medical forms used by more than one page: hospital referral, prescription
// lines editor. They only collect input; the pages call the API.

import { useState } from "react";
import { Plus, Trash2 } from "lucide-react";
import { Button } from "@/components/ui/Button";
import { Field, Select, TextArea } from "@/components/ui/Field";
import { Input } from "@/components/ui/Input";
import { Modal } from "@/components/ui/Modal";
import { Options } from "@/components/medical/shared";

import { useResource } from "@/lib/useResource";
import { URGENCIES, medApi, type MedHospital, type MedMedicine, type MedPrescriptionItemWrite } from "@/lib/medical";

export type ReferInput = { hospitalId: string; urgency: string; reason: string; transport: string | null; escort: string | null; clinicalSummary: string | null };

export function ReferDialog({ open, factoryId, busy, onClose, onSave, withSummary }: { open: boolean; factoryId: string; busy: boolean; onClose: () => void;
  onSave: (b: ReferInput) => void; withSummary?: boolean }) {
  const hospitals = useResource<MedHospital[]>(open ? medApi.hospitalsPath({ factoryId }) : null);
  const [f, setF] = useState({ hospitalId: "", urgency: "URGENT", reason: "", transport: "", escort: "", clinicalSummary: "" });
  return (
    <Modal open={open} onClose={onClose} title="Refer to a hospital" locked={busy}
      footer={<><Button variant="ghost" onClick={onClose}>Cancel</Button><Button variant="primary" disabled={busy || !f.hospitalId || !f.reason.trim()}
        onClick={() => onSave({ hospitalId: f.hospitalId, urgency: f.urgency, reason: f.reason.trim(), transport: f.transport || null, escort: f.escort || null, clinicalSummary: f.clinicalSummary.trim() || null })} data-testid="refer-save">Create referral</Button></>}>
      <div className="space-y-3">
        <Field label="Hospital" hint={hospitals.data && hospitals.data.length === 0 ? "No hospital in the directory yet (Hospital referrals → Hospitals)." : undefined}>
          {({ id }) => <Select id={id} value={f.hospitalId} onChange={(x) => setF({ ...f, hospitalId: x.target.value })} data-testid="refer-hospital"><option value="">Choose…</option>{hospitals.data?.map((h) => <option key={h.id} value={h.id}>{h.name}{h.distanceKm != null ? ` (${h.distanceKm} km)` : ""}</option>)}</Select>}
        </Field>
        <Field label="Urgency">{({ id }) => <Select id={id} value={f.urgency} onChange={(x) => setF({ ...f, urgency: x.target.value })}><Options values={URGENCIES} /></Select>}</Field>
        <Field label="Reason">{({ id }) => <TextArea id={id} rows={2} value={f.reason} onChange={(x) => setF({ ...f, reason: x.target.value })} maxLength={1000} data-testid="refer-reason" />}</Field>
        {withSummary && <Field label="Clinical summary for the hospital">{({ id }) => <TextArea id={id} rows={3} value={f.clinicalSummary} onChange={(x) => setF({ ...f, clinicalSummary: x.target.value })} maxLength={4000} />}</Field>}
        {!withSummary && <div className="grid gap-3 sm:grid-cols-2">
          <Field label="Transport">{({ id }) => <Input id={id} value={f.transport} onChange={(x) => setF({ ...f, transport: x.target.value })} placeholder="Ambulance, factory car…" maxLength={200} />}</Field>
          <Field label="Escort">{({ id }) => <Input id={id} value={f.escort} onChange={(x) => setF({ ...f, escort: x.target.value })} maxLength={200} />}</Field>
        </div>}
      </div>
    </Modal>
  );
}

export type ItemDraft = { medicineId: string; medicineName: string; dose: string; frequency: string; durationDays: string; quantity: string; instructions: string };

export const blankItem = (): ItemDraft => ({ medicineId: "", medicineName: "", dose: "", frequency: "", durationDays: "3", quantity: "", instructions: "" });

export function toItemWrites(items: ItemDraft[]): MedPrescriptionItemWrite[] {
  return items.map((i) => ({
    medicineId: i.medicineId || null, medicineName: i.medicineId ? null : i.medicineName.trim() || null, dose: i.dose.trim(), frequency: i.frequency.trim(),
    durationDays: Number(i.durationDays) || 0, quantity: Number(i.quantity) || 0, instructions: i.instructions.trim() || null
  }));
}

/** Prescription lines: a catalogue medicine (stock shown) or a free-text one dispensed outside the store. */
export function ItemsEditor({ factoryId, items, onChange }: { factoryId: string; items: ItemDraft[]; onChange: (x: ItemDraft[]) => void }) {
  const meds = useResource<MedMedicine[]>(medApi.medicinesPath({ factoryId }));
  const set = (i: number, patch: Partial<ItemDraft>) => onChange(items.map((x, j) => (j === i ? { ...x, ...patch } : x)));
  return (
    <div className="space-y-3" data-testid="rx-items">
      {items.map((it, i) => (
        <div key={i} className="rounded-md border border-border-subtle p-3 space-y-2">
          <div className="grid gap-2 sm:grid-cols-[2fr_1fr]">
            <Field label={`Medicine ${i + 1}`}>
              {({ id }) => (
                <Select id={id} value={it.medicineId} onChange={(e) => set(i, { medicineId: e.target.value })} data-testid={`rx-med-${i}`}>
                  <option value="">Not in the store (type the name)</option>
                  {meds.data?.filter((m) => m.isActive).map((m) => <option key={m.id} value={m.id}>{m.genericName} {m.strength ?? ""} ({m.form.toLowerCase()}) · {m.onHand} {m.unit}</option>)}
                </Select>
              )}
            </Field>
            {!it.medicineId && <Field label="Medicine name">{({ id }) => <Input id={id} value={it.medicineName} onChange={(e) => set(i, { medicineName: e.target.value })} maxLength={200} />}</Field>}
          </div>
          <div className="grid gap-2 grid-cols-2 sm:grid-cols-4">
            <Field label="Dose">{({ id }) => <Input id={id} value={it.dose} onChange={(e) => set(i, { dose: e.target.value })} placeholder="1 tablet" maxLength={100} data-testid={`rx-dose-${i}`} />}</Field>
            <Field label="Frequency">{({ id }) => <Input id={id} value={it.frequency} onChange={(e) => set(i, { frequency: e.target.value })} placeholder="3 times a day" maxLength={100} data-testid={`rx-freq-${i}`} />}</Field>
            <Field label="Days">{({ id }) => <Input id={id} type="number" min={1} max={365} value={it.durationDays} onChange={(e) => set(i, { durationDays: e.target.value })} />}</Field>
            <Field label="Quantity">{({ id }) => <Input id={id} type="number" min={0} step="any" value={it.quantity} onChange={(e) => set(i, { quantity: e.target.value })} data-testid={`rx-qty-${i}`} />}</Field>
          </div>
          <div className="flex items-end gap-2">
            <Field label="Instructions" className="flex-1">{({ id }) => <Input id={id} value={it.instructions} onChange={(e) => set(i, { instructions: e.target.value })} placeholder="After meals" maxLength={300} />}</Field>
            <Button variant="ghost" size="sm" aria-label="Remove line" disabled={items.length === 1} onClick={() => onChange(items.filter((_, j) => j !== i))}><Trash2 size={14} /></Button>
          </div>
        </div>
      ))}
      <Button size="sm" variant="secondary" iconLeft={<Plus size={13} />} onClick={() => onChange([...items, blankItem()])} disabled={items.length >= 20}>Add medicine</Button>
    </div>
  );
}
