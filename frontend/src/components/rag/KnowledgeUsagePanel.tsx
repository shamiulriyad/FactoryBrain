"use client";

import { useEffect, useState } from "react";
import { AlertTriangle, Ban, Gauge, SlidersHorizontal } from "lucide-react";
import { Panel } from "@/components/ui/Panel";
import { Badge } from "@/components/ui/Badge";
import { Button } from "@/components/ui/Button";
import { Callout } from "@/components/ui/Callout";
import { Field, Select } from "@/components/ui/Field";
import { Input } from "@/components/ui/Input";
import { Modal } from "@/components/ui/Modal";
import { SkeletonRows } from "@/components/ui/Status";
import { useToast } from "@/components/ui/Toast";
import { apiJson, errorMessage } from "@/lib/api";
import { useResource } from "@/lib/useResource";
import { cn } from "@/lib/cn";
import type { KnowledgeUsageLimits, KnowledgeUsageMetric, KnowledgeUsageReport } from "@/services/contracts";

/** "2026-12" → "December 2026". */
function monthLabel(month: string, locale: string): string {
  const [y, m] = month.split("-").map(Number);
  if (!y || !m) return month;
  return new Intl.DateTimeFormat(locale === "bn" ? "bn-BD" : "en-GB", { month: "long", year: "numeric", timeZone: "UTC" }).format(new Date(Date.UTC(y, m - 1, 1)));
}

// Fill carries the state; the track is the lighter step of the same ramp.
const METER: Record<KnowledgeUsageMetric["state"], { fill: string; track: string }> = {
  ok: { fill: "bg-[var(--chart-1)]", track: "bg-[var(--accent-soft)]" },
  warning: { fill: "bg-[var(--risk-medium)]", track: "bg-[var(--risk-medium-soft)]" },
  reached: { fill: "bg-[var(--risk-high)]", track: "bg-[var(--risk-high-soft)]" },
  unlimited: { fill: "", track: "" }
};

/** A name, an aligned bar and the figure per row; "No limit" rows carry no bar. */
function MeterList({ report, compact = false }: { report: KnowledgeUsageReport; compact?: boolean }) {
  return (
    <ul className={cn("grid gap-x-6", compact ? "gap-y-1.5 sm:grid-cols-2" : "gap-y-2.5")} data-testid="kb-usage-meters">
      {report.metrics.map((m) => {
        const look = METER[m.state];
        const width = m.limit > 0 ? Math.min(100, (m.used / m.limit) * 100) : 0;
        return (
          <li key={m.key} className="grid grid-cols-[minmax(8rem,12rem)_1fr_auto] items-center gap-3 text-caption" data-testid={`kb-usage-${m.key}`} data-state={m.state}>
            <span className="truncate text-fg-secondary" title={m.label}>{m.label}</span>
            {m.state === "unlimited" ? (
              <span className="text-fg-tertiary">No limit</span>
            ) : (
              <span
                role="meter"
                aria-label={m.label}
                aria-valuemin={0}
                aria-valuemax={m.limit}
                aria-valuenow={Math.min(m.used, m.limit)}
                aria-valuetext={`${m.used} of ${m.limit}`}
                title={`${m.used} of ${m.limit} this month (${m.percent ?? 0}%)`}
                className={cn("relative block h-2 rounded-full overflow-hidden", look.track)}
              >
                <span className={cn("absolute inset-y-0 left-0 rounded-full", look.fill)} style={{ width: `${width}%` }} />
              </span>
            )}
            <span className="tabular-nums text-fg-primary whitespace-nowrap">
              {m.used.toLocaleString()}
              {m.limit > 0 && <span className="text-fg-tertiary"> / {m.limit.toLocaleString()}</span>}
            </span>
          </li>
        );
      })}
    </ul>
  );
}

function StateBadge({ report }: { report: KnowledgeUsageReport }) {
  if (report.uploadsBlocked)
    return <Badge tone="danger" testId="kb-usage-state"><Ban size={11} className="mr-1 inline" />New PDFs refused</Badge>;
  if (report.metrics.some((m) => m.state === "reached"))
    return <Badge tone="danger" testId="kb-usage-state"><AlertTriangle size={11} className="mr-1 inline" />Limit reached</Badge>;
  if (report.metrics.some((m) => m.state === "warning"))
    return <Badge tone="warning" testId="kb-usage-state"><AlertTriangle size={11} className="mr-1 inline" />Near a limit</Badge>;
  return <Badge tone="success" testId="kb-usage-state">Within limits</Badge>;
}

