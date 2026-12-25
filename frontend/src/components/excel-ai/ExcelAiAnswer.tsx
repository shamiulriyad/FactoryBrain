"use client";

// Excel AI phases E4 and E6: the assistant's answer. Each block is rendered from what the
// server checked: tables and charts carry the tool result's own numbers, warnings are
// server notices (excelAi.notice.<code>) or the model's words, sources are the data the
// run read, and the actions are the ones the server says this person may take. A block
// the page can't read shows a small error card. Tables sort, copy and page; charts have
// axis labels, a data-table alternative and a full-size view. "How I got this" opens the
// run's trace (every step, inputs with personal values already redacted by the server).

import { useEffect, useMemo, useRef, useState } from "react";
import {
  AlertTriangle, ArrowDown, ArrowUp, ArrowUpDown, BarChart3, BookmarkPlus, CheckCircle2, CircleHelp, ClipboardCopy, Database, Download, FileDown,
  FileSpreadsheet, FlaskConical, ListTree, Send, ShieldAlert, Sparkles, Table2, ThumbsDown, ThumbsUp,
} from "lucide-react";
import { Bar, BarChart, CartesianGrid, Cell, Legend, Line, LineChart, Pie, PieChart, ResponsiveContainer, Tooltip, XAxis, YAxis } from "recharts";
import { Badge, type BadgeTone } from "@/components/ui/Badge";
import { Button } from "@/components/ui/Button";
import { Callout } from "@/components/ui/Callout";
import { Modal } from "@/components/ui/Modal";
import { Skeleton } from "@/components/ui/Skeleton";
import { useToast } from "@/components/ui/Toast";
import { roleLabel } from "@/lib/access";
import { formatDate, formatDateTime, formatNumber } from "@/lib/format";
import { useT } from "@/lib/useT";
import {
  excelAiActionApi, excelAiInsightApi, excelAiRunApi, type ActionItem, type AnswerBlock, type ChartBlock, type ExcelAiAnswer, type ExcelAiStep, type ExcelAiTrace, type ParsedBlock,
  type StepLabel, type TableBlock,
} from "@/lib/excelAi";
import { explainExcelAiError, maybe } from "@/components/excel-ai/ExcelAiDatasets";
import { ApplyDialog, SaveTemplateDialog } from "@/components/excel-ai/ExcelAiActions";

type T = ReturnType<typeof useT>["t"];
type Cell = string | number | boolean | null;

const SERIES_COLORS = ["var(--chart-1)", "var(--info)", "var(--risk-medium)", "var(--risk-low)", "var(--risk-high)", "var(--fg-tertiary)"];
const CONFIDENCE_TONE: Record<string, BadgeTone> = { high: "success", medium: "warning", low: "danger" };
/** Rows shown before "Show all"; then pages of this size. */
const PAGE_ROWS = 20;

/** A server notice (excelAi.notice.<code>) with its parameters, or the generic one. */
export function noticeText(t: T, code: string, params?: Record<string, string>): string {
  const s = maybe(t, `excelAi.notice.${code}`, params);
  return s && !/\{\w+\}/.test(s) ? s : t("excelAi.notice.generic");
}

/** What a step shows while it runs: excelAi.progress.<code>, with the file or source it works on. */
export function progressText(t: T, label: StepLabel): string {
  const p = label.params;
  const s = maybe(t, `excelAi.progress.${label.code}`, { file: p.file ?? "", sheet: p.sheet ?? "", source: p.source ?? "", scenario: p.scenario ?? "" });
  return s ? s.replace(/\s*\(\s*\)|\s*·\s*$/g, "").trim() : t("excelAi.progress.working");
}

/** The ruleset an answer used ("id:version"), as people read it. */
export function rulesText(t: T, ruleset: string | undefined): string {
  const version = ruleset?.split(":")[1];
  return t("excelAi.answer.rules", { label: version ? t("excelAi.answer.rulesVersion", { version }) : t("excelAi.answer.rulesDefault") });
}

function cellText(v: Cell | undefined): string {
  if (v === null || v === undefined) return "—";
  if (typeof v === "number") return formatNumber(v);
  if (typeof v === "boolean") return v ? "✓" : "✗";
  return v;
}

/** Server column names (added_before) read as words when the model gave no label. */
function columnLabel(c: TableBlock["columns"][number]): string {
  const base = c.label !== c.key ? c.label : c.key.replace(/_/g, " ").replace(/^\w/, (x) => x.toUpperCase());
  return c.unit ? `${base} (${c.unit})` : base;
}

