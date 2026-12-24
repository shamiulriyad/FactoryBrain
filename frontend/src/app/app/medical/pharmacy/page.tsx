"use client";

// Medicine store: catalogue, batches (receive, adjust, write off), the
// dispensing queue of finalised prescriptions, low-stock / expiry alerts, the
// stock ledger and the dispensing register. Every stock change is a ledger
// row written by the server inside a locked transaction.

import Link from "next/link";
import { useState } from "react";
import { Plus } from "lucide-react";
import { RequirePermission } from "@/components/auth/RequireRole";
import { PageHeader } from "@/components/ui/PageHeader";
import { Panel } from "@/components/ui/Panel";
import { Button } from "@/components/ui/Button";
import { Badge } from "@/components/ui/Badge";
import { Field, FilterSelect, Select, TextArea } from "@/components/ui/Field";
import { Input } from "@/components/ui/Input";
import { Modal } from "@/components/ui/Modal";
import { Tabs, type TabItem } from "@/components/ui/Tabs";
import { DataTable } from "@/components/analytics/shared";
import { Pagination } from "@/components/access/shared";
import { DateFilter, SearchBox } from "@/components/attendance/shared";
import { Loaded } from "@/components/documents/shared";
import { MED, NoFactory, Options, StatusBadge, WorkerCell, fmtDay, fmtTime, todayDhaka, useAction, useMedScope } from "@/components/medical/shared";
import { useResource } from "@/lib/useResource";
import { useCan } from "@/lib/auth";
import { P } from "@/lib/access";
import {
  ADJUST_KINDS, MEDICINE_FORMS, label, medApi,
  type MedBatch, type MedDispensation, type MedMedicine, type MedPage, type MedPrescriptionDetail, type MedStockAlerts, type MedStockTransaction
} from "@/lib/medical";
import { HistoryRange } from "@/components/history/HistoryRange";

const BASE = `${MED}/pharmacy`;
type Tab = "catalogue" | "stock" | "queue" | "alerts" | "ledger" | "dispensed";

export default function PharmacyPage() {
  return (
    <RequirePermission perms={[P.MedicalPharmacyView, P.MedicalPharmacyDispense]} what="The medicine store">
      <Pharmacy />
    </RequirePermission>
  );
}

function Pharmacy() {
  const s = useMedScope(BASE);
  const view = useCan(P.MedicalPharmacyView);
  const dispense = useCan(P.MedicalPharmacyDispense);
  const items: TabItem<Tab>[] = [
    ...(view ? [{ id: "catalogue" as Tab, label: "Catalogue" }, { id: "stock" as Tab, label: "Batches" }] : []),
    ...(dispense ? [{ id: "queue" as Tab, label: "Dispensing queue", testId: "tab-queue" }] : []),
    ...(view ? [{ id: "alerts" as Tab, label: "Alerts", testId: "tab-alerts" }, { id: "ledger" as Tab, label: "Stock ledger" }] : []),
    ...(dispense ? [{ id: "dispensed" as Tab, label: "Dispensed" }] : [])
  ];
  const tab = (items.find((i) => i.id === s.q.get("tab"))?.id ?? items[0]?.id ?? "queue") as Tab;
  return (
    <div className="page" data-testid="medical-pharmacy">
      <PageHeader eyebrow="Medical centre" title="Medicine store" description="Stock by batch and expiry. Medicine leaves the store only against a finalised prescription or a recorded adjustment." actions={s.picker} />
      <Tabs<Tab> label="Section" value={tab} onChange={(v) => s.q.set({ tab: v })} items={items} />
      <div className="mt-3">
        {s.noFactory ? <NoFactory /> : s.ready && (
          <>
            {tab === "catalogue" && <Catalogue factoryId={s.factoryId} />}
            {tab === "stock" && <Stock factoryId={s.factoryId} />}
            {tab === "queue" && <Queue factoryId={s.factoryId} />}
            {tab === "alerts" && <Alerts factoryId={s.factoryId} />}
            {tab === "ledger" && <Ledger factoryId={s.factoryId} />}
            {tab === "dispensed" && <Dispensed factoryId={s.factoryId} />}
          </>
        )}
      </div>
    </div>
  );
}

