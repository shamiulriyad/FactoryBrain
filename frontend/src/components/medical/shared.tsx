"use client";

// Building blocks shared by the medical pages: the factory scope, status
// badges, worker search, reason / note prompts, the manual emergency card and
// a runner for API actions (busy state, toast, error). Every figure comes from
// the API; nothing here invents data.

import Link from "next/link";
import { useEffect, useState, type ReactNode } from "react";
import { Phone, Search, ShieldAlert } from "lucide-react";
import { Badge } from "@/components/ui/Badge";
import { Button } from "@/components/ui/Button";
import { Callout } from "@/components/ui/Callout";
import { Field, FilterSelect, TextArea } from "@/components/ui/Field";
import { Modal } from "@/components/ui/Modal";
import { useToast } from "@/components/ui/Toast";
import { useQueryState } from "@/components/attendance/shared";
import { useMyFactories } from "@/components/workers/shared";
import { errorMessage } from "@/lib/api";
import { label, medApi, tone, type MedFallback, type MedWorker } from "@/lib/medical";
import { cn } from "@/lib/cn";

export const MED = "/app/medical";

/** The factory the page works in (URL `factory`, else the first one) and a picker when there are several. */
export function useMedScope(basePath: string) {
  const q = useQueryState(basePath);
  const { factories, error } = useMyFactories();
  const factoryId = q.get("factory") || (factories && factories.length > 0 ? factories[0].id : "");
  const picker =
    factories && factories.length > 1 ? (
      <FilterSelect label="Factory" value={factoryId} onChange={(v) => q.set({ factory: v })} testId="med-factory">
        {factories.map((f) => (
          <option key={f.id} value={f.id}>
            {f.name}
          </option>
        ))}
      </FilterSelect>
    ) : null;
  const ready = Boolean(factoryId);
  const noFactory = factories !== null && factories.length === 0;
  return { q, factoryId, factories, picker, ready, noFactory, factoryError: error };
}

/** Shown when the user belongs to no factory. */
export function NoFactory() {
  return <Callout tone="warning" title="No factory">Your account is not assigned to a factory, so there is nothing to show. Ask an administrator.</Callout>;
}

export function StatusBadge({ code, testId }: { code?: string | null; testId?: string }) {
  if (!code) return <span className="text-fg-tertiary">—</span>;
  return <Badge tone={tone(code)} testId={testId}>{label(code)}</Badge>;
}

export function WorkerCell({ worker, href }: { worker?: MedWorker | null; href?: string }) {
  if (!worker) return <span className="text-fg-tertiary">—</span>;
  const name = <span className="font-medium text-fg-primary">{worker.fullName}</span>;
  return (
    <span className="inline-flex flex-col leading-tight">
      {href ? <Link href={href} className="hover:underline">{name}</Link> : name}
      <span className="text-fg-tertiary font-mono text-[11px]">
        {worker.workerCode}
        {worker.department ? ` · ${worker.department}` : ""}
      </span>
    </span>
  );
}

export function fmtDay(d?: string | null) {
  if (!d) return "—";
  const x = new Date(d.length === 10 ? `${d}T00:00:00` : d);
  return Number.isNaN(x.getTime()) ? d : x.toLocaleDateString(undefined, { year: "numeric", month: "short", day: "numeric" });
}

export function fmtTime(d?: string | null) {
  if (!d) return "—";
  const x = new Date(d);
  return Number.isNaN(x.getTime()) ? d : x.toLocaleString(undefined, { month: "short", day: "numeric", hour: "2-digit", minute: "2-digit" });
}

/** Today in Dhaka as yyyy-MM-dd (the medical centre's calendar). */
export function todayDhaka() {
  return new Date(Date.now() + 6 * 3600_000).toISOString().slice(0, 10);
}

/** A local date-time input value ("2026-12-05T09:30") → ISO with the Dhaka offset. */
export function dhakaIso(local: string) {
  return local ? `${local}:00+06:00` : null;
}

