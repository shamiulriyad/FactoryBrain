"use client";

// Excel AI Analysis page shell (phases E1, E3, E4, E6): header with real health (and
// the browser's own offline state), the caller's capabilities from the API, the chat
// (ExcelAiChat: ask, follow, stop, attach, act on answers), and the context panel:
// internal sources with their freshness, the analysis's files, the factory's AI
// agents, saved analyses and quick actions. The panel collapses on wide screens and
// is a drawer on narrow ones. Every string comes from i18n (excelAi.*); every rule is
// enforced by the API, the UI only mirrors it.

import { useCallback, useEffect, useMemo, useRef, useState, type ReactNode } from "react";
import Link from "next/link";
import { Database, PanelRightClose, PanelRightOpen, Pencil, Plus, Settings2, Table2, Trash2, Workflow } from "lucide-react";
import { HistoryRange, type Range } from "@/components/history/HistoryRange";
import { Pagination } from "@/components/access/shared";
import { PageHeader } from "@/components/ui/PageHeader";
import { Panel } from "@/components/ui/Panel";
import { Button } from "@/components/ui/Button";
import { Callout } from "@/components/ui/Callout";
import { Input } from "@/components/ui/Input";
import { ConfirmDialog, Modal } from "@/components/ui/Modal";
import { Drawer } from "@/components/ui/Drawer";
import { Skeleton } from "@/components/ui/Skeleton";
import { useToast } from "@/components/ui/Toast";
import { useMyFactories } from "@/components/workers/shared";
import { useAuthStore } from "@/lib/auth";
import { errorMessage, isApiError } from "@/lib/api";
import { formatDateTime } from "@/lib/format";
import { useResource } from "@/lib/useResource";
import { useT } from "@/lib/useT";
import { tArray } from "@/i18n/registry";
import {
  excelAiApi, excelAiCatalogSchema, excelAiDatasetSchema, excelAiPaths, excelAiStatusSchema, problemCode, starterGroups,
  type ExcelAiSession, type ExcelAiSessionPage, type ExcelAiStatus,
} from "@/lib/excelAi";
import { DatasetDialog, DatasetsPanel } from "@/components/excel-ai/ExcelAiDatasets";
import { ChatPanel, type Health } from "@/components/excel-ai/ExcelAiChat";
import { MetricsDialog, RulesetsDialog, TemplatesDialog } from "@/components/excel-ai/ExcelAiActions";
import { z } from "zod";


/** The browser's own connection state (the API check runs only once a minute). */
function useOnline(): boolean {
  const [online, setOnline] = useState(true);
  useEffect(() => {
    const up = () => setOnline(true);
    const down = () => setOnline(false);
    setOnline(navigator.onLine);
    window.addEventListener("online", up);
    window.addEventListener("offline", down);
    return () => { window.removeEventListener("online", up); window.removeEventListener("offline", down); };
  }, []);
  return online;
}