function Catalogue({ factoryId }: { factoryId: string }) {
  const manage = useCan(P.MedicalPharmacyManage);
  const [q, setQ] = useState("");
  const [inactive, setInactive] = useState(false);
  const list = useResource<MedMedicine[]>(medApi.medicinesPath({ factoryId, q, includeInactive: inactive }));
  const [edit, setEdit] = useState<MedMedicine | "new" | null>(null);
  return (
    <Panel flush title="Catalogue" right={manage ? <Button size="sm" variant="primary" iconLeft={<Plus size={13} />} onClick={() => setEdit("new")} data-testid="med-new">Add medicine</Button> : undefined}>
      <div className="flex flex-wrap items-center gap-3 p-3 border-b border-border-subtle">
        <SearchBox value={q} onChange={setQ} placeholder="Code, generic or brand name" label="Search medicines" />
        <label className="flex items-center gap-2 text-caption text-fg-secondary"><input type="checkbox" checked={inactive} onChange={(e) => setInactive(e.target.checked)} /> Show inactive</label>
      </div>
      <Loaded res={list}>
        {(rows) => (
          <DataTable testId="med-table" columns={["Code", "Medicine", "Form", "Category", "On hand", "Minimum", "Nearest expiry", "Batches", ""]} empty="No medicine in the catalogue yet."
            rows={rows.map((m) => [
              <span key="c" className="font-mono">{m.code}</span>,
              <span key="n">{m.genericName} {m.strength}{m.brandName ? <span className="block text-fg-tertiary">{m.brandName}</span> : null}</span>,
              label(m.form), m.category, <span key="o" className={m.lowStock ? "text-[var(--risk-high)] font-semibold" : ""}>{m.onHand} {m.unit}</span>, m.minimumStock, fmtDay(m.nearestExpiry), m.batches,
              <span key="a" className="flex gap-1">{!m.isActive && <Badge>Inactive</Badge>}{manage && <Button size="sm" variant="ghost" onClick={() => setEdit(m)}>Edit</Button>}</span>
            ])} />
        )}
      </Loaded>
      <MedicineDialog value={edit} factoryId={factoryId} onClose={() => setEdit(null)} onDone={() => { setEdit(null); void list.reload(); }} />
    </Panel>
  );
}

function MedicineDialog({ value, factoryId, onClose, onDone }: { value: MedMedicine | "new" | null; factoryId: string; onClose: () => void; onDone: () => void }) {
  const { busy, run } = useAction();
  const m = value && value !== "new" ? value : null;
  const init = () => ({ code: m?.code ?? "", genericName: m?.genericName ?? "", brandName: m?.brandName ?? "", strength: m?.strength ?? "", form: m?.form ?? "TABLET", category: m?.category ?? "",
    unit: m?.unit ?? "tablet", minimumStock: String(m?.minimumStock ?? 0), isActive: m?.isActive ?? true, notes: m?.notes ?? "" });
  const [f, setF] = useState(init);
  const [key, setKey] = useState<unknown>(null);
  if (key !== value) { setKey(value); setF(init()); }
  const t = (k: "code" | "genericName" | "brandName" | "strength" | "category" | "unit", lbl: string) => (
    <Field label={lbl}>{({ id }) => <Input id={id} value={f[k]} onChange={(e) => setF({ ...f, [k]: e.target.value })} maxLength={120} data-testid={`med-${k}`} />}</Field>
  );
  return (
    <Modal open={value !== null} onClose={onClose} title={m ? `Edit ${m.code}` : "Add medicine"} locked={busy !== null} testId="med-dialog"
      footer={<><Button variant="ghost" onClick={onClose}>Cancel</Button><Button variant="primary" disabled={busy !== null} data-testid="med-save"
        onClick={async () => { if (await run("m", () => medApi.saveMedicine(m?.id ?? null, { factoryId, ...f, minimumStock: Number(f.minimumStock) || 0, notes: f.notes || null, brandName: f.brandName || null, strength: f.strength || null, expectedVersion: m?.version }), "Medicine saved")) onDone(); }}>Save</Button></>}>
      <div className="grid gap-3 sm:grid-cols-2">
        {t("code", "Code")}{t("genericName", "Generic name")}{t("brandName", "Brand name")}{t("strength", "Strength")}
        <Field label="Form">{({ id }) => <Select id={id} value={f.form} onChange={(e) => setF({ ...f, form: e.target.value })}><Options values={MEDICINE_FORMS} /></Select>}</Field>
        {t("category", "Category")}{t("unit", "Unit (tablet, ml…)")}
        <Field label="Minimum stock">{({ id }) => <Input id={id} type="number" min={0} value={f.minimumStock} onChange={(e) => setF({ ...f, minimumStock: e.target.value })} />}</Field>
      </div>
      <Field label="Notes" className="mt-3">{({ id }) => <TextArea id={id} rows={2} value={f.notes} onChange={(e) => setF({ ...f, notes: e.target.value })} maxLength={1000} />}</Field>
      {m && <label className="mt-3 flex items-center gap-2 text-caption"><input type="checkbox" checked={f.isActive} onChange={(e) => setF({ ...f, isActive: e.target.checked })} /> Active</label>}
    </Modal>
  );
}

