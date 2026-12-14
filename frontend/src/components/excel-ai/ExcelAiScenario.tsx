"use client";

// Excel AI phase E6: the scenario panel (section 11.4) and the ruleset view. The
// panel starts from an allocation proposal of the person's own answer, lets them
// change its inputs and shows before/after. The server's allocator works it out
// from the proposal's stored inputs and the run's rules, without the language
// model; nothing is saved or changed.

import { useEffect, useState, type FormEvent } from "react";
import { FlaskConical, Play } from "lucide-react";
import { Button } from "@/components/ui/Button";
import { Callout } from "@/components/ui/Callout";
import { Drawer } from "@/components/ui/Drawer";
import { Field } from "@/components/ui/Field";
import { Input } from "@/components/ui/Input";
import { Modal } from "@/components/ui/Modal";
import { Skeleton } from "@/components/ui/Skeleton";
import { formatDate, formatNumber } from "@/lib/format";
import { useT } from "@/lib/useT";
import {
  excelAiScenarioApi, type ExcelAiRuleset, type ExcelAiScenarioBase, type ExcelAiScenarioWrite, type ExcelAiSimulation,
} from "@/lib/excelAi";
import { explainExcelAiError } from "@/components/excel-ai/ExcelAiDatasets";
import { TableView } from "@/components/excel-ai/ExcelAiAnswer";

type T = ReturnType<typeof useT>["t"];

export function rulesetName(t: T, r: ExcelAiRuleset): string {
  return r.version !== undefined ? t("excelAi.answer.rulesVersion", { version: r.version }) : t("excelAi.answer.rulesDefault");
}

// ── Ruleset ─────────────────────────────────────────────────────────────────

export function RulesetDialog({ ruleset, open, onClose }: { ruleset: ExcelAiRuleset; open: boolean; onClose: () => void }) {
  const { t } = useT();
  const pct = (v: number) => `${formatNumber(v)}%`;
  const rows: [string, string][] = [
    ["maxUtilizationPct", pct(ruleset.maxUtilizationPct)],
    ["overtimeEfficiencyPct", ruleset.overtimeEfficiencyPct !== undefined ? pct(ruleset.overtimeEfficiencyPct) : t("excelAi.ruleset.overtimeOwn")],
    ["changeoverLossPct", ruleset.changeoverLossPct > 0 ? pct(ruleset.changeoverLossPct) : t("excelAi.ruleset.none")],
    ["minBatch", ruleset.minBatch > 0 ? t("excelAi.ruleset.pieces", { count: formatNumber(ruleset.minBatch) }) : t("excelAi.ruleset.none")],
    ["atRiskMarginPct", pct(ruleset.atRiskMarginPct)],
    ["dhuThresholdPct", pct(ruleset.dhuThresholdPct)],
    ["reconcileTolerancePct", pct(ruleset.reconcileTolerancePct)],
  ];
  return (
    <Modal open={open} onClose={onClose} title={t("excelAi.ruleset.title")} description={t("excelAi.ruleset.intro")} testId="excel-ai-ruleset">
      <p className="mb-3 text-caption text-fg-secondary">
        {ruleset.version !== undefined ? t("excelAi.ruleset.version", { version: ruleset.version }) : t("excelAi.ruleset.defaults")}
      </p>
      <dl className="divide-y divide-border-subtle text-caption">
        {rows.map(([k, v]) => (
          <div key={k} className="flex items-start justify-between gap-4 py-2">
            <dt className="text-fg-secondary">{t(`excelAi.ruleset.${k}`)}</dt>
            <dd className="shrink-0 font-medium tabular-nums text-fg-primary">{v}</dd>
          </div>
        ))}
      </dl>
    </Modal>
  );
}

// ── Scenario panel ──────────────────────────────────────────────────────────

type Form = {
  label: string;
  hours: string;
  days: string;
  otLines: string[];
  efficiency: string;
  operators: string;
  unavailable: string[];
  material: string;
  quantity: string;
  dueDate: string;
};

const EMPTY: Form = { label: "", hours: "", days: "", otLines: [], efficiency: "", operators: "", unavailable: [], material: "", quantity: "", dueDate: "" };

const num = (s: string): number | undefined => (s.trim() === "" || Number.isNaN(Number(s)) ? undefined : Number(s));