export default function ExcelAiShell() {
  const { t, locale } = useT();
  const online = useOnline();
  const user = useAuthStore((s) => s.user);
  const { factories } = useMyFactories();
  const [factoryId, setFactoryId] = useState<string | null>(null);

  // One factory: use it. Several (platform administrators): pick one.
  useEffect(() => {
    if (factoryId || !factories) return;
    if (factories.length === 1) setFactoryId(factories[0].id);
  }, [factories, factoryId]);
  const needsFactory = !!factories && factories.length > 1 && !factoryId;

  const status = useResource<unknown>(needsFactory ? null : excelAiPaths.status(factoryId), { pollMs: 60_000 });
  const parsed = useMemo(() => (status.data ? excelAiStatusSchema.safeParse(status.data) : null), [status.data]);
  const code = problemCode(status.error);
  const offline = isApiError(status.error) && (status.error.kind === "network" || status.error.kind === "timeout");

  const header = (
    <PageHeader
      title={t("excelAi.title")}
      description={t("excelAi.description")}
      actions={factories && factories.length > 1 ? (
        <select className="rounded-md border border-border-subtle bg-surface-1 px-3 py-2 text-caption" value={factoryId ?? ""} aria-label="Factory"
          onChange={(e) => setFactoryId(e.target.value || null)} data-testid="excel-ai-factory">
          <option value="">{t("excelAi.states.chooseFactory")}</option>
          {factories.map((f) => <option key={f.id} value={f.id}>{f.name}</option>)}
        </select>
      ) : undefined}
    />
  );

  if (needsFactory) return <div className="space-y-6">{header}<Callout tone="info">{t("excelAi.states.chooseFactory")}</Callout></div>;
  if (status.loading && !status.data) {
    return (
      <div className="space-y-6" aria-busy="true">
        {header}
        <p className="sr-only" role="status">{t("excelAi.states.loading")}</p>
        <div className="grid gap-4 lg:grid-cols-[minmax(0,1fr)_320px]"><Skeleton className="h-[480px]" /><Skeleton className="h-[480px]" /></div>
      </div>
    );
  }
  if (status.error && !status.data) {
    const message = code === "feature_disabled" ? t("excelAi.states.disabled")
      : code === "excel_ai_switched_off" ? t("excelAi.states.switchedOff")
      : code === "permission_denied" || (isApiError(status.error) && status.error.kind === "forbidden") ? t("excelAi.states.forbidden")
      : offline ? t("excelAi.health.unreachable")
      : t("excelAi.states.error", { message: errorMessage(status.error) });
    return (
      <div className="space-y-6">
        {header}
        <Callout tone={offline ? "danger" : code === "feature_disabled" ? "info" : "warning"} testId="excel-ai-state">{message}</Callout>
      </div>
    );
  }
  if (!parsed?.success) {
    return <div className="space-y-6">{header}<Callout tone="danger" testId="excel-ai-state">{t("excelAi.states.error", { message: "unexpected response" })}</Callout></div>;
  }

  const s = parsed.data;
  const health: Health = offline || !online ? "offline" : s.health;
  const starters = starterGroups(user?.roles ?? []).flatMap((g) => tArray(locale, `excelAi.starters.${g}`)).slice(0, 4);

  return (
    <div className="space-y-6" data-testid="excel-ai-page">
      {header}
      {!online && <Callout tone="danger" testId="excel-ai-offline">{t("excelAi.health.browserOffline")}</Callout>}
      <Workspace key={s.factoryId} status={s} health={health} starters={starters} />
    </div>
  );
}

const datasetList = z.array(excelAiDatasetSchema);

