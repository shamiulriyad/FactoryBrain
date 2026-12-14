"use client";

// Excel AI phase E3: the files attached to an analysis. A list in the context
// panel, and a details dialog with what the server found (sheets, column types,
// empty cells, problems, what it adjusted), the column-meaning editor and the
// data-quality report. Every rule is the API's; this only shows and asks.

import { useEffect, useMemo, useState } from "react";
import { FileSpreadsheet, ShieldAlert, Trash2 } from "lucide-react";
import { Badge, type BadgeTone } from "@/components/ui/Badge";
import { Button } from "@/components/ui/Button";
import { Callout } from "@/components/ui/Callout";
import { ConfirmDialog, Modal } from "@/components/ui/Modal";
import { Panel } from "@/components/ui/Panel";
import { Skeleton } from "@/components/ui/Skeleton";
import { useToast } from "@/components/ui/Toast";
import { errorMessage } from "@/lib/api";
import { formatDateTime, formatNumber } from "@/lib/format";
import { useT } from "@/lib/useT";
import {
  excelAiApi, problemCode,
  type DatasetColumn, type DatasetIssue, type DatasetNote, type DatasetQuality, type ExcelAiDataset, type ExcelAiDatasetDetail, type QualityStatus,
} from "@/lib/excelAi";

type T = ReturnType<typeof useT>["t"];

const STATUS_TONE: Record<ExcelAiDataset["status"], BadgeTone> = {
  AWAITING_UPLOAD: "info", PARSING: "info", MAPPING_NEEDED: "warning", READY: "success", REJECTED: "danger", DELETED: "neutral",
};
const QUALITY_TONE: Record<QualityStatus, BadgeTone> = { ok: "success", warning: "warning", blocking: "danger" };

/** A translated string, or null when the key is missing (t returns the key itself). */
export function maybe(t: T, key: string, params?: Record<string, string | number>): string | null {
  const s = t(key, params);
  return s === key ? null : s;
}

/** The message for a failed Excel AI call: the page's own text for known codes, else the server's. */
export function explainExcelAiError(t: T, e: unknown): string {
  const code = problemCode(e);
  return (code && maybe(t, `excelAi.errors.${code}`)) || errorMessage(e);
}

/** Why a file was refused, with its limits filled in. */
export function rejectReason(t: T, d: Pick<ExcelAiDataset, "rejectCode" | "rejectParams">): string {
  const code = d.rejectCode ?? "corrupt_file";
  const text = maybe(t, `excelAi.reject.${code}`, d.rejectParams);
  return text && !/\{\w+\}/.test(text) ? text : t("excelAi.reject.generic");
}