function Stock({ factoryId }: { factoryId: string }) {
  const manage = useCan(P.MedicalPharmacyManage);
  const [inStock, setInStock] = useState(true);
  const list = useResource<MedBatch[]>(medApi.batchesPath({ factoryId, inStock }));
  const meds = useResource<MedMedicine[]>(manage ? medApi.medicinesPath({ factoryId }) : null);
  const [receive, setReceive] = useState(false);
  const [adjust, setAdjust] = useState<MedBatch | null>(null);
  return (
    <Panel flush title="Batches" right={manage ? <Button size="sm" variant="primary" iconLeft={<Plus size={13} />} onClick={() => setReceive(true)} data-testid="stock-receive">Receive stock</Button> : undefined}>
      <div className="p-3 border-b border-border-subtle">
        <label className="flex items-center gap-2 text-caption text-fg-secondary"><input type="checkbox" checked={inStock} onChange={(e) => setInStock(e.target.checked)} /> Only batches with stock</label>
      </div>
      <Loaded res={list}>
        {(rows) => (
          <DataTable testId="batch-table" columns={["Medicine", "Batch", "Expiry", "On hand", "Received", "Supplier", "Unit cost", ""]} empty="No batch."
            rows={rows.map((b) => [
              b.medicineName, <span key="b" className="font-mono">{b.batchNumber}</span>,
              <span key="e" className={b.daysToExpiry < 0 ? "text-[var(--risk-high)] font-semibold" : b.daysToExpiry <= 60 ? "text-[var(--risk-medium)]" : ""}>{fmtDay(b.expiryDate)} ({b.daysToExpiry < 0 ? "expired" : `${b.daysToExpiry} d`})</span>,
              `${b.quantityOnHand} / ${b.receivedQuantity}`, `${fmtDay(b.receivedOn)} · ${b.receivedByEmail}`, b.supplier, b.unitCost,
              manage ? <Button key="a" size="sm" variant="ghost" onClick={() => setAdjust(b)}>Adjust</Button> : null
            ])} />
        )}
      </Loaded>
      <ReceiveDialog open={receive} medicines={meds.data ?? []} onClose={() => setReceive(false)} onDone={() => { setReceive(false); void list.reload(); }} />
      <AdjustDialog batch={adjust} onClose={() => setAdjust(null)} onDone={() => { setAdjust(null); void list.reload(); }} />
    </Panel>
  );
}

function ReceiveDialog({ open, medicines, onClose, onDone }: { open: boolean; medicines: MedMedicine[]; onClose: () => void; onDone: () => void }) {
  const { busy, run } = useAction();
  const [f, setF] = useState({ medicineId: "", batchNumber: "", expiryDate: "", quantity: "", supplier: "", unitCost: "", receivedOn: todayDhaka() });
  return (
    <Modal open={open} onClose={onClose} title="Receive stock" locked={busy !== null} testId="receive-dialog"
      footer={<><Button variant="ghost" onClick={onClose}>Cancel</Button><Button variant="primary" disabled={busy !== null || !f.medicineId || !f.batchNumber || !f.expiryDate || !f.quantity} data-testid="receive-save"
        onClick={async () => { if (await run("r", () => medApi.receive({ medicineId: f.medicineId, batchNumber: f.batchNumber.trim(), expiryDate: f.expiryDate, quantity: Number(f.quantity), supplier: f.supplier || null, unitCost: f.unitCost ? Number(f.unitCost) : null, receivedOn: f.receivedOn || null }), "Stock received")) onDone(); }}>Receive</Button></>}>
      <div className="grid gap-3 sm:grid-cols-2">
        <Field label="Medicine" className="sm:col-span-2">{({ id }) => <Select id={id} value={f.medicineId} onChange={(e) => setF({ ...f, medicineId: e.target.value })} data-testid="receive-medicine"><option value="">Choose…</option>{medicines.filter((m) => m.isActive).map((m) => <option key={m.id} value={m.id}>{m.code} · {m.genericName} {m.strength ?? ""}</option>)}</Select>}</Field>
        <Field label="Batch number">{({ id }) => <Input id={id} value={f.batchNumber} onChange={(e) => setF({ ...f, batchNumber: e.target.value })} maxLength={60} data-testid="receive-batch" />}</Field>
        <Field label="Expiry date">{({ id }) => <Input id={id} type="date" value={f.expiryDate} onChange={(e) => setF({ ...f, expiryDate: e.target.value })} data-testid="receive-expiry" />}</Field>
        <Field label="Quantity">{({ id }) => <Input id={id} type="number" min={0} step="any" value={f.quantity} onChange={(e) => setF({ ...f, quantity: e.target.value })} data-testid="receive-qty" />}</Field>
        <Field label="Received on">{({ id }) => <Input id={id} type="date" max={todayDhaka()} value={f.receivedOn} onChange={(e) => setF({ ...f, receivedOn: e.target.value })} />}</Field>
        <Field label="Supplier">{({ id }) => <Input id={id} value={f.supplier} onChange={(e) => setF({ ...f, supplier: e.target.value })} maxLength={160} />}</Field>
        <Field label="Unit cost (BDT)">{({ id }) => <Input id={id} type="number" min={0} step="any" value={f.unitCost} onChange={(e) => setF({ ...f, unitCost: e.target.value })} />}</Field>
      </div>
    </Modal>
  );
}