// ── Answer ──────────────────────────────────────────────────────────────────

export type AnswerHandlers = {
  /** Pick a clarification option (sends it as the next question). */
  onPick?: (option: string) => void;
  canPick?: boolean;
  /** Open the scenario panel on a proposal of this answer. */
  onSimulate?: (runId: string, base: string) => void;
  /** The person may save answers as templates. */
  canSaveTemplate?: boolean;
};

export function AnswerView({ answer, onPick, canPick, onSimulate, canSaveTemplate }: { answer: ExcelAiAnswer } & AnswerHandlers) {
  const { t } = useT();
  const toast = useToast();
  const [traceOpen, setTraceOpen] = useState(false);
  const [chartOpen, setChartOpen] = useState(false);
  const [apply, setApply] = useState<{ runId: string; base: string } | null>(null);
  const [saving, setSaving] = useState(false);
  const [exporting, setExporting] = useState(false);

  async function exportAnswer() {
    setExporting(true);
    try { toast.push({ tone: "success", title: t("excelAi.actions.exported", { name: await excelAiActionApi.exportRun(answer.runId) }) }); }
    catch (e) { toast.push({ tone: "error", title: explainExcelAiError(t, e) }); }
    finally { setExporting(false); }
  }
  const chart = answer.blocks.find((b): b is { ok: true; block: ChartBlock } => b.ok && b.block.type === "chart")?.block ?? null;
  return (
    <div className="space-y-3" data-testid="excel-ai-answer" lang={answer.language === "bn" ? "bn" : undefined}>
      {answer.blocks.map((b, i) => (
        <BlockView key={i} parsed={b} onPick={onPick} canPick={canPick} busy={exporting}
          onAction={(a) => {
            if (a.id === "chart") setChartOpen(true);
            else if (a.id === "simulate" && a.target) onSimulate?.(answer.runId, a.target);
            else if (a.id === "export") void exportAnswer();
            else if (a.id === "apply_draft" && a.target) setApply({ runId: answer.runId, base: a.target });
          }} />
      ))}
      <div className="flex flex-wrap items-center gap-2 border-t border-border-subtle pt-2 text-caption text-fg-tertiary" data-testid="excel-ai-answer-footer">
        {answer.aiGenerated
          ? <Badge tone="neutral"><Sparkles size={12} className="mr-1 inline" aria-hidden />{t("excelAi.chat.aiLabel")}</Badge>
          : <Badge tone="neutral" testId="excel-ai-no-model">{t("excelAi.answer.noModel")}</Badge>}
        {answer.verified
          ? <Badge tone="success"><CheckCircle2 size={12} className="mr-1 inline" aria-hidden />{t("excelAi.answer.verified")}</Badge>
          : <Badge tone="warning" testId="excel-ai-unverified"><AlertTriangle size={12} className="mr-1 inline" aria-hidden />{t("excelAi.answer.unverified")}</Badge>}
        {answer.modelName && <span>{t("excelAi.answer.model", { model: answer.modelName })}</span>}
        <span>{t("excelAi.chips.promptVersion", { version: answer.promptVersion })}</span>
        <span data-testid="excel-ai-answer-rules">{rulesText(t, answer.ruleset)}</span>
        {answer.dataAsOf && <span>{t("excelAi.answer.dataAsOf", { time: formatDateTime(answer.dataAsOf) })}</span>}
        <Button size="sm" variant="ghost" iconLeft={<ListTree size={14} />} onClick={() => setTraceOpen(true)} data-testid="excel-ai-how">
          {t("excelAi.answer.how")}
        </Button>
        {canSaveTemplate && (
          <Button size="sm" variant="ghost" iconLeft={<BookmarkPlus size={14} />} onClick={() => setSaving(true)} data-testid="excel-ai-save-template">
            {t("excelAi.templates.saveTitle")}
          </Button>
        )}
      </div>
      <FeedbackBar runId={answer.runId} />
      <TraceDialog runId={traceOpen ? answer.runId : null} onClose={() => setTraceOpen(false)} />
      <ApplyDialog target={apply} onClose={() => setApply(null)} />
      <SaveTemplateDialog runId={saving ? answer.runId : null} onClose={() => setSaving(false)} />
      {chart && <ChartDialog block={chart} open={chartOpen} onClose={() => setChartOpen(false)} />}
    </div>
  );
}