function toRequest(base: string, f: Form): ExcelAiScenarioWrite {
  const hours = num(f.hours);
  const days = num(f.days);
  return {
    base,
    label: f.label.trim() || undefined,
    overtime: hours !== undefined || days !== undefined ? { hoursPerDay: hours ?? 0, days: days ?? 0, lines: f.otLines.length ? f.otLines : undefined } : undefined,
    efficiencyChangePts: num(f.efficiency),
    operatorsChange: num(f.operators),
    unavailableLines: f.unavailable.length ? f.unavailable : undefined,
    materialDelayDays: num(f.material),
    quantity: num(f.quantity),
    dueDate: f.dueDate || undefined,
  };
}

export function ScenarioPanel({ target, onClose }: { target: { runId: string; base: string } | null; onClose: () => void }) {
  const { t } = useT();
  const [info, setInfo] = useState<ExcelAiScenarioBase | null>(null);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [form, setForm] = useState<Form>(EMPTY);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [result, setResult] = useState<ExcelAiSimulation | null>(null);
  const runId = target?.runId;
  const base = target?.base;

  useEffect(() => {
    if (!runId || !base) return;
    let live = true;
    setInfo(null); setLoadError(null); setForm(EMPTY); setResult(null); setError(null);
    excelAiScenarioApi.base(runId, base).then((x) => { if (live) setInfo(x); }, (e: unknown) => { if (live) setLoadError(explainExcelAiError(t, e)); });
    return () => { live = false; };
    // t changes identity every render; the panel depends on the proposal only.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [runId, base]);

  const set = <K extends keyof Form>(k: K, v: Form[K]) => setForm((f) => ({ ...f, [k]: v }));
  const toggle = (k: "otLines" | "unavailable", line: string) =>
    setForm((f) => ({ ...f, [k]: f[k].includes(line) ? f[k].filter((x) => x !== line) : [...f[k], line] }));

  async function run(e: FormEvent) {
    e.preventDefault();
    if (!runId || !base) return;
    setBusy(true); setError(null);
    try { setResult(await excelAiScenarioApi.simulate(runId, toRequest(base, form))); }
    catch (err) { setError(explainExcelAiError(t, err)); }
    finally { setBusy(false); }
  }

  const lineBoxes = (k: "otLines" | "unavailable", legend: string) => info && (
    <fieldset className="space-y-1">
      <legend className="text-caption font-medium text-fg-secondary">{legend}</legend>
      <div className="flex flex-wrap gap-x-4 gap-y-1">
        {info.lines.map((l) => (
          <label key={l} className="inline-flex items-center gap-1.5 text-caption text-fg-primary">
            <input type="checkbox" checked={form[k].includes(l)} onChange={() => toggle(k, l)} />{l}
          </label>
        ))}
      </div>
    </fieldset>
  );

  return (
    <Drawer open={!!target} onClose={onClose} width="w-[34rem] max-w-full"
      title={<span className="inline-flex items-center gap-2"><FlaskConical size={16} aria-hidden />{t("excelAi.simulate.title")}</span>}>
      <div className="space-y-4" data-testid="excel-ai-scenario">
        <p className="text-caption text-fg-secondary">{t("excelAi.simulate.intro")}</p>
        {loadError ? <Callout tone="danger">{loadError}</Callout>
          : !info ? <><p className="sr-only" role="status">{t("excelAi.simulate.loading")}</p><Skeleton className="h-48" /></>
          : (
            <>
              <p className="rounded-md bg-surface-2 p-2 text-caption text-fg-secondary" data-testid="excel-ai-scenario-base">
                {t("excelAi.simulate.base", {
                  base: info.base, requested: formatNumber(info.requested), from: formatDate(info.from), to: formatDate(info.to),
                  smv: formatNumber(info.smv), rules: rulesetName(t, info.ruleset),
                })}
              </p>
              <form className="space-y-3" onSubmit={(e) => void run(e)}>
                <Field label={t("excelAi.simulate.name")}>
                  {({ id }) => <Input id={id} value={form.label} maxLength={80} placeholder={t("excelAi.simulate.namePlaceholder")} onChange={(e) => set("label", e.target.value)} />}
                </Field>
                <fieldset className="space-y-2 rounded-md border border-border-subtle p-3">
                  <legend className="px-1 text-caption font-medium text-fg-primary">{t("excelAi.simulate.overtime")}</legend>
                  <div className="grid grid-cols-2 gap-3">
                    <Field label={t("excelAi.simulate.hoursPerDay")}>
                      {({ id }) => <Input id={id} type="number" min={0} max={8} step={0.5} inputMode="decimal" value={form.hours} onChange={(e) => set("hours", e.target.value)} data-testid="excel-ai-scenario-hours" />}
                    </Field>
                    <Field label={t("excelAi.simulate.days")}>
                      {({ id }) => <Input id={id} type="number" min={1} max={93} step={1} inputMode="numeric" value={form.days} onChange={(e) => set("days", e.target.value)} data-testid="excel-ai-scenario-days" />}
                    </Field>
                  </div>
                  {lineBoxes("otLines", t("excelAi.simulate.overtimeLines"))}
                </fieldset>
                <div className="grid grid-cols-2 gap-3">
                  <Field label={t("excelAi.simulate.efficiency")}>
                    {({ id }) => <Input id={id} type="number" min={-100} max={100} step={1} value={form.efficiency} onChange={(e) => set("efficiency", e.target.value)} />}
                  </Field>
                  <Field label={t("excelAi.simulate.operators")}>
                    {({ id }) => <Input id={id} type="number" step={1} value={form.operators} onChange={(e) => set("operators", e.target.value)} />}
                  </Field>
                  <Field label={t("excelAi.simulate.material")}>
                    {({ id }) => <Input id={id} type="number" min={0} max={60} step={1} value={form.material} onChange={(e) => set("material", e.target.value)} />}
                  </Field>
                  <Field label={t("excelAi.simulate.dueDate")}>
                    {({ id }) => <Input id={id} type="date" value={form.dueDate} onChange={(e) => set("dueDate", e.target.value)} />}
                  </Field>
                  <Field label={t("excelAi.simulate.quantity")} hint={info.requests > 1 ? t("excelAi.simulate.quantityMany") : undefined}>
                    {({ id, describedBy }) => <Input id={id} type="number" min={1} step={1} disabled={info.requests > 1} aria-describedby={describedBy}
                      placeholder={formatNumber(info.requested)} value={form.quantity} onChange={(e) => set("quantity", e.target.value)} />}
                  </Field>
                </div>
                {lineBoxes("unavailable", t("excelAi.simulate.unavailable"))}
                {error && <Callout tone="danger" testId="excel-ai-scenario-error">{error}</Callout>}
                <Button type="submit" iconLeft={<Play size={14} />} disabled={busy} data-testid="excel-ai-scenario-run">
                  {busy ? t("excelAi.simulate.running") : t("excelAi.simulate.run")}
                </Button>
              </form>
            </>
          )}

        {result && (
          <section className="space-y-2 border-t border-border-subtle pt-3" aria-live="polite" data-testid="excel-ai-scenario-result">
            <h3 className="text-body font-medium text-fg-primary">{t("excelAi.simulate.result")}</h3>
            <p className="text-caption text-fg-secondary">
              {t("excelAi.simulate.unallocated", { before: formatNumber(result.unallocatedBefore), after: formatNumber(result.unallocatedAfter) })}{" "}
              {t("excelAi.simulate.allocated", { before: formatNumber(result.allocatedBefore), after: formatNumber(result.allocatedAfter) })}
            </p>
            {result.table.ok && result.table.block.type === "table"
              ? <TableView block={result.table.block} testId="excel-ai-scenario-table" />
              : <Callout tone="warning">{t("excelAi.answer.badBlock", { type: "table" })}</Callout>}
            {result.warnings.length > 0 && (
              <Callout tone="warning"><p className="font-medium">{t("excelAi.simulate.warnings")}</p>
                <ul className="list-disc pl-4">{result.warnings.map((w, i) => <li key={i}>{w}</li>)}</ul></Callout>
            )}
            <details className="text-caption text-fg-secondary">
              <summary className="cursor-pointer">{t("excelAi.simulate.assumptions")}</summary>
              <ul className="mt-1 list-disc pl-5">{result.assumptions.map((a, i) => <li key={i}>{a}</li>)}</ul>
            </details>
            <p className="text-caption text-fg-tertiary">{t("excelAi.simulate.nothingSaved")}</p>
          </section>
        )}
      </div>
    </Drawer>
  );
}