function AdjustDialog({ batch, onClose, onDone }: { batch: MedBatch | null; onClose: () => void; onDone: () => void }) {
  const { busy, run } = useAction();
  const [f, setF] = useState({ kind: "ADJUST_OUT", quantity: "", reason: "" });
  return (
    <Modal open={batch !== null} onClose={onClose} title="Adjust stock" description={batch ? `${batch.medicineName} · batch ${batch.batchNumber} · ${batch.quantityOnHand} on hand` : undefined} locked={busy !== null}
      footer={<><Button variant="ghost" onClick={onClose}>Cancel</Button><Button variant="primary" disabled={busy !== null || !f.quantity || !f.reason.trim()} data-testid="adjust-save"
        onClick={async () => { if (batch && (await run("a", () => medApi.adjust({ batchId: batch.id, kind: f.kind, quantity: Number(f.quantity), reason: f.reason.trim() }), "Stock adjusted"))) onDone(); }}>Save</Button></>}>
      <div className="space-y-3">
        <Field label="Kind">{({ id }) => <Select id={id} value={f.kind} onChange={(e) => setF({ ...f, kind: e.target.value })}><Options values={ADJUST_KINDS} /></Select>}</Field>
        <Field label="Quantity">{({ id }) => <Input id={id} type="number" min={0} step="any" value={f.quantity} onChange={(e) => setF({ ...f, quantity: e.target.value })} />}</Field>
        <Field label="Reason">{({ id }) => <Input id={id} value={f.reason} onChange={(e) => setF({ ...f, reason: e.target.value })} maxLength={300} placeholder="Count correction, damaged, expired…" />}</Field>
      </div>
    </Modal>
  );
}

function Queue({ factoryId }: { factoryId: string }) {
  const list = useResource<MedPrescriptionDetail[]>(medApi.queuePath(factoryId), { pollMs: 60_000 });
  return (
    <Panel flush title="Finalised prescriptions waiting for medicine">
      <Loaded res={list}>
        {(rows) => (
          <DataTable testId="queue-table" columns={["Prescription", "Worker", "Finalised", "Prescriber", "Medicines", "Status"]} empty="Nothing to dispense."
            rows={rows.map((p) => [
              <Link key="r" className="font-mono hover:underline" href={`${MED}/prescriptions/${p.id}`}>{p.reference}</Link>, <WorkerCell key="w" worker={p.worker} />, fmtTime(p.finalizedAt), p.prescriberEmail,
              <ul key="i" className="text-caption">{p.items.filter((i) => i.medicineId).map((i) => <li key={i.id}>{i.medicineName}: {i.dispensedQuantity}/{i.quantity} (stock {i.inStock ?? 0})</li>)}</ul>,
              <StatusBadge key="s" code={p.status} />
            ])} />
        )}
      </Loaded>
    </Panel>
  );
}