/** Thumbs up or down on the answer, with an optional reason (kept for evaluation; a new rating replaces the last). */
function FeedbackBar({ runId }: { runId: string }) {
  const { t } = useT();
  const toast = useToast();
  const [rating, setRating] = useState<"up" | "down" | null>(null);
  const [asking, setAsking] = useState(false);
  const [reason, setReason] = useState("");
  const [busy, setBusy] = useState(false);

  async function send(r: "up" | "down", why?: string) {
    setBusy(true);
    try {
      await excelAiInsightApi.feedback(runId, r, why);
      setRating(r);
      setAsking(r === "down" && why === undefined);
      if (why !== undefined) toast.push({ tone: "success", title: t("excelAi.feedback.thanks") });
    } catch (e) { toast.push({ tone: "error", title: explainExcelAiError(t, e) }); }
    finally { setBusy(false); }
  }

  return (
    <div className="flex flex-wrap items-center gap-2 text-caption text-fg-tertiary" data-testid="excel-ai-feedback">
      <span>{t("excelAi.feedback.ask")}</span>
      <Button size="sm" variant={rating === "up" ? "secondary" : "ghost"} aria-pressed={rating === "up"} disabled={busy} iconLeft={<ThumbsUp size={14} />}
        onClick={() => void send("up")} data-testid="excel-ai-feedback-up">{t("excelAi.feedback.up")}</Button>
      <Button size="sm" variant={rating === "down" ? "secondary" : "ghost"} aria-pressed={rating === "down"} disabled={busy} iconLeft={<ThumbsDown size={14} />}
        onClick={() => void send("down")} data-testid="excel-ai-feedback-down">{t("excelAi.feedback.down")}</Button>
      {rating && !asking && <span role="status">{t("excelAi.feedback.saved")}</span>}
      {asking && (
        <form className="flex w-full flex-wrap gap-2" onSubmit={(e) => { e.preventDefault(); void send("down", reason); }}>
          <input value={reason} maxLength={500} onChange={(e) => setReason(e.target.value)} placeholder={t("excelAi.feedback.why")} aria-label={t("excelAi.feedback.why")}
            className="min-w-[16rem] flex-1 rounded-md border border-border-subtle bg-surface-1 px-2 py-1 text-caption" data-testid="excel-ai-feedback-reason" />
          <Button size="sm" type="submit" disabled={busy}>{t("excelAi.feedback.send")}</Button>
        </form>
      )}
    </div>
  );
}