/** Runs an API action with a busy flag, a success toast and an error toast; returns the result or null. */
export function useAction() {
  const toast = useToast();
  const [busy, setBusy] = useState<string | null>(null);
  async function run<T>(key: string, fn: () => Promise<T>, success?: string): Promise<T | null> {
    setBusy(key);
    try {
      const r = await fn();
      if (success) toast.push({ title: success, tone: "success" });
      return r;
    } catch (e) {
      toast.push({ title: "Not done", description: errorMessage(e), tone: "error" });
      return null;
    } finally {
      setBusy(null);
    }
  }
  return { busy, run };
}

/** Search the factory's active workers by name or code and pick one. */
export function WorkerPicker({ factoryId, value, onChange, label: fieldLabel = "Worker", testId }: {
  factoryId: string; value: MedWorker | null; onChange: (w: MedWorker | null) => void; label?: string; testId?: string;
}) {
  const [q, setQ] = useState("");
  const [results, setResults] = useState<MedWorker[] | null>(null);
  const [error, setError] = useState<string | null>(null);
  useEffect(() => {
    if (value || q.trim().length < 2 || !factoryId) {
      setResults(null);
      return;
    }
    let live = true;
    const id = window.setTimeout(() => {
      medApi.searchWorkers(factoryId, q.trim()).then(
        (r) => live && (setResults(r), setError(null)),
        (e) => live && setError(errorMessage(e))
      );
    }, 250);
    return () => {
      live = false;
      window.clearTimeout(id);
    };
  }, [q, factoryId, value]);

  if (value)
    return (
      <div>
        <p className="field-label">{fieldLabel}</p>
        <div className="flex items-center justify-between gap-2 rounded-md border border-border-subtle bg-surface-2 px-3 py-2" data-testid={testId ? `${testId}-picked` : undefined}>
          <WorkerCell worker={value} />
          <Button size="sm" variant="ghost" onClick={() => onChange(null)}>Change</Button>
        </div>
      </div>
    );
  return (
    <Field label={fieldLabel} hint="Type at least 2 letters of the name or worker code." error={error}>
      {({ id, describedBy }) => (
        <div className="relative">
          <Search size={14} className="absolute left-2.5 top-1/2 -translate-y-1/2 text-fg-tertiary" aria-hidden />
          <input id={id} aria-describedby={describedBy} className="control !pl-8" value={q} onChange={(e) => setQ(e.target.value)} placeholder="Name or code" autoComplete="off" data-testid={testId} />
          {results && (
            <ul className="absolute z-20 mt-1 w-full max-h-60 overflow-auto rounded-md border border-border-subtle bg-surface-1 shadow-lg" role="listbox">
              {results.length === 0 && <li className="px-3 py-2 text-caption text-fg-tertiary">No active worker matches.</li>}
              {results.map((w) => (
                <li key={w.id}>
                  <button type="button" className="w-full text-left px-3 py-2 hover:bg-surface-2" onClick={() => (onChange(w), setQ(""))}>
                    <WorkerCell worker={w} />
                  </button>
                </li>
              ))}
            </ul>
          )}
        </div>
      )}
    </Field>
  );
}

/** Ask for a reason or note before an action (cancel, reject, close…). */
export function TextPrompt({ open, title, description, fieldLabel = "Reason", required = true, confirmLabel, tone: t = "primary", busy, onConfirm, onClose, testId }: {
  open: boolean; title: string; description?: string; fieldLabel?: string; required?: boolean; confirmLabel: string; tone?: "primary" | "danger";
  busy?: boolean; onConfirm: (text: string) => void; onClose: () => void; testId?: string;
}) {
  const [text, setText] = useState("");
  useEffect(() => {
    if (open) setText("");
  }, [open]);
  return (
    <Modal open={open} onClose={onClose} title={title} description={description} locked={busy} testId={testId}
      footer={
        <>
          <Button variant="ghost" onClick={onClose} disabled={busy}>Cancel</Button>
          <Button variant={t === "danger" ? "danger" : "primary"} disabled={busy || (required && !text.trim())} onClick={() => onConfirm(text.trim())} data-testid={testId ? `${testId}-confirm` : undefined}>
            {confirmLabel}
          </Button>
        </>
      }>
      <Field label={fieldLabel}>{({ id }) => <TextArea id={id} rows={3} value={text} onChange={(e) => setText(e.target.value)} maxLength={1000} />}</Field>
    </Modal>
  );
}