function Alerts({ factoryId }: { factoryId: string }) {
  const res = useResource<MedStockAlerts>(medApi.alertsPath(factoryId));
  return (
    <Loaded res={res}>
      {(a) => (
        <div className="grid gap-4 lg:grid-cols-3" data-testid="alerts">
          <Panel title={`Low stock (${a.lowStock.length})`} flush>
            <DataTable columns={["Medicine", "On hand", "Minimum"]} empty="No medicine below its minimum." rows={a.lowStock.map((m) => [`${m.genericName} ${m.strength ?? ""}`, `${m.onHand} ${m.unit}`, m.minimumStock])} />
          </Panel>
          <Panel title={`Expiring within ${a.expiryAlertDays} days (${a.expiring.length})`} flush>
            <DataTable columns={["Medicine", "Batch", "Expiry", "Left"]} empty="Nothing expiring soon." rows={a.expiring.map((b) => [b.medicineName, b.batchNumber, `${fmtDay(b.expiryDate)} (${b.daysToExpiry} d)`, b.quantityOnHand])} />
          </Panel>
          <Panel title={`Expired with stock (${a.expired.length})`} flush>
            <DataTable columns={["Medicine", "Batch", "Expired", "Left"]} empty="No expired stock." rows={a.expired.map((b) => [b.medicineName, b.batchNumber, fmtDay(b.expiryDate), b.quantityOnHand])} />
            {a.expired.length > 0 && <p className="p-3 text-caption text-fg-tertiary">Write expired stock off from Batches → Adjust → Expired write-off.</p>}
          </Panel>
        </div>
      )}
    </Loaded>
  );
}

function Ledger({ factoryId }: { factoryId: string }) {
  const [kind, setKind] = useState("");
  const [range, setRange] = useState({ from: "", to: "" });
  const [page, setPage] = useState(1);
  const list = useResource<MedPage<MedStockTransaction>>(medApi.transactionsPath({ factoryId, kind, ...range, page, pageSize: 50 }));
  return (
    <Panel flush title="Stock ledger" subtitle="Append-only: every receipt, dispensing and adjustment.">
      <div className="flex flex-wrap items-center gap-3 p-3 border-b border-border-subtle">
        <FilterSelect label="Kind" value={kind} onChange={(v) => { setKind(v); setPage(1); }}><Options values={["RECEIPT", "DISPENSE", ...ADJUST_KINDS]} empty="All" /></FilterSelect>
        <HistoryRange from={range.from} to={range.to} onChange={(d) => { setRange(d); setPage(1); }} />
      </div>
      <Loaded res={list}>
        {(p) => (
          <>
            <DataTable testId="ledger-table" columns={["When", "Medicine", "Batch", "Kind", "Quantity", "Batch balance", "Reason / prescription", "By"]} empty="No movement."
              rows={p.items.map((t) => [fmtTime(t.at), `${t.medicineCode} · ${t.medicineName}`, t.batchNumber, label(t.kind), t.quantity, t.batchBalanceAfter, t.prescriptionReference ?? t.reason, t.actorEmail])} />
            <Pagination page={p.page} pageSize={p.pageSize} total={p.total} onPage={setPage} />
          </>
        )}
      </Loaded>
    </Panel>
  );
}

function Dispensed({ factoryId }: { factoryId: string }) {
  const [from, setFrom] = useState("");
  const [to, setTo] = useState("");
  const [page, setPage] = useState(1);
  const list = useResource<MedPage<MedDispensation>>(medApi.dispensationsPath({ factoryId, from, to, page, pageSize: 50 }));
  return (
    <Panel flush title="Dispensing register">
      <div className="flex flex-wrap gap-3 p-3 border-b border-border-subtle">
        <DateFilter label="From" value={from} onChange={(v) => { setFrom(v); setPage(1); }} />
        <DateFilter label="To" value={to} onChange={(v) => { setTo(v); setPage(1); }} />
      </div>
      <Loaded res={list}>
        {(p) => (
          <>
            <DataTable testId="dispensed-table" columns={["When", "Prescription", "Worker", "Medicine", "Batch", "Quantity", "By"]} empty="Nothing dispensed in this period."
              rows={p.items.map((d) => [fmtTime(d.dispensedAt), <Link key="r" className="font-mono hover:underline" href={`${MED}/prescriptions/${d.prescriptionId}`}>{d.prescriptionReference}</Link>,
                <WorkerCell key="w" worker={d.worker} />, d.medicineName, d.batchNumber, d.quantity, d.dispensedByEmail])} />
            <Pagination page={p.page} pageSize={p.pageSize} total={p.total} onPage={setPage} />
          </>
        )}
      </Loaded>
    </Panel>
  );
}