function BlockView({ parsed, onPick, canPick, onAction, busy }: { parsed: ParsedBlock; onPick?: (option: string) => void; canPick?: boolean; onAction: (a: ActionItem) => void; busy?: boolean }) {
  const { t } = useT();
  if (!parsed.ok) {
    return <Callout tone="warning" testId="excel-ai-bad-block">{t("excelAi.answer.badBlock", { type: parsed.type })}</Callout>;
  }
  const b: AnswerBlock = parsed.block;
  switch (b.type) {
    case "summary":
      return (
        <div data-testid="excel-ai-summary">
          <p className="whitespace-pre-line text-body text-fg-primary">{b.text}</p>
          <div className="mt-1 flex flex-wrap gap-2">
            <Badge tone={CONFIDENCE_TONE[b.confidence] ?? "neutral"}>{t(`excelAi.answer.confidence.${b.confidence}`)}</Badge>
            {b.dataQuality === "warnings" && <Badge tone="warning">{t("excelAi.answer.qualityWarnings")}</Badge>}
          </div>
        </div>
      );
    case "table":
      return <TableView block={b} />;
    case "chart":
      return <ChartView block={b} />;
    case "decision":
      return (
        <div className="rounded-md border border-border-subtle bg-surface-2 p-3" data-testid="excel-ai-decision">
          <p className="text-caption font-medium uppercase tracking-wide text-fg-tertiary">{t("excelAi.answer.decision")}</p>
          <p className="mt-1 font-medium text-fg-primary">{b.recommendation}</p>
          <DecisionList title={t("excelAi.answer.rationale")} items={b.rationale} />
          <DecisionList title={t("excelAi.answer.alternatives")} items={b.alternatives} />
          <DecisionList title={t("excelAi.answer.risks")} items={b.risks} />
          <DecisionList title={t("excelAi.answer.assumptions")} items={b.assumptions} />
          {b.needsApprovalFrom.length > 0 && (
            <p className="mt-2 text-caption text-fg-secondary">
              {t("excelAi.answer.needsApproval", { roles: b.needsApprovalFrom.map(roleLabel).join(", ") })}
            </p>
          )}
        </div>
      );
    case "warnings":
      return (
        <Callout tone="warning" testId="excel-ai-warnings">
          <ul className="list-disc space-y-1 pl-4">
            {b.items.map((w, i) => <li key={i}>{w.code ? noticeText(t, w.code, w.params) : w.text}</li>)}
          </ul>
        </Callout>
      );
    case "clarification":
      return (
        <div className="rounded-md border border-border-subtle p-3" data-testid="excel-ai-clarification">
          <p className="flex items-start gap-2 text-fg-primary"><CircleHelp size={16} className="mt-0.5 shrink-0 text-fg-tertiary" aria-hidden />{b.question}</p>
          {b.options.length > 0 && (
            <div className="mt-2 flex flex-wrap gap-2">
              {b.options.map((o) => (
                <Button key={o} size="sm" variant="secondary" disabled={!canPick || !onPick} onClick={() => onPick?.(o)}>{o}</Button>
              ))}
            </div>
          )}
        </div>
      );
    case "actions":
      return <ActionsView items={b.items} onAction={onAction} busy={busy} />;
    case "sources":
      return (
        <div className="text-caption text-fg-secondary" data-testid="excel-ai-sources">
          <p className="font-medium text-fg-tertiary">{t("excelAi.answer.sources")}</p>
          <ul className="mt-1 space-y-1">
            {b.internal.map((s) => (
              <li key={s.queryHash} className="flex items-start gap-1.5">
                <Database size={12} className="mt-0.5 shrink-0" aria-hidden />
                <span>
                  {t("excelAi.answer.sourceInternal", { title: s.title, from: formatDate(s.from), to: formatDate(s.to) })}
                  {s.asOf ? ` · ${t("excelAi.answer.dataAsOf", { time: formatDateTime(s.asOf) })}` : ""}
                  {s.dataSource === "SIMULATED" ? ` · ${t("excelAi.answer.simulated")}` : ""}
                </span>
              </li>
            ))}
            {b.external.map((s) => (
              <li key={`${s.datasetId}:${s.sheet}`} className="flex items-start gap-1.5">
                <FileSpreadsheet size={12} className="mt-0.5 shrink-0" aria-hidden />
                <span>{t("excelAi.answer.sourceFile", { file: s.file, sheet: s.sheet })}</span>
              </li>
            ))}
          </ul>
        </div>
      );
  }
}

function DecisionList({ title, items }: { title: string; items: string[] }) {
  if (items.length === 0) return null;
  return (
    <div className="mt-2">
      <p className="text-caption font-medium text-fg-secondary">{title}</p>
      <ul className="list-disc pl-5 text-caption text-fg-secondary">{items.map((x, i) => <li key={i}>{x}</li>)}</ul>
    </div>
  );
}

// ── Actions ─────────────────────────────────────────────────────────────────

const ACTION_ICONS: Record<ActionItem["id"], typeof FileDown> = { export: FileDown, apply_draft: Send, chart: BarChart3, simulate: FlaskConical };

function ActionsView({ items, onAction, busy }: { items: ActionItem[]; onAction: (a: ActionItem) => void; busy?: boolean }) {
  const { t } = useT();
  return (
    <div role="group" aria-label={t("excelAi.actions.label")} className="flex flex-wrap gap-2" data-testid="excel-ai-actions">
      {items.map((a) => {
        const Icon = ACTION_ICONS[a.id];
        const reason = !a.enabled ? t(a.disabledReason ?? "excelAi.reason.noPermission") : null;
        const id = `excel-ai-action-${a.id}-${a.target ?? "x"}`;
        return (
          <span key={a.id} className="inline-flex flex-col">
            <Button size="sm" variant={a.id === "apply_draft" ? "primary" : "secondary"} iconLeft={<Icon size={14} />} disabled={!!reason || (a.id === "export" && busy)}
              title={reason ?? undefined} aria-describedby={reason ? id : undefined} onClick={() => onAction(a)} data-testid={`excel-ai-action-${a.id}`}>
              {t(`excelAi.actions.${a.id}`)}
            </Button>
            {reason && <span id={id} className="sr-only">{reason}</span>}
          </span>
        );
      })}
    </div>
  );
}

// ── Tables ──────────────────────────────────────────────────────────────────

type Sort = { col: number; dir: "asc" | "desc" } | null;

function compare(a: Cell | undefined, b: Cell | undefined): number {
  if (a === null || a === undefined) return b === null || b === undefined ? 0 : 1; // empty cells last
  if (b === null || b === undefined) return -1;
  if (typeof a === "number" && typeof b === "number") return a - b;
  return String(a).localeCompare(String(b), undefined, { numeric: true, sensitivity: "base" });
}