/** The open analysis and its files, shared by the chat (attach) and the context panel (list, details). */
function Workspace({ status, health, starters }: { status: ExcelAiStatus; health: Health; starters: string[] }) {
  const [sessionId, setSessionId] = useState<string | null>(null);
  const [openId, setOpenId] = useState<string | null>(null);
  const [sessionsKey, setSessionsKey] = useState(0);
  const files = useResource<unknown>(sessionId ? excelAiPaths.datasets(sessionId) : null);
  // Files the person attached (the assistant's internal-data snapshots are kept with the run, not listed here).
  const datasets = useMemo(() => {
    const p = files.data ? datasetList.safeParse(files.data) : null;
    return p?.success ? p.data.filter((d) => d.origin === "EXTERNAL") : null;
  }, [files.data]);
  // Always the current session's reload: an upload that created the session finishes after it changed.
  const reloadRef = useRef(files.reload);
  useEffect(() => { reloadRef.current = files.reload; }, [files.reload]);
  const reloadFiles = useCallback(() => { void reloadRef.current(); }, []);
  const canUpload = status.capabilities.uploadExternal;
  // An answer may rename the analysis (its first question) and add files' state: refresh both lists.
  const onAnswered = useCallback(() => { setSessionsKey((k) => k + 1); reloadFiles(); }, [reloadFiles]);
  const { t } = useT();
  const [contextOpen, setContextOpen] = useState(true);
  const [drawer, setDrawer] = useState(false);
  const context = (
    <ContextPanel status={status} sessionId={sessionId} onSelect={(id) => { setSessionId(id); setDrawer(false); }} sessionsKey={sessionsKey}
      files={<DatasetsPanel sessionId={sessionId} datasets={datasets} error={files.error} canUpload={canUpload} onOpen={setOpenId} onChanged={reloadFiles} />} />
  );

  return (
    <div className="space-y-2">
      <div className="flex justify-end">
        <Button size="sm" variant="secondary" className="lg:hidden" iconLeft={<PanelRightOpen size={14} />} onClick={() => setDrawer(true)} data-testid="excel-ai-context-drawer">
          {t("excelAi.context.toggle")}
        </Button>
        <Button size="sm" variant="ghost" className="hidden lg:inline-flex" iconLeft={contextOpen ? <PanelRightClose size={14} /> : <PanelRightOpen size={14} />}
          aria-expanded={contextOpen} aria-controls="excel-ai-context-column" onClick={() => setContextOpen((x) => !x)} data-testid="excel-ai-context-toggle">
          {contextOpen ? t("excelAi.context.hide") : t("excelAi.context.show")}
        </Button>
      </div>
      <div className={`grid gap-4 ${contextOpen ? "lg:grid-cols-[minmax(0,1fr)_320px]" : ""}`}>
        <ChatPanel status={status} health={health} starters={starters} sessionId={sessionId} datasets={datasets}
          onSession={(id) => { setSessionId(id); setSessionsKey((k) => k + 1); }}
          onUploaded={(d) => { reloadFiles(); if (d?.status === "MAPPING_NEEDED") setOpenId(d.id); }} onAnswered={onAnswered} />
        {contextOpen && <div id="excel-ai-context-column" className="hidden lg:block">{context}</div>}
      </div>
      <Drawer open={drawer} onClose={() => setDrawer(false)} title={t("excelAi.context.title")}>{context}</Drawer>
      <DatasetDialog id={openId} canUpload={canUpload} onClose={() => setOpenId(null)} onChanged={reloadFiles} />
    </div>
  );
}

/** The internal sources this person may ask about, with when each last changed (role- and factory-scoped by the API). */
function InternalSources({ status }: { status: ExcelAiStatus }) {
  const { t } = useT();
  const allowed = status.capabilities.queryInternal;
  const catalog = useResource<unknown>(allowed ? excelAiPaths.catalog(status.factoryId) : null, { pollMs: 5 * 60_000 });
  const parsed = useMemo(() => (catalog.data ? excelAiCatalogSchema.safeParse(catalog.data) : null), [catalog.data]);
  return (
    <Panel title={t("excelAi.context.internal")} icon={<Table2 size={16} />} testId="excel-ai-internal">
      {!allowed ? <p className="text-caption text-fg-tertiary">{t("excelAi.context.internalNone")}</p>
        : catalog.error && !catalog.data ? <p className="text-caption text-risk-high">{errorMessage(catalog.error)}</p>
        : !parsed ? <Skeleton className="h-16" />
        : !parsed.success || parsed.data.sources.length === 0 ? <p className="text-caption text-fg-tertiary">{t("excelAi.context.internalNone")}</p>
        : (
          <ul className="max-h-64 space-y-2 overflow-y-auto pr-1 text-caption" data-testid="excel-ai-internal-sources">
            {parsed.data.sources.map((s) => (
              <li key={s.id} className="flex items-start gap-2" title={`${s.description} ${s.scope}`}>
                <Database size={12} className="mt-0.5 shrink-0 text-fg-tertiary" aria-hidden />
                <div className="min-w-0">
                  <p className="font-medium text-fg-primary">{s.title}</p>
                  <p className="text-fg-tertiary">
                    {s.lastUpdated ? t("excelAi.context.updated", { time: formatDateTime(s.lastUpdated) }) : t("excelAi.context.noData")}
                    {s.personLevel ? ` · ${t("excelAi.context.personLevel")}` : ""}
                  </p>
                </div>
              </li>
            ))}
          </ul>
        )}
    </Panel>
  );
}

// ── Context ─────────────────────────────────────────────────────────────────