export function formatSize(bytes: number): string {
  if (bytes < 1024) return `${bytes} B`;
  if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(0)} KB`;
  return `${(bytes / (1024 * 1024)).toFixed(1)} MB`;
}

function rowList(issue: Pick<DatasetIssue, "rows" | "count">): string {
  const rows = issue.rows.filter((r) => r > 0);
  if (rows.length === 0) return "";
  return rows.join(", ") + (issue.count > rows.length ? "…" : "");
}

function noteText(t: T, n: DatasetNote): string {
  return maybe(t, `excelAi.note.${n.code}`, n.params) ?? n.code;
}

function issueText(t: T, i: DatasetIssue): string {
  const base = maybe(t, `excelAi.issue.${i.code}`, { count: formatNumber(i.count) }) ?? i.code;
  const rows = rowList(i);
  return rows ? `${base} (${t("excelAi.dataset.rowsAt", { rows })})` : base;
}

// ── List (context panel) ────────────────────────────────────────────────────

export function DatasetsPanel({ sessionId, datasets, error, canUpload, onOpen, onChanged }: {
  sessionId: string | null;
  datasets: ExcelAiDataset[] | null;
  error: unknown;
  canUpload: boolean;
  onOpen: (id: string) => void;
  onChanged: () => void;
}) {
  const { t } = useT();
  const toast = useToast();
  const [deleting, setDeleting] = useState<ExcelAiDataset | null>(null);
  const [busy, setBusy] = useState(false);

  async function remove(d: ExcelAiDataset) {
    setBusy(true);
    try {
      await excelAiApi.deleteDataset(d.id);
      toast.push({ tone: "success", title: t("excelAi.dataset.deleted") });
      setDeleting(null);
      onChanged();
    } catch (e) {
      toast.push({ tone: "error", title: explainExcelAiError(t, e) });
    } finally {
      setBusy(false);
    }
  }

  return (
    <Panel title={t("excelAi.context.external")} icon={<FileSpreadsheet size={16} />} testId="excel-ai-datasets">
      {!sessionId ? <p className="text-caption text-fg-tertiary">{t("excelAi.dataset.pickSession")}</p>
        : error && !datasets ? <p className="text-caption text-risk-high">{explainExcelAiError(t, error)}</p>
        : !datasets ? <Skeleton className="h-12" />
        : datasets.length === 0 ? (
          <p className="text-caption text-fg-tertiary">{t("excelAi.context.externalNone")} {canUpload && t("excelAi.context.attachFirst")}</p>
        ) : (
          <ul className="divide-y divide-border-subtle" data-testid="excel-ai-dataset-list">
            {datasets.map((d) => (
              <li key={d.id} className="py-2 text-caption">
                <div className="flex items-start justify-between gap-2">
                  <button type="button" className="min-w-0 text-left" onClick={() => onOpen(d.id)} disabled={d.status === "REJECTED"}
                    aria-label={`${t("excelAi.dataset.open")}: ${d.fileName}`}>
                    <p className="truncate font-medium text-fg-primary">{d.fileName}</p>
                    <p className="text-fg-tertiary">{formatSize(d.sizeBytes)} · {t("excelAi.dataset.expires", { date: formatDateTime(d.expiresAt) })}</p>
                  </button>
                  <div className="flex shrink-0 items-center gap-1">
                    <Badge tone={STATUS_TONE[d.status]} testId={`excel-ai-dataset-status-${d.status}`}>{t(`excelAi.dataset.status.${d.status}`)}</Badge>
                    {d.isOwner && (
                      <button type="button" className="rounded p-1 text-fg-tertiary hover:text-risk-high" aria-label={`${t("excelAi.dataset.delete")}: ${d.fileName}`}
                        onClick={() => setDeleting(d)}><Trash2 size={14} /></button>
                    )}
                  </div>
                </div>
                {d.status === "REJECTED" && <p className="mt-1 text-risk-high" data-testid="excel-ai-reject-reason">{rejectReason(t, d)}</p>}
                {!d.isOwner && <p className="mt-1 text-fg-tertiary">{t("excelAi.dataset.notOwner")}</p>}
              </li>
            ))}
          </ul>
        )}
      <ConfirmDialog open={!!deleting} tone="danger" busy={busy} title={t("excelAi.dataset.delete")} confirmLabel={t("excelAi.dataset.delete")}
        description={deleting ? t("excelAi.dataset.deleteConfirm", { name: deleting.fileName }) : undefined}
        onCancel={() => setDeleting(null)} onConfirm={() => deleting && remove(deleting)} />
    </Panel>
  );
}

// ── Details, mapping and quality (dialog) ───────────────────────────────────

/** A concept fits a column of this type (text concepts also take numbers, e.g. PO 4501). */
function fits(conceptType: string, columnType: DatasetColumn["type"]): boolean {
  return conceptType === columnType || (conceptType === "string" && columnType === "number");
}

export function DatasetDialog({ id, canUpload, onClose, onChanged }: {
  id: string | null;
  canUpload: boolean;
  onClose: () => void;
  onChanged: () => void;
}) {
  const { t } = useT();
  const [detail, setDetail] = useState<ExcelAiDatasetDetail | null>(null);
  const [error, setError] = useState<unknown>(null);
  const [sheet, setSheet] = useState<string>("");

  useEffect(() => {
    setDetail(null); setError(null); setSheet("");
    if (!id) return;
    let live = true;
    excelAiApi.dataset(id)
      .then((d) => { if (live) { setDetail(d); setSheet(d.profile?.sheets[0]?.sheet ?? ""); } })
      .catch((e) => { if (live) setError(e); });
    return () => { live = false; };
  }, [id]);

  const profile = detail?.profile;
  const sheetProfile = profile?.sheets.find((s) => s.sheet === sheet) ?? null;

  return (
    <Modal open={!!id} onClose={onClose} title={detail?.dataset.fileName ?? t("excelAi.dataset.open")} className="sm:max-w-5xl" testId="excel-ai-dataset-dialog">
      {error ? <Callout tone="danger">{explainExcelAiError(t, error)}</Callout>
        : !detail ? <Skeleton className="h-64" />
        : (
          <div className="space-y-5 text-caption">
            <div className="flex flex-wrap items-center gap-2">
              <Badge tone={STATUS_TONE[detail.dataset.status]}>{t(`excelAi.dataset.status.${detail.dataset.status}`)}</Badge>
              <span className="text-fg-tertiary">{formatSize(detail.dataset.sizeBytes)} · {t("excelAi.dataset.expires", { date: formatDateTime(detail.dataset.expiresAt) })}</span>
            </div>
            {profile && (
              <Callout tone={profile.scan === "clean" ? "info" : "warning"} testId="excel-ai-scan">
                <span className="inline-flex items-start gap-1"><ShieldAlert size={14} className="mt-0.5 shrink-0" aria-hidden />
                  {t(`excelAi.dataset.scan.${profile.scan === "clean" ? "clean" : "not_configured"}`, { engine: profile.scanEngine ?? "" })}
                </span>
              </Callout>
            )}
            <p className="text-fg-tertiary">{t("excelAi.upload.untrusted")}</p>

            <section>
              <h3 className="mb-1 font-medium text-fg-primary">{t("excelAi.dataset.sheets")}</h3>
              <ul className="space-y-0.5" data-testid="excel-ai-sheets">
                {detail.sheets.map((s) => (
                  <li key={s.name} className={s.parsed ? "text-fg-secondary" : "text-fg-tertiary"}>
                    {s.parsed
                      ? t(s.headerRow ? "excelAi.dataset.sheetRow" : "excelAi.dataset.sheetRowNoHeader",
                        { name: s.name, rows: formatNumber(s.rows), columns: s.columns, header: s.headerRow ?? "" })
                      : t("excelAi.dataset.skipped", { name: s.name, reason: maybe(t, `excelAi.dataset.skip.${s.skipReason}`) ?? s.skipReason ?? "" })}
                  </li>
                ))}
              </ul>
              {profile && profile.sheets.length > 1 && (
                <select className="mt-2 rounded-md border border-border-subtle bg-surface-1 px-2 py-1" value={sheet} onChange={(e) => setSheet(e.target.value)}
                  aria-label={t("excelAi.dataset.sheets")} data-testid="excel-ai-sheet-select">
                  {profile.sheets.map((s) => <option key={s.sheet} value={s.sheet}>{s.sheet}</option>)}
                </select>
              )}
            </section>

            {sheetProfile && (
              <>
                {(sheetProfile.notes.length > 0 || profile!.notes.length > 0 || sheetProfile.duplicateRows) && (
                  <section>
                    <h3 className="mb-1 font-medium text-fg-primary">{t("excelAi.dataset.notes")}</h3>
                    <ul className="list-disc space-y-0.5 pl-5 text-fg-secondary" data-testid="excel-ai-notes">
                      {[...profile!.notes, ...sheetProfile.notes].map((n, i) => <li key={`${n.code}-${i}`}>{noteText(t, n)}</li>)}
                      {sheetProfile.duplicateRows && (
                        <li>{t("excelAi.dataset.duplicateRows", { count: formatNumber(sheetProfile.duplicateRows.count), rows: rowList(sheetProfile.duplicateRows) })}</li>
                      )}
                    </ul>
                  </section>
                )}
                <MappingEditor key={`${detail.dataset.id}:${sheetProfile.sheet}:${detail.dataset.version}`} detail={detail} sheet={sheetProfile.sheet}
                  canEdit={canUpload && detail.dataset.isOwner}
                  onSaved={(d) => { setDetail(d); onChanged(); }}
                  onConflict={async () => { if (id) setDetail(await excelAiApi.dataset(id)); }} />
              </>
            )}
          </div>
        )}
    </Modal>
  );
}

function MappingEditor({ detail, sheet, canEdit, onSaved, onConflict }: {
  detail: ExcelAiDatasetDetail;
  sheet: string;
  canEdit: boolean;
  onSaved: (d: ExcelAiDatasetDetail) => void;
  onConflict: () => Promise<void>;
}) {
  const { t } = useT();
  const toast = useToast();
  const prof = detail.profile!.sheets.find((s) => s.sheet === sheet)!;
  const confirmed = detail.mapping.sheets.find((m) => m.sheet === sheet) ?? null;
  const proposedBy = useMemo(() => new Map(prof.proposed.map((p) => [p.column, p])), [prof]);
  const [choice, setChoice] = useState<Record<string, string>>(() => Object.fromEntries(prof.columns.map((c) => [
    c.name, confirmed ? confirmed.columns[c.name] ?? "" : proposedBy.get(c.name)?.concept ?? "",
  ])));
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const used = new Map(Object.entries(choice).filter(([, v]) => v).map(([col, v]) => [v, col]));
  const conceptLabel = (id: string) => maybe(t, `excelAi.concept.${id}`) ?? id;

  async function save() {
    setBusy(true); setError(null);
    try {
      const d = await excelAiApi.mapDataset(detail.dataset.id, sheet, choice, detail.dataset.version);
      toast.push({ tone: "success", title: t("excelAi.dataset.savedToast") });
      onSaved(d);
    } catch (e) {
      setError(explainExcelAiError(t, e));
      if (problemCode(e) === "version_conflict") await onConflict().catch(() => undefined);
    } finally {
      setBusy(false);
    }
  }

  return (
    <>
      <section>
        <h3 className="mb-1 font-medium text-fg-primary">{t("excelAi.dataset.mapping")}</h3>
        <p className="mb-2 text-fg-tertiary">{t("excelAi.dataset.mappingHint")}</p>
        {confirmed && <p className="mb-2 text-fg-secondary" data-testid="excel-ai-mapping-confirmed">
          {t("excelAi.dataset.confirmed", { by: confirmed.confirmedBy, date: formatDateTime(confirmed.confirmedAt) })}
        </p>}
        <div className="overflow-x-auto">
          <table className="w-full min-w-[760px] text-left" data-testid="excel-ai-columns">
            <thead className="text-fg-tertiary">
              <tr>
                <th className="py-1 pr-2 font-medium">{t("excelAi.dataset.colName")}</th>
                <th className="py-1 pr-2 font-medium">{t("excelAi.dataset.colType")}</th>
                <th className="py-1 pr-2 font-medium">{t("excelAi.dataset.colEmpty")}</th>
                <th className="py-1 pr-2 font-medium">{t("excelAi.dataset.colSamples")}</th>
                <th className="py-1 pr-2 font-medium">{t("excelAi.dataset.colIssues")}</th>
                <th className="py-1 font-medium">{t("excelAi.dataset.concept")}</th>
              </tr>
            </thead>
            <tbody className="divide-y divide-border-subtle align-top">
              {prof.columns.map((c) => {
                const p = proposedBy.get(c.name);
                return (
                  <tr key={c.name}>
                    <td className="py-1.5 pr-2"><span className="text-fg-tertiary">{c.letter}</span> <span className="font-medium text-fg-primary">{c.name}</span></td>
                    <td className="py-1.5 pr-2">{t(`excelAi.dataset.type.${c.type}`)}{c.unit ? ` (${c.unit})` : ""}
                      {c.min && c.max && <div className="text-fg-tertiary">{c.min} – {c.max}</div>}</td>
                    <td className="py-1.5 pr-2">{formatNumber(c.empty)} ({(c.emptyRate * 100).toFixed(0)}%)</td>
                    <td className="max-w-[180px] truncate py-1.5 pr-2 text-fg-secondary" title={c.samples.join(" · ")}>{c.samples.join(" · ")}</td>
                    <td className="py-1.5 pr-2">{c.issues.length === 0 ? <span className="text-fg-tertiary">{t("excelAi.dataset.noIssues")}</span>
                      : <ul className="space-y-0.5 text-risk-medium">{c.issues.map((i) => <li key={i.code}>{issueText(t, i)}</li>)}</ul>}</td>
                    <td className="py-1.5">
                      <select className="w-full rounded-md border border-border-subtle bg-surface-1 px-2 py-1 disabled:opacity-70" value={choice[c.name] ?? ""}
                        disabled={!canEdit || busy} aria-label={`${t("excelAi.dataset.concept")}: ${c.name}`}
                        onChange={(e) => setChoice((cur) => ({ ...cur, [c.name]: e.target.value }))}>
                        <option value="">{t("excelAi.dataset.notMapped")}</option>
                        {detail.concepts.filter((k) => fits(k.type, c.type)).map((k) => (
                          <option key={k.id} value={k.id} disabled={used.has(k.id) && used.get(k.id) !== c.name}>{conceptLabel(k.id)}</option>
                        ))}
                      </select>
                      {p && !confirmed && <div className="mt-0.5 text-fg-tertiary">
                        {t(p.confidence === "high" ? "excelAi.dataset.proposedHigh" : "excelAi.dataset.proposedMedium", { name: p.matchedName })}
                      </div>}
                    </td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        </div>
        {error && <p className="mt-2 text-risk-high" role="alert">{error}</p>}
        {canEdit && (
          <Button className="mt-3" size="sm" disabled={busy || used.size === 0} onClick={save} data-testid="excel-ai-confirm-mapping">
            {confirmed ? t("excelAi.dataset.reconfirm") : t("excelAi.dataset.confirm")}
          </Button>
        )}
      </section>
      {confirmed && <QualityReport quality={confirmed.quality} conceptLabel={conceptLabel} />}
    </>
  );
}

function QualityReport({ quality, conceptLabel }: { quality: DatasetQuality; conceptLabel: (id: string) => string }) {
  const { t } = useT();
  return (
    <section data-testid="excel-ai-quality">
      <h3 className="mb-1 flex items-center gap-2 font-medium text-fg-primary">
        {t("excelAi.dataset.quality")}
        <Badge tone={QUALITY_TONE[quality.status]} testId={`excel-ai-quality-${quality.status}`}>{t(`excelAi.dataset.qualityStatus.${quality.status}`)}</Badge>
      </h3>
      <p className="mb-2 text-fg-tertiary">{t(`excelAi.dataset.qualityHint.${quality.status}`)}</p>
      <ul className="space-y-1">
        {quality.columns.map((c) => (
          <li key={c.column} className="flex items-start gap-2">
            <Badge tone={QUALITY_TONE[c.status]}>{t(`excelAi.dataset.qualityStatus.${c.status}`)}</Badge>
            <div>
              <p className="text-fg-secondary">{t("excelAi.dataset.qualityRow", {
                column: c.column, concept: conceptLabel(c.concept), empty: formatNumber(c.empty), invalid: formatNumber(c.invalid), outOfRange: formatNumber(c.outOfRange),
              })}</p>
              {c.issues.length > 0 && <ul className="text-fg-tertiary">{c.issues.map((i) => <li key={i.code}>{issueText(t, i)}</li>)}</ul>}
            </div>
          </li>
        ))}
      </ul>
      {quality.duplicateKeys && (
        <p className="mt-2 text-risk-medium">{t("excelAi.dataset.duplicateKeys", {
          count: formatNumber(quality.duplicateKeys.count), keys: quality.keyColumns.join(" + "), rows: rowList(quality.duplicateKeys),
        })}</p>
      )}
      {quality.notes.length > 0 && <ul className="mt-1 text-fg-tertiary">{quality.notes.map((n, i) => <li key={`${n.code}-${i}`}>{noteText(t, n)}</li>)}</ul>}
    </section>
  );
}