export function TableView({ block, testId = "excel-ai-table" }: { block: TableBlock; testId?: string }) {
  const { t } = useT();
  const toast = useToast();
  const [sort, setSort] = useState<Sort>(null);
  const [all, setAll] = useState(false);
  const [page, setPage] = useState(0);
  const numeric = block.columns.map((c) => c.type === "number");
  const rows = useMemo(() => {
    if (!sort) return block.rows;
    const sorted = [...block.rows].sort((x, y) => compare(x[sort.col], y[sort.col]));
    return sort.dir === "desc" ? sorted.reverse() : sorted;
  }, [block.rows, sort]);
  const pages = Math.max(1, Math.ceil(rows.length / PAGE_ROWS));
  const paged = rows.length > PAGE_ROWS && !all;
  const shown = paged ? rows.slice(page * PAGE_ROWS, (page + 1) * PAGE_ROWS) : rows;

  function toggle(col: number) {
    setSort((s) => (s?.col !== col ? { col, dir: numeric[col] ? "desc" : "asc" } : { col, dir: s.dir === "asc" ? "desc" : "asc" }));
    setPage(0);
  }

  async function copy() {
    // Tab-separated, so it pastes into Excel as cells. Raw numbers, not formatted ones.
    const line = (cells: (Cell | undefined)[]) => cells.map((v) => (v === null || v === undefined ? "" : String(v).replace(/[\t\r\n]+/g, " "))).join("\t");
    const text = [line(block.columns.map(columnLabel)), ...rows.map(line), ...(block.totals ? [line(block.totals.map((v, i) => (i === 0 && v === null ? t("excelAi.answer.total") : v)))] : [])].join("\n");
    try { await navigator.clipboard.writeText(text); toast.push({ tone: "success", title: t("excelAi.answer.copied") }); }
    catch { toast.push({ tone: "error", title: t("excelAi.answer.copyFailed") }); }
  }

  return (
    <figure className="space-y-1" data-testid={testId}>
      <div className="flex flex-wrap items-center justify-between gap-2">
        <figcaption className="text-caption font-medium text-fg-primary">{block.title}</figcaption>
        <Button size="sm" variant="ghost" iconLeft={<ClipboardCopy size={14} />} onClick={() => void copy()} data-testid="excel-ai-table-copy">{t("excelAi.answer.copy")}</Button>
      </div>
      <div className="max-h-[420px] overflow-auto rounded-md border border-border-subtle">
        <table className="w-full text-caption">
          <thead className="sticky top-0 z-[1] bg-surface-2">
            <tr>
              {block.columns.map((c, i) => {
                const label = columnLabel(c);
                const active = sort?.col === i;
                const SortIcon = !active ? ArrowUpDown : sort.dir === "asc" ? ArrowUp : ArrowDown;
                return (
                  <th key={c.key} scope="col" aria-sort={active ? (sort.dir === "asc" ? "ascending" : "descending") : "none"}
                    className={`px-2 py-1.5 font-medium text-fg-secondary ${numeric[i] ? "text-right" : "text-left"}`}>
                    <button type="button" onClick={() => toggle(i)} aria-label={t("excelAi.answer.sortBy", { column: label })}
                      className={`inline-flex items-center gap-1 hover:text-fg-primary ${numeric[i] ? "flex-row-reverse" : ""}`}>
                      <span>{label}</span><SortIcon size={12} aria-hidden className={active ? "text-fg-primary" : "text-fg-tertiary"} />
                    </button>
                  </th>
                );
              })}
            </tr>
          </thead>
          <tbody className="divide-y divide-border-subtle">
            {shown.map((r, ri) => (
              <tr key={ri}>
                {r.map((v, ci) => <td key={ci} className={`px-2 py-1 text-fg-primary ${numeric[ci] ? "text-right tabular-nums" : ""}`}>{cellText(v)}</td>)}
              </tr>
            ))}
          </tbody>
          {block.totals && (
            <tfoot className="border-t border-border-strong bg-surface-2 font-medium">
              <tr>
                {block.totals.map((v, ci) => (
                  <td key={ci} className={`px-2 py-1 ${numeric[ci] ? "text-right tabular-nums" : ""}`}>{ci === 0 && v === null ? t("excelAi.answer.total") : v === null ? "" : cellText(v)}</td>
                ))}
              </tr>
            </tfoot>
          )}
        </table>
      </div>
      {rows.length > PAGE_ROWS && (
        <div className="flex flex-wrap items-center gap-2 text-caption text-fg-secondary" data-testid="excel-ai-table-pager">
          {paged && <>
            <Button size="sm" variant="ghost" disabled={page === 0} onClick={() => setPage((p) => p - 1)}>{t("excelAi.answer.previous")}</Button>
            <span aria-live="polite">{t("excelAi.answer.page", { page: page + 1, pages })}</span>
            <Button size="sm" variant="ghost" disabled={page >= pages - 1} onClick={() => setPage((p) => p + 1)}>{t("excelAi.answer.next")}</Button>
          </>}
          <Button size="sm" variant="ghost" onClick={() => { setAll((x) => !x); setPage(0); }}>
            {all ? t("excelAi.answer.showFewer") : t("excelAi.answer.showAll", { count: formatNumber(rows.length) })}
          </Button>
        </div>
      )}
      <p className="text-caption text-fg-tertiary">
        {block.sourceLabel}
        {block.truncated ? ` · ${t("excelAi.answer.truncated", { shown: block.rows.length, total: block.totalRows })}` : ""}
        {block.hiddenGroups > 0 ? ` · ${t("excelAi.answer.hiddenGroups", { count: block.hiddenGroups })}` : ""}
      </p>
      {block.notes.length > 0 && <ul className="list-disc pl-5 text-caption text-fg-tertiary">{block.notes.map((n, i) => <li key={i}>{n}</li>)}</ul>}
    </figure>
  );
}