/** The manual emergency procedure and phone numbers: works even when the rest of the page does not. */
export function FallbackCard({ fallback, className }: { fallback?: MedFallback | null; className?: string }) {
  const phones: [string, string | null | undefined][] = [
    ["Ambulance", fallback?.ambulancePhone],
    ["Medical centre", fallback?.medicalCentrePhone],
    [fallback?.nearestHospital ? `Nearest hospital: ${fallback.nearestHospital}` : "Nearest hospital", fallback?.nearestHospitalPhone]
  ];
  return (
    <div className={cn("surface p-4 border-l-4 border-l-[var(--risk-high)]", className)} data-testid="med-fallback">
      <p className="flex items-center gap-2 font-semibold text-fg-primary"><ShieldAlert size={16} className="text-[var(--risk-high)]" aria-hidden /> If the system is down</p>
      <ul className="mt-2 space-y-1 text-body">
        {phones.map(([k, v]) => (
          <li key={k} className="flex items-center gap-2">
            <Phone size={13} className="text-fg-tertiary" aria-hidden />
            <span className="text-fg-secondary">{k}:</span>
            {v ? <a className="font-semibold tabular-nums hover:underline" href={`tel:${v.replace(/\s+/g, "")}`}>{v}</a> : <span className="text-fg-tertiary">not set</span>}
          </li>
        ))}
      </ul>
      {fallback?.procedure ? <p className="mt-2 whitespace-pre-line text-caption text-fg-secondary">{fallback.procedure}</p>
        : <p className="mt-2 text-caption text-fg-tertiary">No manual procedure has been written yet (Medical settings).</p>}
    </div>
  );
}

/** A reminder of who can see what on clinical pages. */
export function PrivacyNote({ children }: { children?: ReactNode }) {
  return (
    <p className="text-caption text-fg-tertiary flex items-center gap-1.5">
      <ShieldAlert size={12} aria-hidden /> {children ?? "Confidential medical information. Every opening is recorded in the medical access log."}
    </p>
  );
}

/** <option>s for a vocabulary, with readable labels. */
export function Options({ values, empty }: { values: string[]; empty?: string }) {
  return (
    <>
      {empty !== undefined && <option value="">{empty}</option>}
      {values.map((v) => <option key={v} value={v}>{label(v)}</option>)}
    </>
  );
}

/** A compact definition grid row set. */
export function Facts({ items, cols = 3 }: { items: [string, ReactNode][]; cols?: 2 | 3 | 4 }) {
  return (
    <dl className={cn("grid gap-x-6 gap-y-3", cols === 2 ? "sm:grid-cols-2" : cols === 4 ? "sm:grid-cols-2 lg:grid-cols-4" : "sm:grid-cols-3")}>
      {items.map(([k, v]) => (
        <div key={k} className="min-w-0">
          <dt className="text-caption text-fg-tertiary">{k}</dt>
          <dd className="mt-0.5 text-body text-fg-primary break-words">{v === null || v === undefined || v === "" ? <span className="text-fg-tertiary">—</span> : v}</dd>
        </div>
      ))}
    </dl>
  );
}

/** A simple horizontal bar list for anonymised counts. */
export function CountBars({ rows, empty = "Nothing in this period." }: { rows: { key: string; count: number }[]; empty?: string }) {
  if (rows.length === 0) return <p className="text-caption text-fg-tertiary">{empty}</p>;
  const max = Math.max(...rows.map((r) => r.count), 1);
  return (
    <ul className="space-y-1.5">
      {rows.map((r) => (
        <li key={r.key} className="grid grid-cols-[minmax(0,10rem)_1fr_auto] items-center gap-2 text-caption">
          <span className="truncate text-fg-secondary" title={label(r.key)}>{r.key.includes(" ") ? r.key : label(r.key)}</span>
          <span className="h-2 rounded-full bg-surface-2 overflow-hidden"><span className="block h-full bg-[var(--chart-1)]" style={{ width: `${(r.count / max) * 100}%` }} /></span>
          <span className="tabular-nums text-fg-primary">{r.count}</span>
        </li>
      ))}
    </ul>
  );
}