const modeText = (r: KnowledgeUsageReport) =>
  r.enforced ? "New PDFs are refused once a limit is reached." : "Warnings only: PDFs are still accepted above a limit.";

/** One company's usage this month, for its own document managers. */
export function CompanyUsagePanel({ locale, refreshKey }: { locale: string; refreshKey: number }) {
  const usage = useResource<KnowledgeUsageReport>("/api/rag/usage");
  const { reload } = usage;
  useEffect(() => {
    if (refreshKey > 0) void reload();
  }, [refreshKey, reload]);
  const r = usage.data;
  return (
    <Panel
      className="mt-5"
      icon={<Gauge size={15} />}
      title="Monthly usage"
      subtitle={r ? `${r.factoryName} · ${monthLabel(r.month, locale)}` : "PDFs added to Ask this month"}
      right={r ? <StateBadge report={r} /> : null}
      testId="kb-usage"
    >
      <div className="p-4 space-y-3">
        {usage.loading && !r ? (
          <SkeletonRows rows={4} />
        ) : usage.error || !r ? (
          <p className="text-caption text-fg-tertiary">Usage isn&apos;t available right now.</p>
        ) : (
          <>
            <MeterList report={r} />
            {r.warnings.length > 0 && (
              <Callout tone={r.uploadsBlocked || r.metrics.some((m) => m.state === "reached") ? "danger" : "warning"} testId="kb-usage-warnings">
                <ul className="space-y-0.5">{r.warnings.map((w) => <li key={w}>{w}</li>)}</ul>
              </Callout>
            )}
            <p className="text-caption text-fg-tertiary">
              {modeText(r)} Each PDF counts in the month it is added, also if it is deleted later. Text documents aren&apos;t counted.
              {r.pendingPdfs > 0 && ` ${r.pendingPdfs} PDF${r.pendingPdfs === 1 ? " is" : "s are"} still being read by Ask; their charts and scanned pages count once it has.`}
            </p>
          </>
        )}
      </div>
    </Panel>
  );
}

/** Every company's usage this month, with its limits (platform administrators). */
export function PlatformUsagePanel({ locale, refreshKey }: { locale: string; refreshKey: number }) {
  const all = useResource<KnowledgeUsageReport[]>("/api/rag/usage/companies");
  const { reload } = all;
  const [editing, setEditing] = useState<KnowledgeUsageReport | null>(null);
  useEffect(() => {
    if (refreshKey > 0) void reload();
  }, [refreshKey, reload]);
  const list = all.data ?? [];
  return (
    <Panel
      className="mt-5"
      icon={<Gauge size={15} />}
      title="Monthly usage by company"
      subtitle={list[0] ? `${monthLabel(list[0].month, locale)} · PDFs, pages, charts and scanned pages each company added to Ask` : "PDFs each company added to Ask this month"}
      testId="kb-usage-companies"
    >
      {all.loading && !all.data ? (
        <div className="p-4"><SkeletonRows rows={4} /></div>
      ) : all.error ? (
        <p className="p-4 text-caption text-fg-tertiary">Usage isn&apos;t available right now.</p>
      ) : (
        <ul className="divide-y divide-border-subtle">
          {list.map((r) => (
            <li key={r.factoryId} className="p-4 space-y-2.5" data-testid="kb-usage-company">
              <div className="flex flex-wrap items-center gap-2">
                <span className="font-medium text-fg-primary">{r.factoryCode} · {r.factoryName}</span>
                <StateBadge report={r} />
                <span className="text-caption text-fg-tertiary">{r.enforced ? "Enforced" : "Warnings only"}</span>
                <Button variant="ghost" size="sm" className="ml-auto" onClick={() => setEditing(r)} data-testid="kb-usage-edit">
                  <SlidersHorizontal size={13} /> Limits
                </Button>
              </div>
              <MeterList report={r} compact />
            </li>
          ))}
        </ul>
      )}
      <LimitsDialog report={editing} onClose={() => setEditing(null)} onSaved={() => { setEditing(null); void reload(); }} />
    </Panel>
  );
}

type LimitsDraft = { maxPdfs: string; maxPages: string; maxFigures: string; maxScannedPages: string; enforce: "" | "true" | "false" };
const FIELDS: { key: keyof Omit<LimitsDraft, "enforce">; metric: KnowledgeUsageMetric["key"]; label: string }[] = [
  { key: "maxPdfs", metric: "pdfs", label: "PDFs per month" },
  { key: "maxPages", metric: "pages", label: "Pages per month" },
  { key: "maxFigures", metric: "figures", label: "Charts, diagrams and pictures per month" },
  { key: "maxScannedPages", metric: "scannedPages", label: "Scanned pages per month" }
];