// ── Charts ──────────────────────────────────────────────────────────────────

function yAxisLabel(block: ChartBlock): string | undefined {
  const units = Array.from(new Set(block.series.map((s) => s.unit).filter((u): u is string => !!u)));
  return units.length === 1 ? units[0] : undefined;
}

function ChartCanvas({ block, height }: { block: ChartBlock; height: number }) {
  const { t } = useT();
  const data = useMemo(() => block.categories.map((c, i) => {
    const row: Record<string, string | number | null> = { x: c };
    block.series.forEach((s) => { row[s.key] = s.values[i] ?? null; });
    return row;
  }), [block]);
  const axis = { tick: { fill: "var(--fg-tertiary)", fontSize: 11 }, tickLine: false } as const;
  const yUnit = yAxisLabel(block);
  const tooltip = (
    <Tooltip
      formatter={(v: unknown, name: unknown) => [typeof v === "number" ? formatNumber(v) : String(v ?? "—"), String(name)]}
      contentStyle={{ background: "var(--surface-1)", border: "1px solid var(--border-subtle)", fontSize: 12 }}
    />
  );
  const xAxis = (
    <XAxis dataKey="x" {...axis} axisLine={{ stroke: "var(--border-subtle)" }} minTickGap={8}
      label={{ value: block.xLabel, position: "insideBottom", offset: -4, fill: "var(--fg-tertiary)", fontSize: 11 }} />
  );
  const yAxis = (
    <YAxis {...axis} axisLine={false} width={64} tickFormatter={(v: number) => formatNumber(v)}
      label={yUnit ? { value: yUnit, angle: -90, position: "insideLeft", fill: "var(--fg-tertiary)", fontSize: 11 } : undefined} />
  );
  const pie = block.kind === "pie" ? block.series[0] : null;
  const margin = { top: 8, right: 8, bottom: 16, left: 4 };
  return (
    <div style={{ height }} className="w-full" role="img" aria-label={t("excelAi.answer.chartLabel", { title: block.title })}>
      <ResponsiveContainer width="100%" height="100%">
        {pie ? (
          <PieChart>
            <Pie data={data} dataKey={pie.key} nameKey="x" outerRadius="80%" isAnimationActive={false}>
              {data.map((_, i) => <Cell key={i} fill={SERIES_COLORS[i % SERIES_COLORS.length]} />)}
            </Pie>
            {tooltip}
            <Legend wrapperStyle={{ fontSize: 11 }} />
          </PieChart>
        ) : block.kind === "line" ? (
          <LineChart data={data} margin={margin}>
            <CartesianGrid stroke="var(--border-subtle)" strokeDasharray="3 3" vertical={false} />
            {xAxis}{yAxis}{tooltip}
            {block.series.length > 1 && <Legend verticalAlign="top" wrapperStyle={{ fontSize: 11 }} />}
            {block.series.map((s, i) => (
              <Line key={s.key} type="monotone" dataKey={s.key} name={s.label} stroke={SERIES_COLORS[i % SERIES_COLORS.length]} strokeWidth={2}
                dot={{ r: 3 }} connectNulls={false} isAnimationActive={false} />
            ))}
          </LineChart>
        ) : (
          <BarChart data={data} margin={margin}>
            <CartesianGrid stroke="var(--border-subtle)" strokeDasharray="3 3" vertical={false} />
            {xAxis}{yAxis}{tooltip}
            {block.series.length > 1 && <Legend verticalAlign="top" wrapperStyle={{ fontSize: 11 }} />}
            {block.series.map((s, i) => (
              <Bar key={s.key} dataKey={s.key} name={s.label} fill={SERIES_COLORS[i % SERIES_COLORS.length]}
                stackId={block.kind === "stacked" ? "s" : undefined} isAnimationActive={false} />
            ))}
          </BarChart>
        )}
      </ResponsiveContainer>
    </div>
  );
}

