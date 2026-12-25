"use client";

// Excel AI phases E3, E4 and E6: the conversation. Attach a file (button or drag and
// drop), ask a question and follow the run live (server-sent events, polling as the
// fallback), stop it, read the answer's blocks and act on them (chart, scenario
// panel), and pick a next question. The open analysis's earlier messages load when it
// is selected; a run still going when the page opens is followed again. The API
// enforces every rule (permissions, budgets, one open run per analysis); the page only
// mirrors them and explains refusals.

import { useCallback, useEffect, useMemo, useRef, useState, type DragEvent, type KeyboardEvent } from "react";
import { Bot, FileSpreadsheet, Loader2, Mic, Paperclip, Scale, SendHorizontal, Sparkles, Square, User, X } from "lucide-react";
import { Panel } from "@/components/ui/Panel";
import { Badge, type BadgeTone } from "@/components/ui/Badge";
import { Button } from "@/components/ui/Button";
import { Callout } from "@/components/ui/Callout";
import { ConfirmDialog } from "@/components/ui/Modal";
import { Skeleton } from "@/components/ui/Skeleton";
import { useToast } from "@/components/ui/Toast";
import { formatNumber } from "@/lib/format";
import { useResource } from "@/lib/useResource";
import { useT } from "@/lib/useT";
import {
  EXCEL_AI_ACCEPT, excelAiApi, excelAiDatasetDetailSchema, excelAiPaths, excelAiRunApi, isRunOpen, parseAnswer,
  type ExcelAiAnswer, type ExcelAiDataset, type ExcelAiStatus, type ExcelAiStep, type RunEvent, type UploadStage,
} from "@/lib/excelAi";
import { explainExcelAiError, rejectReason } from "@/components/excel-ai/ExcelAiDatasets";
import { AnswerView, noticeText, progressText } from "@/components/excel-ai/ExcelAiAnswer";
import { RulesetDialog, ScenarioPanel, rulesetName } from "@/components/excel-ai/ExcelAiScenario";

export type Health = "online" | "degraded" | "offline";
export const HEALTH_TONE: Record<Health, BadgeTone> = { online: "success", degraded: "warning", offline: "danger" };

type ChatItem =
  | { kind: "user"; key: string; text: string }
  | { kind: "assistant"; key: string; answer: ExcelAiAnswer }
  | { kind: "notice"; key: string; code: string };

type Live = { runId: string | null; steps: ExcelAiStep[]; stopping: boolean };

const MAX_TEXT = 4000;
/** Sample workbooks (public/samples/excel, made by scripts/make-excel-samples.py) for people without a file of their own. */
const SAMPLES = [
  { id: "orders", files: ["sample-order-book.xlsx"] },
  { id: "output", files: ["sample-line-output.xlsx"] },
  { id: "supplier", files: ["sample-supplier-delivery.xlsx", "sample-goods-received.xlsx"] },
] as const;
const sampleUrl = (file: string) => `/samples/excel/${file}`;
/** Next questions offered under the latest answer. */
const MAX_SUGGESTIONS = 3;

/** The active workbook: one file by name, sheets and rows; several by count. */
function WorkbookChip({ files }: { files: ExcelAiDataset[] }) {
  const { t } = useT();
  const one = files.length === 1 ? files[0] : null;
  const detail = useResource<unknown>(one && one.status === "READY" ? excelAiPaths.dataset(one.id) : null);
  const sheets = useMemo(() => {
    const p = detail.data ? excelAiDatasetDetailSchema.safeParse(detail.data) : null;
    return p?.success ? p.data.sheets.filter((s) => s.parsed) : null;
  }, [detail.data]);
  const text = files.length === 0 ? t("excelAi.chips.noWorkbook")
    : !one ? t("excelAi.chips.workbooks", { count: files.length })
    : sheets && sheets.length > 0 ? t("excelAi.chips.workbookSheets", { name: one.fileName, sheets: sheets.length, rows: formatNumber(sheets.reduce((n, s) => n + s.rows, 0)) })
    : t("excelAi.chips.workbook", { name: one.fileName });
  return (
    <Badge tone={files.length > 0 ? "accent" : "neutral"} testId="excel-ai-files-chip" title={files.map((f) => f.fileName).join(", ") || undefined}>
      <FileSpreadsheet size={12} className="mr-1 inline" aria-hidden />{text}
    </Badge>
  );
}