const toDraft = (o: KnowledgeUsageLimits): LimitsDraft => ({
  maxPdfs: o.maxPdfs?.toString() ?? "",
  maxPages: o.maxPages?.toString() ?? "",
  maxFigures: o.maxFigures?.toString() ?? "",
  maxScannedPages: o.maxScannedPages?.toString() ?? "",
  enforce: o.enforce == null ? "" : o.enforce ? "true" : "false"
});

/** PUT /api/rag/usage/limits/{factoryId}: empty fields go back to the default. */
function LimitsDialog({ report, onClose, onSaved }: { report: KnowledgeUsageReport | null; onClose: () => void; onSaved: () => void }) {
  const toast = useToast();
  const [draft, setDraft] = useState<LimitsDraft>(toDraft({}));
  const [errors, setErrors] = useState<Record<string, string>>({});
  const [failure, setFailure] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  useEffect(() => {
    if (!report) return;
    setDraft(toDraft(report.overrides ?? {}));
    setErrors({});
    setFailure(null);
  }, [report]);

  async function save(e: React.FormEvent) {
    e.preventDefault();
    if (!report || busy) return;
    const next: Record<string, string> = {};
    const body: Record<string, number | boolean | null> = {};
    for (const f of FIELDS) {
      const raw = draft[f.key].trim();
      if (!raw) { body[f.key] = null; continue; }
      const n = Number(raw);
      if (!Number.isInteger(n) || n < 0 || n > 1_000_000) next[f.key] = "A whole number from 0 (no limit) to 1,000,000, or empty for the default.";
      else body[f.key] = n;
    }
    body.enforce = draft.enforce === "" ? null : draft.enforce === "true";
    setErrors(next);
    if (Object.keys(next).length) return;
    setBusy(true);
    setFailure(null);
    try {
      await apiJson<KnowledgeUsageReport>(`/api/rag/usage/limits/${report.factoryId}`, { method: "PUT", body });
      toast.push({ tone: "success", title: "Limits saved", description: `${report.factoryCode}: the new limits apply from now.` });
      onSaved();
    } catch (err) {
      setFailure(errorMessage(err));
    } finally {
      setBusy(false);
    }
  }

  return (
    <Modal
      open={!!report}
      onClose={onClose}
      locked={busy}
      title={report ? `Monthly limits · ${report.factoryCode}` : "Monthly limits"}
      description="Empty uses BunonBrain's default; 0 means no limit. A month starts at midnight, Bangladesh time."
      testId="kb-limits-dialog"
      footer={
        <>
          <Button variant="ghost" onClick={onClose} disabled={busy}>Cancel</Button>
          <Button variant="primary" type="submit" form="kb-limits-form" disabled={busy} data-testid="kb-limits-save">
            {busy ? "Saving…" : "Save limits"}
          </Button>
        </>
      }
    >
      <form id="kb-limits-form" onSubmit={save} noValidate className="space-y-4">
        {failure && <Callout tone="danger" title="Not saved">{failure}</Callout>}
        <div className="grid gap-4 sm:grid-cols-2">
          {FIELDS.map((f) => {
            const current = report?.metrics.find((m) => m.key === f.metric);
            return (
              <Field
                key={f.key}
                label={f.label}
                error={errors[f.key]}
                hint={current ? `Now ${current.limit > 0 ? current.limit.toLocaleString() : "no limit"} · used ${current.used.toLocaleString()}` : undefined}
              >
                {(p) => (
                  <Input
                    id={p.id}
                    aria-describedby={p.describedBy}
                    aria-invalid={p.invalid}
                    inputMode="numeric"
                    placeholder="Default"
                    value={draft[f.key]}
                    onChange={(e) => setDraft((d) => ({ ...d, [f.key]: e.target.value }))}
                    data-testid={`kb-limit-${f.key}`}
                  />
                )}
              </Field>
            );
          })}
          <Field label="When a limit is reached" className="sm:col-span-2">
            {(p) => (
              <Select id={p.id} aria-describedby={p.describedBy} value={draft.enforce} onChange={(e) => setDraft((d) => ({ ...d, enforce: e.target.value as LimitsDraft["enforce"] }))} data-testid="kb-limit-enforce">
                <option value="">Default (BunonBrain setting)</option>
                <option value="false">Warn only: still accept new PDFs</option>
                <option value="true">Refuse new PDFs until next month</option>
              </Select>
            )}
          </Field>
        </div>
      </form>
    </Modal>
  );
}