/** The chart's numbers as a table: the accessible alternative to the drawing. */
function ChartTable({ block }: { block: ChartBlock }) {
  return (
    <div className="max-h-72 overflow-auto rounded-md border border-border-subtle" data-testid="excel-ai-chart-table">
      <table className="w-full text-caption">
        <thead className="sticky top-0 bg-surface-2">
          <tr>
            <th scope="col" className="px-2 py-1.5 text-left font-medium text-fg-secondary">{block.xLabel}</th>
            {block.series.map((s) => <th key={s.key} scope="col" className="px-2 py-1.5 text-right font-medium text-fg-secondary">{s.unit ? `${s.label} (${s.unit})` : s.label}</th>)}
          </tr>
        </thead>
        <tbody className="divide-y divide-border-subtle">
          {block.categories.map((c, i) => (
            <tr key={`${c}-${i}`}>
              <th scope="row" className="px-2 py-1 text-left font-normal text-fg-primary">{c}</th>
              {block.series.map((s) => <td key={s.key} className="px-2 py-1 text-right tabular-nums text-fg-primary">{cellText(s.values[i] ?? null)}</td>)}
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

function ChartView({ block }: { block: ChartBlock }) {
  const { t } = useT();
  const [asTable, setAsTable] = useState(false);
  return (
    <figure className="space-y-1" data-testid="excel-ai-chart">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <figcaption className="text-caption font-medium text-fg-primary">{block.title}</figcaption>
        <Button size="sm" variant="ghost" iconLeft={asTable ? <BarChart3 size={14} /> : <Table2 size={14} />} aria-pressed={asTable}
          onClick={() => setAsTable((x) => !x)} data-testid="excel-ai-chart-toggle">
          {asTable ? t("excelAi.answer.chartView") : t("excelAi.answer.dataTable")}
        </Button>
      </div>
      {asTable ? <ChartTable block={block} /> : <ChartCanvas block={block} height={256} />}
      <p className="text-caption text-fg-tertiary">{t("excelAi.answer.chartFrom", { ids: block.provenance.join(", ") })}</p>
    </figure>
  );
}

function ChartDialog({ block, open, onClose }: { block: ChartBlock; open: boolean; onClose: () => void }) {
  const { t } = useT();
  const ref = useRef<HTMLDivElement>(null);
  const [asTable, setAsTable] = useState(false);

  function download() {
    const svg = ref.current?.querySelector("svg.recharts-surface");
    if (!svg) return;
    const clone = svg.cloneNode(true) as SVGSVGElement;
    clone.setAttribute("xmlns", "http://www.w3.org/2000/svg");
    // CSS variables don't travel with the file: write the colours in.
    const style = getComputedStyle(document.documentElement);
    const text = new XMLSerializer().serializeToString(clone).replace(/var\((--[\w-]+)\)/g, (_, v: string) => style.getPropertyValue(v).trim() || "#888");
    const url = URL.createObjectURL(new Blob([text], { type: "image/svg+xml" }));
    const a = document.createElement("a");
    a.href = url;
    a.download = `${block.title.replace(/[^\p{L}\p{N}]+/gu, "_").replace(/^_|_$/g, "") || "chart"}.svg`;
    a.click();
    URL.revokeObjectURL(url);
  }

  return (
    <Modal open={open} onClose={onClose} title={block.title} description={t("excelAi.answer.fullChart")} className="max-w-5xl" testId="excel-ai-chart-dialog"
      footer={<>
        <Button variant="secondary" iconLeft={asTable ? <BarChart3 size={14} /> : <Table2 size={14} />} aria-pressed={asTable} onClick={() => setAsTable((x) => !x)}>
          {asTable ? t("excelAi.answer.chartView") : t("excelAi.answer.dataTable")}
        </Button>
        <Button variant="secondary" iconLeft={<Download size={14} />} disabled={asTable} onClick={download} data-testid="excel-ai-chart-download">{t("excelAi.answer.download")}</Button>
      </>}>
      <div ref={ref}>{asTable ? <ChartTable block={block} /> : <ChartCanvas block={block} height={460} />}</div>
    </Modal>
  );
}

// ── How I got this ──────────────────────────────────────────────────────────

const STEP_TONE: Record<ExcelAiStep["status"], BadgeTone> = { OK: "success", ERROR: "warning", DENIED: "danger" };

function TraceDialog({ runId, onClose }: { runId: string | null; onClose: () => void }) {
  const { t } = useT();
  const [trace, setTrace] = useState<ExcelAiTrace | null>(null);
  const [error, setError] = useState<string | null>(null);
  useEffect(() => {
    if (!runId) return;
    let live = true;
    setTrace(null); setError(null);
    excelAiRunApi.trace(runId).then((x) => { if (live) setTrace(x); }, (e: unknown) => { if (live) setError(explainExcelAiError(t, e)); });
    return () => { live = false; };
    // t changes identity every render; the trace depends on the run only.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [runId]);

  const run = trace?.run;
  return (
    <Modal open={!!runId} onClose={onClose} title={t("excelAi.answer.how")} description={t("excelAi.trace.intro")} className="max-w-3xl" testId="excel-ai-trace">
      {error ? <Callout tone="danger">{error}</Callout>
        : !trace || !run ? <Skeleton className="h-40" />
        : (
          <div className="space-y-3">
            <div className="flex flex-wrap gap-2 text-caption text-fg-secondary">
              <Badge tone={run.status === "SUCCEEDED" ? "success" : run.status === "CANCELLED" ? "neutral" : "warning"}>{t(`excelAi.run.${run.status}`)}</Badge>
              {run.modelName && <span>{t("excelAi.answer.model", { model: `${run.modelProvider ?? ""} ${run.modelName}`.trim() })}</span>}
              <span>{t("excelAi.chips.promptVersion", { version: run.promptVersion })}</span>
              {run.inputTokens !== undefined && <span>{t("excelAi.trace.tokens", { input: formatNumber(run.inputTokens), output: formatNumber(run.outputTokens ?? 0) })}</span>}
              {run.errorCode && <span>{noticeText(t, run.errorCode)}</span>}
            </div>
            <ol className="space-y-2" data-testid="excel-ai-trace-steps">
              {trace.steps.map((s) => (
                <li key={s.idx} className="rounded-md border border-border-subtle p-2 text-caption">
                  <div className="flex flex-wrap items-center gap-2">
                    <span className="font-mono text-fg-tertiary">{s.idx + 1}</span>
                    <span className="font-medium text-fg-primary">{t(`excelAi.trace.type.${s.type}`)}</span>
                    <span className="text-fg-secondary">{progressText(t, s.label)}</span>
                    <Badge tone={STEP_TONE[s.status]}>{s.status === "DENIED" ? <><ShieldAlert size={12} className="mr-1 inline" aria-hidden />{t("excelAi.trace.denied")}</> : t(`excelAi.trace.status.${s.status}`)}</Badge>
                    <span className="ml-auto text-fg-tertiary">{t("excelAi.trace.ms", { ms: formatNumber(s.durationMs) })}</span>
                  </div>
                  <details className="mt-1">
                    <summary className="cursor-pointer text-fg-tertiary">{t("excelAi.trace.details")}</summary>
                    <p className="mt-1 text-fg-tertiary">{t("excelAi.trace.input")}</p>
                    <pre className="max-h-40 overflow-auto whitespace-pre-wrap break-words rounded bg-surface-2 p-2 text-[11px]">{JSON.stringify(s.input, null, 2)}</pre>
                    {s.output !== undefined && <>
                      <p className="mt-1 text-fg-tertiary">{t("excelAi.trace.output")}</p>
                      <pre className="max-h-56 overflow-auto whitespace-pre-wrap break-words rounded bg-surface-2 p-2 text-[11px]">{JSON.stringify(s.output, null, 2)}</pre>
                    </>}
                  </details>
                </li>
              ))}
            </ol>
          </div>
        )}
    </Modal>
  );
}