function ContextPanel({ status, sessionId, onSelect, sessionsKey, files }: {
  status: ExcelAiStatus;
  sessionId: string | null;
  onSelect: (id: string | null) => void;
  sessionsKey: number;
  files: ReactNode;
}) {
  const { t } = useT();
  const [templatesOpen, setTemplatesOpen] = useState(false);
  const [rulesOpen, setRulesOpen] = useState(false);
  const [metricsOpen, setMetricsOpen] = useState(false);
  return (
    <aside className="space-y-4" aria-label={t("excelAi.context.title")} data-testid="excel-ai-context">
      <InternalSources status={status} />
      {files}
      <Panel title={t("excelAi.context.agents")} icon={<Workflow size={16} />}>
        <p className="text-caption text-fg-tertiary">{t("excelAi.context.agentsHint")}</p>
        <Link href="/app/agents" className="mt-2 inline-block text-caption text-fg-primary underline underline-offset-4">{t("excelAi.context.openAgents")}</Link>
      </Panel>
      <RecentAnalyses factoryId={status.factoryId} activeId={sessionId} onSelect={onSelect} sessionsKey={sessionsKey} />
      <Panel title={t("excelAi.context.quick")}>
        <ul className="space-y-1 text-caption">
          <li><button type="button" disabled className="text-fg-tertiary" title={t("excelAi.chat.notYet")}>{t("excelAi.context.pivot")}</button></li>
          <li>
            <button type="button" disabled={!status.capabilities.scheduleReport} className="text-fg-secondary hover:text-fg-primary disabled:text-fg-tertiary"
              title={status.capabilities.scheduleReport ? undefined : t(status.capabilities.readOnly ? "excelAi.reason.viewerReadOnly" : "excelAi.reason.noPermission")}
              onClick={() => setTemplatesOpen(true)} data-testid="excel-ai-open-templates">{t("excelAi.context.automate")}</button>
          </li>
          {status.capabilities.manageSettings && (
            <li><button type="button" className="inline-flex items-center gap-1 text-fg-secondary hover:text-fg-primary" onClick={() => setRulesOpen(true)} data-testid="excel-ai-open-rulesets">
              <Settings2 size={12} aria-hidden />{t("excelAi.context.settings")}</button></li>
          )}
          {status.capabilities.manageSettings && (
            <li><button type="button" className="text-fg-secondary hover:text-fg-primary" onClick={() => setMetricsOpen(true)} data-testid="excel-ai-open-metrics">
              {t("excelAi.context.metrics")}</button></li>
          )}
        </ul>
      </Panel>
      <TemplatesDialog open={templatesOpen} factoryId={status.factoryId} onClose={() => setTemplatesOpen(false)} onOpenSession={(id) => onSelect(id)} />
      {status.capabilities.manageSettings && <RulesetsDialog open={rulesOpen} factoryId={status.factoryId} onClose={() => setRulesOpen(false)} />}
      {status.capabilities.manageSettings && <MetricsDialog open={metricsOpen} factoryId={status.factoryId} onClose={() => setMetricsOpen(false)} />}
    </aside>
  );
}