export function ChatPanel({ status, health, starters, sessionId, datasets, onSession, onUploaded, onAnswered }: {
  status: ExcelAiStatus;
  health: Health;
  starters: string[];
  sessionId: string | null;
  datasets: ExcelAiDataset[] | null;
  onSession: (id: string) => void;
  onUploaded: (d: ExcelAiDataset | null) => void;
  onAnswered: () => void;
}) {
  const { t } = useT();
  const toast = useToast();
  const [text, setText] = useState("");
  const inputRef = useRef<HTMLTextAreaElement>(null);
  const fileRef = useRef<HTMLInputElement>(null);
  const endRef = useRef<HTMLDivElement>(null);
  const [upload, setUpload] = useState<{ name: string; stage: UploadStage | "session" } | null>(null);
  const [items, setItems] = useState<ChatItem[]>([]);
  const [loading, setLoading] = useState(false);
  const [live, setLive] = useState<Live | null>(null);
  const [scenario, setScenario] = useState<{ runId: string; base: string } | null>(null);
  const [rulesOpen, setRulesOpen] = useState(false);
  const [dragging, setDragging] = useState(false);
  const [removing, setRemoving] = useState<ExcelAiDataset | null>(null);
  const [removeBusy, setRemoveBusy] = useState(false);
  const abortRef = useRef<AbortController | null>(null);
  // A session this panel just created holds no messages yet: don't load it over the question being sent.
  const createdRef = useRef<string | null>(null);
  const caps = status.capabilities;
  const lim = status.limits;

  const sendBlockedReason = health !== "online" ? t(health === "offline" ? "excelAi.health.unreachable" : "excelAi.health.modelNotConfigured")
    : !caps.runAnalysis ? t("excelAi.reason.noPermission")
    : null;
  const uploadReason = caps.uploadExternal
    ? t("excelAi.upload.hint", { maxMb: lim.maxFileMb, maxRows: lim.maxRows.toLocaleString("en-US"), maxSheets: lim.maxSheets, days: lim.retentionDays })
    : t(caps.uploadDisabledReason ?? "excelAi.reason.noPermission");
  const files = useMemo(() => (datasets ?? []).filter((d) => d.status !== "REJECTED"), [datasets]);
  const canAttach = caps.uploadExternal && !upload && !live;

  // What the run sent: steps while it works, the answer (or why there is none) at the end.
  const handle = useCallback((e: RunEvent) => {
    if (e.event === "run") setLive((l) => (l ? { ...l, runId: e.runId } : l));
    else if (e.event === "step") setLive((l) => (l && !l.steps.some((s) => s.idx === e.step.idx) ? { ...l, steps: [...l.steps, e.step] } : l));
    else {
      setItems((xs) => [...xs,
        e.answer ? { kind: "assistant", key: `a-${e.runId}`, answer: e.answer }
          : { kind: "notice", key: `n-${e.runId}`, code: e.status === "CANCELLED" ? "cancelled" : e.errorCode ?? "generic" }]);
      setLive(null);
      onAnswered();
    }
  }, [onAnswered]);

  // Opening an analysis: its messages, and a run still going is followed again.
  useEffect(() => {
    // Created here for the question or file being sent: keep its run going and its messages as they are.
    if (sessionId && createdRef.current === sessionId) return;
    abortRef.current?.abort();
    abortRef.current = null;
    setLive(null);
    if (!sessionId) { setItems([]); return; }
    let alive = true;
    setLoading(true);
    setItems([]);
    excelAiRunApi.session(sessionId).then((d) => {
      if (!alive) return;
      const out: ChatItem[] = [];
      const answered = new Set<string>();
      for (const m of d.messages) {
        if (m.role === "USER") out.push({ kind: "user", key: m.id, text: typeof m.content.text === "string" ? m.content.text : "" });
        else {
          const a = parseAnswer(m.content);
          if (a) { out.push({ kind: "assistant", key: m.id, answer: a }); answered.add(a.runId); }
        }
      }
      setItems(out);
      const last = [...d.messages].reverse().find((m) => m.role === "USER");
      if (last?.runId && !answered.has(last.runId)) {
        const runId = last.runId;
        excelAiRunApi.trace(runId).then((tr) => {
          if (!alive) return;
          if (isRunOpen(tr.run.status)) {
            const ctrl = new AbortController();
            abortRef.current = ctrl;
            setLive({ runId, steps: [], stopping: false });
            excelAiRunApi.follow(runId, handle, ctrl.signal).catch((err: unknown) => {
              if (!ctrl.signal.aborted) { setLive(null); toast.push({ tone: "error", title: explainExcelAiError(t, err) }); }
            });
          } else if (tr.run.status === "CANCELLED") {
            setItems((xs) => [...xs, { kind: "notice", key: `n-${runId}`, code: "cancelled" }]);
          }
        }, () => undefined);
      }
    }, (err: unknown) => {
      if (alive) toast.push({ tone: "error", title: explainExcelAiError(t, err) });
    }).finally(() => { if (alive) setLoading(false); });
    return () => { alive = false; };
    // Reload only when the analysis changes (t, toast and handle are stable in effect).
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [sessionId]);

  useEffect(() => () => abortRef.current?.abort(), []);
  useEffect(() => { endRef.current?.scrollIntoView({ block: "nearest" }); }, [items.length, live?.steps.length]);

  async function send(question: string) {
    const q = question.trim();
    if (!q || live || sendBlockedReason) return;
    if (q.length > MAX_TEXT) { toast.push({ tone: "error", title: t("excelAi.errors.text_too_long") }); return; }
    const key = `u-${Date.now()}`;
    const ctrl = new AbortController();
    abortRef.current?.abort();
    abortRef.current = ctrl;
    setLive({ runId: null, steps: [], stopping: false });
    setItems((xs) => [...xs, { kind: "user", key, text: q }]);
    setText("");
    try {
      let sid = sessionId;
      if (!sid) {
        sid = (await excelAiApi.createSession(status.factoryId)).session.id;
        createdRef.current = sid;
        onSession(sid);
      }
      await excelAiRunApi.ask(sid, q, handle, ctrl.signal);
    } catch (e) {
      if (ctrl.signal.aborted) return;
      // Refused before it started (busy, budget, run in progress…): the question was not kept; give it back.
      setItems((xs) => xs.filter((x) => x.key !== key));
      setText((cur) => cur || q);
      setLive(null);
      toast.push({ tone: "error", title: explainExcelAiError(t, e) });
    }
  }

  async function stop() {
    if (!live?.runId) return;
    setLive((l) => (l ? { ...l, stopping: true } : l));
    try { await excelAiRunApi.cancel(live.runId); }
    catch (e) {
      setLive((l) => (l ? { ...l, stopping: false } : l));
      toast.push({ tone: "error", title: explainExcelAiError(t, e) });
    }
  }

  function onKeyDown(e: KeyboardEvent<HTMLTextAreaElement>) {
    if (e.key === "Enter" && !e.shiftKey && !e.nativeEvent.isComposing) {
      e.preventDefault();
      void send(text);
    }
  }

  async function attach(file: File) {
    try {
      let sid = sessionId;
      if (!sid) {
        setUpload({ name: file.name, stage: "session" });
        sid = (await excelAiApi.createSession(status.factoryId)).session.id;
        createdRef.current = sid;
        onSession(sid);
      }
      const d = await excelAiApi.uploadFile(status.factoryId, sid, file, (stage) => setUpload({ name: file.name, stage }));
      if (d.dataset.status === "REJECTED") {
        toast.push({ tone: "error", title: t("excelAi.upload.rejected", { name: file.name }), description: rejectReason(t, d.dataset) });
      } else {
        toast.push({ tone: "success", title: t("excelAi.upload.done", { name: file.name }) });
      }
      onUploaded(d.dataset);
    } catch (e) {
      toast.push({ tone: "error", title: t("excelAi.upload.rejected", { name: file.name }), description: explainExcelAiError(t, e) });
      onUploaded(null);
    } finally {
      setUpload(null);
      if (fileRef.current) fileRef.current.value = "";
    }
  }

  /** Attaches a sample's files and writes its question. The samples' columns are known, so their proposed meanings are confirmed here. */
  async function trySample(sample: (typeof SAMPLES)[number]) {
    if (!canAttach) return;
    let name: string = sample.files[0];
    try {
      let sid = sessionId;
      setUpload({ name, stage: sid ? "sending" : "session" });
      if (!sid) {
        sid = (await excelAiApi.createSession(status.factoryId)).session.id;
        createdRef.current = sid;
        onSession(sid);
      }
      for (name of sample.files) {
        if (files.some((f) => f.fileName === name && f.status === "READY")) continue;
        const res = await fetch(sampleUrl(name));
        if (!res.ok) throw new Error(t("excelAi.samples.failed"));
        const d = await excelAiApi.uploadFile(status.factoryId, sid, new File([await res.blob()], name), (stage) => setUpload({ name, stage }));
        if (d.dataset.status === "REJECTED") throw new Error(rejectReason(t, d.dataset));
        const sheet = d.profile?.sheets[0];
        if (!sheet) throw new Error(t("excelAi.samples.failed"));
        const ready = await excelAiApi.mapDataset(d.dataset.id, sheet.sheet, Object.fromEntries(sheet.proposed.map((p) => [p.column, p.concept])), d.dataset.version);
        onUploaded(ready.dataset);
      }
      setText(t(`excelAi.samples.${sample.id}.question`));
      inputRef.current?.focus();
    } catch (e) {
      toast.push({ tone: "error", title: t("excelAi.upload.rejected", { name }), description: explainExcelAiError(t, e) });
      onUploaded(null);
    } finally {
      setUpload(null);
    }
  }

  async function removeFile(d: ExcelAiDataset) {
    setRemoveBusy(true);
    try { await excelAiApi.deleteDataset(d.id); setRemoving(null); onUploaded(null); }
    catch (e) { toast.push({ tone: "error", title: explainExcelAiError(t, e) }); }
    finally { setRemoveBusy(false); }
  }

  // Drag and drop: the same checks as the button (the API checks again).
  function onDragOver(e: DragEvent<HTMLDivElement>) {
    if (!Array.from(e.dataTransfer.types).includes("Files")) return;
    e.preventDefault();
    e.dataTransfer.dropEffect = canAttach ? "copy" : "none";
    setDragging(true);
  }
  function onDrop(e: DragEvent<HTMLDivElement>) {
    e.preventDefault();
    setDragging(false);
    const f = e.dataTransfer.files?.[0];
    if (!f) return;
    if (!canAttach) { toast.push({ tone: "error", title: caps.uploadExternal ? t("excelAi.chat.dropNotAllowed") : uploadReason }); return; }
    void attach(f);
  }

  const canSend = !sendBlockedReason && !live && !!text.trim();
  const lastStep = live?.steps[live.steps.length - 1];
  // After the latest answer: the role's starter questions not asked yet in this analysis.
  const asked = new Set(items.filter((x) => x.kind === "user").map((x) => (x as { text: string }).text));
  const suggestions = items.length > 0 && items[items.length - 1].kind === "assistant" && !live && !sendBlockedReason
    ? starters.filter((s) => !asked.has(s)).slice(0, MAX_SUGGESTIONS) : [];

  return (
    <Panel flush testId="excel-ai-chat" ariaLabel={t("excelAi.agentName")}>
      <div className="relative" onDragOver={onDragOver} onDragLeave={(e) => { if (e.currentTarget === e.target) setDragging(false); }} onDrop={onDrop}>
      {dragging && (
        <div className="pointer-events-none absolute inset-0 z-10 flex items-center justify-center rounded-md border-2 border-dashed border-accent bg-surface-1/90 text-body font-medium text-fg-primary" aria-hidden data-testid="excel-ai-drop">
          {canAttach ? t("excelAi.chat.dropHere") : caps.uploadExternal ? t("excelAi.chat.dropNotAllowed") : uploadReason}
        </div>
      )}
      <div className="flex flex-wrap items-center justify-between gap-3 border-b border-border-subtle px-4 py-3">
        <div className="flex items-center gap-2 font-medium text-fg-primary"><Sparkles size={16} aria-hidden />{t("excelAi.agentName")}</div>
        <Badge tone={HEALTH_TONE[health]} dot testId="excel-ai-health" title={status.healthReason ? t(status.healthReason) : undefined}>
          {t(`excelAi.health.${health}`)}
        </Badge>
      </div>
      <div className="flex flex-wrap gap-2 border-b border-border-subtle px-4 py-2 text-caption">
        <Badge tone="info">{t("excelAi.chips.factoryData")} · {status.factoryName}</Badge>
        <WorkbookChip files={files} />
        <button type="button" onClick={() => setRulesOpen(true)} className="rounded-full focus:outline-none focus-visible:ring-2 focus-visible:ring-accent" data-testid="excel-ai-ruleset-chip">
          <Badge tone="neutral"><Scale size={12} className="mr-1 inline" aria-hidden />{t("excelAi.chips.ruleset", { label: rulesetName(t, status.ruleset) })}</Badge>
        </button>
        <Badge tone="neutral">{t("excelAi.chips.promptVersion", { version: status.promptVersion })}</Badge>
        {status.capabilities.readOnly && <Badge tone="warning" testId="excel-ai-readonly">{t("excelAi.chips.readOnly")}</Badge>}
      </div>

      {health === "degraded" && <div className="px-4 pt-3"><Callout tone="warning">{t("excelAi.health.modelNotConfigured")}</Callout></div>}
      {status.capabilities.readOnly && <div className="px-4 pt-3"><Callout tone="info">{t("excelAi.reason.viewerReadOnly")}</Callout></div>}

      <div className="max-h-[70vh] min-h-[300px] overflow-y-auto px-4 py-4" data-testid="excel-ai-messages">
        {loading ? <Skeleton className="h-32" />
          : items.length === 0 && !live ? (
            <div className="mx-auto max-w-xl py-2 text-center">
              <Bot size={28} className="mx-auto mb-2 text-fg-tertiary" aria-hidden />
              <p className="font-medium text-fg-primary">{t("excelAi.chat.emptyTitle")}</p>
              <p className="mt-1 text-caption text-fg-tertiary">{t("excelAi.chat.emptyHint")}</p>
              <div className="mt-3 flex flex-wrap justify-center gap-2" data-testid="excel-ai-starters">
                {starters.map((p) => (
                  <button key={p} type="button" className="rounded-full border border-border-subtle bg-surface-2 px-3 py-1.5 text-caption text-fg-secondary hover:text-fg-primary"
                    onClick={() => { setText(p); inputRef.current?.focus(); }}>
                    {p}
                  </button>
                ))}
              </div>
              {caps.uploadExternal && (
                <section className="mt-6 border-t border-border-subtle pt-5 text-left" aria-labelledby="excel-ai-samples-title" data-testid="excel-ai-samples">
                  <h3 id="excel-ai-samples-title" className="font-medium text-fg-primary">{t("excelAi.samples.title")}</h3>
                  <p className="mt-0.5 text-caption text-fg-tertiary">{t("excelAi.samples.hint")}</p>
                  <ul className="mt-3 grid gap-2 sm:grid-cols-3">
                    {SAMPLES.map((s) => (
                      <li key={s.id} className="flex flex-col rounded-[var(--radius-control)] border border-border-subtle">
                        <button type="button" disabled={!canAttach} onClick={() => void trySample(s)} data-testid={`excel-ai-sample-${s.id}`}
                          className="flex flex-1 flex-col gap-1.5 p-3 text-left text-caption hover:bg-surface-2 focus:outline-none focus-visible:ring-2 focus-visible:ring-accent disabled:cursor-not-allowed disabled:opacity-60">
                          <FileSpreadsheet size={16} className="text-accent" aria-hidden />
                          <span className="font-medium text-fg-primary">{t(`excelAi.samples.${s.id}.title`)}</span>
                          <span className="text-fg-secondary">{t(`excelAi.samples.${s.id}.look`)}</span>
                        </button>
                        <p className="flex flex-wrap gap-x-3 border-t border-border-subtle px-3 py-2 text-caption">
                          {s.files.map((f, i) => (
                            <a key={f} href={sampleUrl(f)} download className="text-fg-tertiary underline underline-offset-4 hover:text-fg-primary" aria-label={`${t("excelAi.samples.download")} ${f}`}>
                              {t("excelAi.samples.download")}{s.files.length > 1 ? ` ${i + 1}` : ""}
                            </a>
                          ))}
                        </p>
                      </li>
                    ))}
                  </ul>
                </section>
              )}
            </div>
          ) : (
            <ol className="space-y-4" aria-live="polite">
              {items.map((x, i) => (
                <li key={x.key} className="flex gap-3">
                  <span className="mt-0.5 shrink-0 text-fg-tertiary" aria-hidden>{x.kind === "user" ? <User size={16} /> : <Bot size={16} />}</span>
                  <div className="min-w-0 flex-1">
                    <p className="sr-only">{x.kind === "user" ? t("excelAi.chat.you") : t("excelAi.agentName")}</p>
                    {x.kind === "user" ? <p className="whitespace-pre-line text-body text-fg-primary" data-testid="excel-ai-question">{x.text}</p>
                      : x.kind === "notice" ? <Callout tone={x.code === "cancelled" ? "info" : "warning"} testId="excel-ai-notice">{noticeText(t, x.code)}</Callout>
                      : <AnswerView answer={x.answer} canPick={i === items.length - 1 && !live && !sendBlockedReason} onPick={(o) => void send(o)}
                          onSimulate={(runId, base) => setScenario({ runId, base })} canSaveTemplate={caps.scheduleReport} />}
                  </div>
                </li>
              ))}
              {suggestions.length > 0 && (
                <li className="pl-7" data-testid="excel-ai-suggestions">
                  <p className="mb-1 text-caption text-fg-tertiary">{t("excelAi.chat.suggestions")}</p>
                  <div className="flex flex-wrap gap-2">
                    {suggestions.map((p) => (
                      <button key={p} type="button" className="rounded-full border border-border-subtle bg-surface-2 px-3 py-1.5 text-caption text-fg-secondary hover:text-fg-primary"
                        onClick={() => { setText(p); inputRef.current?.focus(); }}>
                        {p}
                      </button>
                    ))}
                  </div>
                </li>
              )}
              {live && (
                <li className="flex gap-3" data-testid="excel-ai-progress">
                  <Loader2 size={16} className="mt-0.5 shrink-0 animate-spin text-fg-tertiary" aria-hidden />
                  <div className="min-w-0 flex-1 text-caption text-fg-secondary" role="status">
                    <p>{live.stopping ? t("excelAi.progress.stopping") : lastStep ? progressText(t, lastStep.label) : t("excelAi.progress.queued")}</p>
                    {live.steps.filter((s) => s.type === "TOOL").length > 0 && (
                      <ul className="mt-1 space-y-0.5 text-fg-tertiary">
                        {live.steps.filter((s) => s.type === "TOOL").map((s) => (
                          <li key={s.idx}>{s.status === "OK" ? "✓" : s.status === "DENIED" ? "⛔" : "!"} {progressText(t, s.label)}</li>
                        ))}
                      </ul>
                    )}
                  </div>
                </li>
              )}
            </ol>
          )}
        <div ref={endRef} />
      </div>

      <form className="border-t border-border-subtle p-3" onSubmit={(e) => { e.preventDefault(); void send(text); }}>
        {files.length > 0 && (
          <ul className="mb-2 flex flex-wrap gap-2" aria-label={t("excelAi.chat.attached")} data-testid="excel-ai-attached">
            {files.map((d) => (
              <li key={d.id} className="inline-flex items-center gap-1 rounded-full border border-border-subtle bg-surface-2 py-0.5 pl-2.5 pr-1 text-caption text-fg-primary">
                <FileSpreadsheet size={12} aria-hidden />{d.fileName}
                {d.isOwner && (
                  <button type="button" className="rounded-full p-0.5 text-fg-tertiary hover:text-risk-high disabled:opacity-50" disabled={!!live}
                    aria-label={t("excelAi.chat.removeFile", { name: d.fileName })} onClick={() => setRemoving(d)}><X size={12} /></button>
                )}
              </li>
            ))}
          </ul>
        )}
        <label htmlFor="excel-ai-input" className="sr-only">{t("excelAi.chat.placeholder")}</label>
        <textarea id="excel-ai-input" ref={inputRef} rows={2} value={text} maxLength={MAX_TEXT} onChange={(e) => setText(e.target.value)} onKeyDown={onKeyDown}
          placeholder={t("excelAi.chat.placeholder")} aria-describedby="excel-ai-send-hint"
          className="w-full resize-y rounded-md border border-border-subtle bg-surface-1 px-3 py-2 text-body focus:outline-none focus:ring-2 focus:ring-accent"
          data-testid="excel-ai-input" />
        <div className="mt-2 flex flex-wrap items-center justify-between gap-2">
          <div className="flex gap-2">
            <input ref={fileRef} type="file" accept={EXCEL_AI_ACCEPT} className="sr-only" tabIndex={-1} aria-hidden data-testid="excel-ai-file"
              onChange={(e) => { const f = e.target.files?.[0]; if (f) void attach(f); }} />
            <Button type="button" variant="secondary" size="sm" iconLeft={upload ? <Loader2 size={14} className="animate-spin" /> : <Paperclip size={14} />}
              disabled={!canAttach} title={uploadReason} aria-describedby="excel-ai-upload-reason"
              onClick={() => fileRef.current?.click()} data-testid="excel-ai-attach">
              {t("excelAi.chat.attach")}
            </Button>
            <span id="excel-ai-upload-reason" className="sr-only">{uploadReason}</span>
            <Button type="button" variant="secondary" size="sm" iconLeft={<Mic size={14} />} disabled title={t("excelAi.chat.voiceUnavailable")}>
              {t("excelAi.chat.voice")}
            </Button>
          </div>
          {live ? (
            <Button type="button" size="sm" variant="secondary" iconLeft={<Square size={14} />} disabled={!live.runId || live.stopping} onClick={() => void stop()} data-testid="excel-ai-stop">
              {t("excelAi.chat.stop")}
            </Button>
          ) : (
            <Button type="submit" size="sm" iconRight={<SendHorizontal size={14} />} disabled={!canSend} title={sendBlockedReason ?? undefined} data-testid="excel-ai-send">
              {t("excelAi.chat.send")}
            </Button>
          )}
        </div>
        {upload && <p className="mt-2 text-caption text-fg-secondary" role="status" data-testid="excel-ai-upload-progress">
          {upload.stage === "session" ? t("excelAi.upload.needsSession") : t(`excelAi.upload.${upload.stage}`, { name: upload.name })}
        </p>}
        {caps.uploadExternal && !upload && <p className="mt-2 text-caption text-fg-tertiary">{uploadReason}</p>}
        <p id="excel-ai-send-hint" className="mt-2 text-caption text-fg-tertiary" data-testid="excel-ai-send-reason">{sendBlockedReason ?? t("excelAi.chat.sendHint")}</p>
      </form>
      </div>
      <ScenarioPanel target={scenario} onClose={() => setScenario(null)} />
      <RulesetDialog ruleset={status.ruleset} open={rulesOpen} onClose={() => setRulesOpen(false)} />
      <ConfirmDialog open={!!removing} tone="danger" busy={removeBusy} title={t("excelAi.chat.removeFile", { name: removing?.fileName ?? "" })}
        confirmLabel={t("excelAi.context.delete")} onCancel={() => setRemoving(null)} onConfirm={() => removing && void removeFile(removing)} />
    </Panel>
  );
}