function RecentAnalyses({ factoryId, activeId, onSelect, sessionsKey }: {
  factoryId: string;
  activeId: string | null;
  onSelect: (id: string | null) => void;
  sessionsKey: number;
}) {
  const { t } = useT();
  const toast = useToast();
  const [search, setSearch] = useState("");
  const [range, setRange] = useState<Range>({ from: "", to: "" });
  const [page, setPage] = useState(1);
  const list = useResource<ExcelAiSessionPage>(excelAiPaths.sessions(factoryId, search.trim(), { ...range, page }));
  const [busy, setBusy] = useState(false);
  const [renaming, setRenaming] = useState<ExcelAiSession | null>(null);
  const [title, setTitle] = useState("");
  const [deleting, setDeleting] = useState<ExcelAiSession | null>(null);
  const reloadList = list.reload;
  // A session made elsewhere (attaching a file with none open) shows up here.
  useEffect(() => { if (sessionsKey > 0) void reloadList(); }, [sessionsKey, reloadList]);

  async function run(work: () => Promise<unknown>) {
    setBusy(true);
    try { await work(); await list.reload(); }
    catch (e) { toast.push({ tone: "error", title: errorMessage(e) }); }
    finally { setBusy(false); }
  }

  return (
    <Panel title={t("excelAi.context.recent")} testId="excel-ai-recent"
      right={<Button size="sm" variant="ghost" iconLeft={<Plus size={14} />} disabled={busy} onClick={() => run(async () => onSelect((await excelAiApi.createSession(factoryId)).session.id))} data-testid="excel-ai-new">
        {t("excelAi.context.newSession")}
      </Button>}>
      <Input value={search} onChange={(e) => { setSearch(e.target.value); setPage(1); }} placeholder={t("excelAi.context.search")} aria-label={t("excelAi.context.search")} className="mb-2" />
      <details className="mb-2" data-testid="excel-ai-dates">
        <summary className="cursor-pointer text-caption text-fg-tertiary hover:text-fg-primary">Choose dates</summary>
        <div className="pt-2"><HistoryRange from={range.from} to={range.to} onChange={(r) => { setRange(r); setPage(1); }} label="Last used" testId="excel-ai-range" /></div>
      </details>
      {list.error && !list.data ? <p className="text-caption text-risk-high">{errorMessage(list.error)}</p>
        : !list.data ? <Skeleton className="h-16" />
        : list.data.items.length === 0 ? <p className="text-caption text-fg-tertiary">{t("excelAi.context.recentNone")}</p>
        : (
          <ul className="divide-y divide-border-subtle" data-testid="excel-ai-sessions">
            {list.data.items.map((s) => (
              <li key={s.id} className={`flex items-center justify-between gap-2 py-2 text-caption ${s.id === activeId ? "bg-surface-2" : ""}`}
                aria-current={s.id === activeId ? "true" : undefined}>
                <button type="button" className="min-w-0 text-left" onClick={() => onSelect(s.id)} data-testid="excel-ai-open-session">
                  <p className="truncate font-medium text-fg-primary">{s.title}</p>
                  <p className="text-fg-tertiary">{formatDateTime(s.lastActiveAt)}</p>
                </button>
                {s.isMine && (
                  <div className="flex shrink-0 gap-1">
                    <button type="button" className="rounded p-1 text-fg-tertiary hover:text-fg-primary" aria-label={`${t("excelAi.context.rename")}: ${s.title}`}
                      onClick={() => { setRenaming(s); setTitle(s.title); }}><Pencil size={14} /></button>
                    <button type="button" className="rounded p-1 text-fg-tertiary hover:text-risk-high" aria-label={`${t("excelAi.context.delete")}: ${s.title}`}
                      onClick={() => setDeleting(s)}><Trash2 size={14} /></button>
                  </div>
                )}
              </li>
            ))}
          </ul>
        )}
      {list.data && (list.data.total > list.data.pageSize || page > 1) && <Pagination page={page} pageSize={list.data.pageSize} total={list.data.total} onPage={setPage} />}

      <Modal open={!!renaming} onClose={() => setRenaming(null)} title={t("excelAi.context.rename")}
        footer={<Button disabled={busy || !title.trim()} onClick={() => renaming && run(async () => { await excelAiApi.renameSession(renaming.id, title.trim()); setRenaming(null); })}>{t("excelAi.context.rename")}</Button>}>
        <Input value={title} maxLength={120} onChange={(e) => setTitle(e.target.value)} aria-label={t("excelAi.context.rename")} autoFocus />
      </Modal>
      <ConfirmDialog open={!!deleting} tone="danger" busy={busy} title={t("excelAi.context.delete")} confirmLabel={t("excelAi.context.delete")}
        description={deleting ? t("excelAi.context.deleteConfirm", { title: deleting.title }) : undefined}
        onCancel={() => setDeleting(null)}
        onConfirm={() => deleting && run(async () => { await excelAiApi.deleteSession(deleting.id); if (deleting.id === activeId) onSelect(null); setDeleting(null); })} />
    </Panel>
  );
}
