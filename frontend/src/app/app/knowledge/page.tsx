"use client";

import { useEffect, useMemo, useRef, useState } from "react";
import Link from "next/link";
import { BookOpenText, Database, FilePlus2, RefreshCw, Search, Trash2, Upload, Layers } from "lucide-react";
import { PageHeader } from "@/components/ui/PageHeader";
import { Panel } from "@/components/ui/Panel";
import { Button } from "@/components/ui/Button";
import { Badge } from "@/components/ui/Badge";
import { Callout } from "@/components/ui/Callout";
import { Field, FilterSelect, Select, TextArea } from "@/components/ui/Field";
import { Input } from "@/components/ui/Input";
import { Modal } from "@/components/ui/Modal";
import { Drawer } from "@/components/ui/Drawer";
import { EmptyState } from "@/components/ui/EmptyState";
import { StatCard } from "@/components/ui/StatCard";
import { SkeletonRows } from "@/components/ui/Status";
import { useToast } from "@/components/ui/Toast";
import { ReindexOutcomeView, ReindexPlanView, reindexFailure } from "@/components/rag/ReindexPlanView";
import { apiJson, errorFromResponse, errorMessage, isApiError } from "@/lib/api";
import { apiFetch } from "@/lib/auth";
import { useResource } from "@/lib/useResource";
import { useCan } from "@/lib/auth";
import { P } from "@/lib/access";
import { formatDateTime, formatRelative } from "@/lib/format";
import { useT } from "@/lib/useT";
import { cn } from "@/lib/cn";
import { useMyFactories } from "@/components/workers/shared";
import { CompanyUsagePanel, PlatformUsagePanel } from "@/components/rag/KnowledgeUsagePanel";
import {
  KNOWLEDGE_MAX_PDF_BYTES,
  RAG_MAX_CONTENT_BYTES,
  RAG_SOURCES,
  type EmbeddingStatus,
  type RagDocument,
  type RagIngestRequest,
  type RagIngestResponse,
  type RagSource,
  type RagStatus,
  type ReindexOutcome,
  type ReindexPlan
} from "@/services/contracts";

const SOURCE_LABEL: Record<string, string> = { manual: "Manual", sop: "SOP", compliance: "Compliance", faq: "FAQ" };

type DocState = "current" | "reindex" | "pending";

/** Whether a document's stored vectors match the current embedding settings. */
function docState(d: RagDocument, emb: EmbeddingStatus | null): DocState {
  if (d.embeddingProvider === "pending") return "pending";
  if (!emb) return "current";
  return d.embeddingProvider === emb.provider && d.embeddingModel === emb.model && d.dims === emb.dimensions ? "current" : "reindex";
}

const STATE_BADGE: Record<DocState, { tone: "success" | "warning" | "danger"; label: string; title: string }> = {
  current: { tone: "success", label: "Embedded", title: "Stored vectors match the current embedding settings." },
  reindex: { tone: "warning", label: "Needs reindex", title: "Embedded with different settings; the next confirmed reindex re-embeds it." },
  pending: { tone: "danger", label: "No vectors", title: "Stored without vectors (embedder unavailable at ingest). Keyword search still finds it." }
};

const ASK_BADGE: Record<NonNullable<RagDocument["askStatus"]>, { tone: "success" | "neutral" | "danger"; label: string; title: string }> = {
  synced: { tone: "success", label: "In Ask", title: "Ask and agents can answer from this document." },
  pending: { tone: "neutral", label: "Waiting", title: "Being copied to Ask; usually within a few minutes." },
  failed: { tone: "danger", label: "Not in Ask yet", title: "Copying to Ask failed; it is retried automatically." }
};

/** "Ask also reads 2 tables · 1 figure (charts, diagrams, pictures) · 1 scanned page." */
function readFromPdf(d: RagDocument): string {
  const parts = [
    d.askTables ? `${d.askTables} table${d.askTables === 1 ? "" : "s"}` : null,
    d.askFigures ? `${d.askFigures} figure${d.askFigures === 1 ? "" : "s"} (charts, diagrams, pictures)` : null,
    d.askScannedPages ? `${d.askScannedPages} scanned page${d.askScannedPages === 1 ? "" : "s"}` : null
  ].filter(Boolean);
  return parts.length ? `Ask also reads ${parts.join(" · ")}.` : "Ask reads its text; no tables, charts or scanned pages were found.";
}

function AskBadge({ d }: { d: RagDocument }) {
  const b = ASK_BADGE[d.askStatus ?? "pending"];
  return <Badge tone={b.tone} dot title={d.askStatus === "failed" && d.askError ? `${b.title} ${d.askError}` : b.title} testId="kb-ask-status">{b.label}</Badge>;
}

/** Who a document is for: one company, or the library every company shares. */
const forText = (d: RagDocument) => (d.factoryId ? d.factoryName ?? "One company" : "Shared library (every company)");

export default function KnowledgePage() {
  const { locale } = useT();
  // The platform manages the shared library and every company; a company's
  // Factory Admin manages that company's own documents (the API enforces both).
  const platformAdmin = useCan(P.KnowledgeManage);
  const companyManager = useCan(P.KnowledgeCompanyManage);
  const canAdd = platformAdmin || companyManager;
  const canDelete = (d: RagDocument) => platformAdmin || (companyManager && !!d.factoryId);
  // A Document Controller manages documents without using Ask itself.
  const canAsk = useCan(P.KnowledgeView);
  const [usageTick, setUsageTick] = useState(0);
  const [deleting, setDeleting] = useState<RagDocument | null>(null);
  const [source, setSource] = useState<string>("");
  const [query, setQuery] = useState("");
  const [selected, setSelected] = useState<RagDocument | null>(null);
  const [ingestOpen, setIngestOpen] = useState(false);
  const [reindexOpen, setReindexOpen] = useState(false);

  const docs = useResource<RagDocument[]>(`/api/rag/documents${source ? `?source=${encodeURIComponent(source)}` : ""}`);
  const status = useResource<RagStatus>("/api/rag/status", { pollMs: 30_000 });
  const embedding = useResource<EmbeddingStatus>("/api/settings/embedding");

  const reloadAll = () => {
    void docs.reload();
    void status.reload();
    void embedding.reload();
    setUsageTick((n) => n + 1);
  };

  const rows = useMemo(() => {
    const q = query.trim().toLowerCase();
    const list = docs.data ?? [];
    if (!q) return list;
    return list.filter((d) => [d.title, d.id, ...d.tags].some((s) => s.toLowerCase().includes(q)));
  }, [docs.data, query]);

  const counts = useMemo(() => {
    const c = { current: 0, reindex: 0, pending: 0 };
    for (const d of docs.data ?? []) c[docState(d, embedding.data)]++;
    return c;
  }, [docs.data, embedding.data]);

  const s = status.data;
  const mismatch = s ? s.storedDims !== s.dims : false;

  return (
    <div className="page" data-testid="knowledge-page">
      <PageHeader
        eyebrow="Intelligence"
        title="Knowledge base"
        description="The documents Ask and agents answer from: each company's own documents, plus the BunonBrain library every company shares."
        actions={
          <>
            <Button variant="secondary" size="sm" onClick={reloadAll} disabled={docs.refreshing} aria-label="Refresh knowledge base">
              <RefreshCw size={13} className={cn(docs.refreshing && "animate-spin")} /> Refresh
            </Button>
            {platformAdmin && (
              <Button variant="secondary" size="sm" onClick={() => setReindexOpen(true)} data-testid="kb-review-reindex">
                <Layers size={13} /> Review reindex
              </Button>
            )}
            {canAdd && (
              <Button variant="primary" size="sm" onClick={() => setIngestOpen(true)} data-testid="kb-add-document">
                <FilePlus2 size={13} /> Add document
              </Button>
            )}
          </>
        }
      />

      <Callout tone="info" className="mt-5" title="Ask answers from these documents" testId="kb-ask-source">
        A company&apos;s questions search its own documents and the shared library, never another company&apos;s. A new document reaches Ask within a few minutes; the <span className="font-medium">In Ask</span> column shows where each one is.
      </Callout>

      {!canAdd && (
        <Callout tone="info" className="mt-3" testId="kb-readonly">
          You can browse the index. Your company&apos;s Factory Admin adds and removes its documents.
        </Callout>
      )}

      <section className="mt-5 grid grid-cols-2 lg:grid-cols-4 gap-3" aria-label="Index status">
        <StatCard
          label="Documents"
          value={docs.data ? (source ? `${docs.data.length}` : `${docs.data.length}`) : "—"}
          hint={source ? `${SOURCE_LABEL[source]} only` : `${counts.current} embedded · ${counts.reindex + counts.pending} need vectors`}
          loading={docs.loading}
          error={docs.error ? "Unavailable" : null}
          icon={<BookOpenText size={15} />}
          testId="kb-stat-docs"
        />
        <StatCard
          label="Active embedder"
          value={s ? <span className="text-[18px] leading-[26px] font-mono">{s.activeProvider}</span> : "—"}
          hint={s ? `${s.model} · ${s.dims} dims${s.configuredProvider !== s.activeProvider ? ` · configured: ${s.configuredProvider}` : ""}` : undefined}
          loading={status.loading}
          error={status.error ? "Unavailable" : null}
          tone={s?.degraded ? "warn" : "neutral"}
          icon={<Database size={15} />}
          testId="kb-stat-embedder"
        />
        <StatCard
          label="Stored vector size"
          value={s ? `${s.storedDims}` : "—"}
          hint={s ? (mismatch ? `Settings expect ${s.dims}: keyword-only ranking` : "Matches the embedder") : undefined}
          tone={mismatch ? "warn" : "neutral"}
          loading={status.loading}
          error={status.error ? "Unavailable" : null}
        />
        <StatCard
          label="Waiting for reindex"
          value={s ? `${s.pendingCount}` : "—"}
          hint={s?.lastProbeAt ? `Provider probe ${s.lastProbeOk ? "ok" : "failed"} ${formatRelative(s.lastProbeAt, locale)}` : "Provider not probed yet"}
          tone={(s?.pendingCount ?? 0) > 0 ? "warn" : "good"}
          loading={status.loading}
          error={status.error ? "Unavailable" : null}
          testId="kb-stat-pending"
        />
      </section>

      {platformAdmin ? (
        <PlatformUsagePanel locale={locale} refreshKey={usageTick} />
      ) : companyManager ? (
        <CompanyUsagePanel locale={locale} refreshKey={usageTick} />
      ) : null}

      {s?.degraded && (
        <Callout tone="warning" className="mt-3" title="Embedding provider unavailable">
          The configured provider ({s.configuredProvider}) is not reachable, so search ranks by keywords only and new documents are stored without vectors until a reindex.
        </Callout>
      )}
      {mismatch && !s?.degraded && (
        <Callout tone="warning" className="mt-3" title="Stored vectors don't match the embedding settings">
          The vector column holds {s?.storedDims}-dimension vectors but the embedder produces {s?.dims}. Ranking falls back to keywords until an Admin reviews and confirms a reindex.
        </Callout>
      )}

      <Panel
        className="mt-5"
        flush
        title="Documents"
        subtitle={docs.data ? `${rows.length} shown · newest first` : undefined}
        right={
          <>
            <div className="relative">
              <Search size={14} className="absolute left-2.5 top-1/2 -translate-y-1/2 text-fg-tertiary" aria-hidden />
              <input
                type="search"
                value={query}
                onChange={(e) => setQuery(e.target.value)}
                placeholder="Search title, tag or id"
                aria-label="Search documents"
                className="control !h-8 !pl-8 !w-56 !text-caption"
                data-testid="kb-search"
              />
            </div>
            <FilterSelect label="Source" value={source} onChange={setSource} testId="kb-source-filter">
              <option value="">All sources</option>
              {RAG_SOURCES.map((s) => (
                <option key={s} value={s}>{SOURCE_LABEL[s]}</option>
              ))}
            </FilterSelect>
          </>
        }
      >
        {docs.error && (
          <div className="p-4">
            <Callout tone="danger" title="Could not load documents" action={<Button size="sm" onClick={() => void docs.reload()}>Retry</Button>}>
              {errorMessage(docs.error)}
            </Callout>
          </div>
        )}
        {docs.loading ? (
          <div className="p-4"><SkeletonRows rows={6} rowHeight="h-11" /></div>
        ) : rows.length === 0 && !docs.error ? (
          <EmptyState
            icon={<BookOpenText size={22} />}
            title={docs.data?.length ? "No documents match this search." : "No documents in the index yet."}
            body={docs.data?.length ? "Clear the search or pick another source." : canAdd ? "Add a manual or SOP to make it searchable in Ask." : "Your company's Factory Admin can add manuals and SOPs."}
          />
        ) : (
          <div className="overflow-x-auto">
            <table className="data-table" data-testid="kb-table">
              <thead>
                <tr>
                  <th>Title</th>
                  <th>For</th>
                  <th>In Ask</th>
                  <th>Source</th>
                  <th className="num">Chunks</th>
                  <th>Embedding</th>
                  <th>Status</th>
                  <th>Added</th>
                </tr>
              </thead>
              <tbody>
                {rows.map((d) => {
                  const st = STATE_BADGE[docState(d, embedding.data)];
                  return (
                    <tr
                      key={d.id}
                      data-testid="kb-row"
                      data-doc-id={d.id}
                      tabIndex={0}
                      className="cursor-pointer"
                      onClick={() => setSelected(d)}
                      onKeyDown={(e) => (e.key === "Enter" || e.key === " ") && (e.preventDefault(), setSelected(d))}
                    >
                      <td className="max-w-[340px]">
                        <span className="block text-fg-primary font-medium truncate">{d.title}</span>

                        {d.tags.length > 0 && (
                          <span className="mt-1 flex flex-wrap gap-1">
                            {d.tags.slice(0, 4).map((t) => (
                              <span key={t} className="text-[11px] px-1.5 rounded bg-surface-2 border border-border-subtle text-fg-tertiary">{t}</span>
                            ))}
                            {d.tags.length > 4 && <span className="text-[11px] text-fg-tertiary">+{d.tags.length - 4}</span>}
                          </span>
                        )}
                      </td>
                      <td className="whitespace-nowrap text-fg-secondary" data-testid="kb-for">{forText(d)}</td>
                      <td><AskBadge d={d} /></td>
                      <td>
                        <Badge>{SOURCE_LABEL[d.source] ?? d.source}</Badge>
                        {d.isDemo && <Badge tone="accent" className="ml-1">BunonBrain library</Badge>}
                      </td>
                      <td className="num">{d.chunks}</td>
                      <td className="font-mono text-[12px] whitespace-nowrap">{d.embeddingProvider}/{d.embeddingModel}/{d.dims}</td>
                      <td><Badge tone={st.tone} dot title={st.title}>{st.label}</Badge></td>
                      <td className="whitespace-nowrap" title={formatDateTime(d.createdAt, locale)}>{formatRelative(d.createdAt, locale)}</td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
        )}
        <p className="px-4 py-3 border-t border-border-subtle text-caption text-fg-tertiary">
          To correct a document, delete it and add the new copy. Each company&apos;s documents are managed by that company; the shared library by BunonBrain.
        </p>
      </Panel>

      <Drawer open={!!selected} onClose={() => setSelected(null)} title={selected ? "Document" : null} width="w-full sm:w-[30rem]">
        {selected && (
          <div className="p-5 space-y-4" data-testid="kb-detail">
            <div>
              <h3 className="text-title font-semibold text-fg-primary">{selected.title}</h3>

            </div>
            <dl className="grid grid-cols-[auto_1fr] gap-x-4 gap-y-2 text-caption">
              <dt className="text-fg-tertiary">Id</dt><dd className="font-mono text-fg-secondary break-all">{selected.id}</dd>
              <dt className="text-fg-tertiary">For</dt><dd className="text-fg-secondary">{forText(selected)}</dd>
              <dt className="text-fg-tertiary">In Ask</dt>
              <dd className="text-fg-secondary">
                <AskBadge d={selected} />
                {selected.askStatus === "synced" && selected.askSyncedAt && <span className="ml-2">{formatRelative(selected.askSyncedAt, locale)}</span>}
                {selected.askStatus === "failed" && selected.askError && <span className="block mt-1 text-caption">{selected.askError}</span>}
              </dd>
              {selected.fileName && (
                <>
                  <dt className="text-fg-tertiary">PDF</dt>
                  <dd className="text-fg-secondary break-all" data-testid="kb-detail-pdf">
                    {selected.fileName}
                    {selected.askStatus === "synced" && <span className="block mt-0.5 text-fg-tertiary">{readFromPdf(selected)}</span>}
                  </dd>
                </>
              )}
              <dt className="text-fg-tertiary">Source</dt><dd className="text-fg-secondary">{SOURCE_LABEL[selected.source] ?? selected.source}</dd>
              <dt className="text-fg-tertiary">Chunks</dt><dd className="text-fg-secondary">{selected.chunks}</dd>
              <dt className="text-fg-tertiary">Embedded with</dt><dd className="font-mono text-fg-secondary">{selected.embeddingProvider} / {selected.embeddingModel} / {selected.dims}</dd>
              <dt className="text-fg-tertiary">Status</dt><dd><Badge tone={STATE_BADGE[docState(selected, embedding.data)].tone} dot>{STATE_BADGE[docState(selected, embedding.data)].label}</Badge></dd>
              <dt className="text-fg-tertiary">Added</dt><dd className="text-fg-secondary">{formatDateTime(selected.createdAt, locale)}</dd>
              <dt className="text-fg-tertiary">Tags</dt><dd className="text-fg-secondary">{selected.tags.length ? selected.tags.join(", ") : "—"}</dd>
              <dt className="text-fg-tertiary">Origin</dt><dd className="text-fg-secondary">{selected.isDemo ? "Reference document shipped with BunonBrain" : "Added on this page"}</dd>
            </dl>
            <p className="text-caption text-fg-secondary">{STATE_BADGE[docState(selected, embedding.data)].title}</p>
            {canAsk && (
              <Link href={`/app/ask?q=${encodeURIComponent(selected.title)}`} className="inline-flex text-caption text-accent hover:underline">
                Ask about this document
              </Link>
            )}
            {canDelete(selected) ? (
              <div className="border-t border-border-subtle pt-4">
                <Button variant="danger" size="sm" onClick={() => setDeleting(selected)} data-testid="kb-delete">
                  <Trash2 size={13} /> Delete document
                </Button>
              </div>
            ) : companyManager && !selected.factoryId ? (
              <p className="border-t border-border-subtle pt-4 text-caption text-fg-tertiary" data-testid="kb-shared-note">
                This is in the shared library every company reads; BunonBrain manages it.
              </p>
            ) : null}
          </div>
        )}
      </Drawer>

      {canAdd && (
        <>
          <IngestDialog open={ingestOpen} allowShared={platformAdmin} onClose={() => setIngestOpen(false)} onIngested={reloadAll} />
          <DeleteDialog
            doc={deleting}
            onClose={() => setDeleting(null)}
            onDeleted={() => {
              setDeleting(null);
              setSelected(null);
              reloadAll();
            }}
          />
        </>
      )}
      {platformAdmin && <ReindexDialog open={reindexOpen} onClose={() => setReindexOpen(false)} onDone={reloadAll} />}
    </div>
  );
}

// ── Delete ──────────────────────────────────────────────────────────────────

/** DELETE /api/rag/documents/{id}: Ask's copy, the stored text and the PDF all go. */
function DeleteDialog({ doc, onClose, onDeleted }: { doc: RagDocument | null; onClose: () => void; onDeleted: () => void }) {
  const toast = useToast();
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => setError(null), [doc]);

  async function confirm() {
    if (!doc || busy) return;
    setBusy(true);
    setError(null);
    try {
      const res = await apiFetch(`/api/rag/documents/${encodeURIComponent(doc.id)}`, { method: "DELETE", cache: "no-store" });
      if (!res.ok) throw await errorFromResponse(res);
      toast.push({ tone: "success", title: "Document deleted", description: `Ask no longer answers from “${doc.title}”.` });
      onDeleted();
    } catch (e) {
      setError(errorMessage(e));
    } finally {
      setBusy(false);
    }
  }

  return (
    <Modal
      open={!!doc}
      onClose={onClose}
      locked={busy}
      title="Delete this document?"
      description={doc ? `“${doc.title}” · ${forText(doc)}` : undefined}
      testId="kb-delete-dialog"
      footer={
        <>
          <Button variant="ghost" onClick={onClose} disabled={busy}>Cancel</Button>
          <Button variant="danger" onClick={() => void confirm()} disabled={busy} data-testid="kb-delete-confirm">
            <Trash2 size={13} /> {busy ? "Deleting…" : "Delete"}
          </Button>
        </>
      }
    >
      {error && <Callout tone="danger" className="mb-3" title="Nothing was deleted">{error}</Callout>}
      <p className="text-body text-fg-secondary">
        Ask stops answering from it at once, and {doc?.fileName ? "its text, pictures and PDF are" : "its text is"} removed. This can&apos;t be undone; to
        correct a document, delete it and add the new copy.
      </p>
    </Modal>
  );
}

// ── Ingest ──────────────────────────────────────────────────────────────────

type IngestDraft = { title: string; source: RagSource; tags: string; url: string; content: string; factoryId: string };
const EMPTY: IngestDraft = { title: "", source: "manual", tags: "", url: "", content: "", factoryId: "" };
const ACCEPTED_FILES = ".pdf,application/pdf,.txt,.md,.markdown,.csv,text/plain,text/markdown";

/** POST /api/rag/ingest-pdf: the PDF itself, so Ask can read its tables, charts and scanned pages too. */
async function uploadPdf(file: File, draft: IngestDraft, tags: string[]): Promise<RagIngestResponse> {
  const form = new FormData();
  form.append("file", file, file.name);
  form.append("title", draft.title.trim());
  form.append("source", draft.source);
  if (tags.length) form.append("tags", tags.join(","));
  if (draft.url.trim()) form.append("url", draft.url.trim());
  if (draft.factoryId) form.append("factoryId", draft.factoryId);
  const ctrl = new AbortController();
  const timer = setTimeout(() => ctrl.abort(), 300_000);
  try {
    const res = await apiFetch("/api/rag/ingest-pdf", { method: "POST", body: form, cache: "no-store", signal: ctrl.signal });
    if (!res.ok) throw await errorFromResponse(res);
    return (await res.json()) as RagIngestResponse;
  } finally {
    clearTimeout(timer);
  }
}

function formatSize(bytes: number): string {
  return bytes >= 1024 * 1024 ? `${(bytes / 1024 / 1024).toFixed(1)} MB` : `${Math.max(1, Math.round(bytes / 1024))} KB`;
}

function IngestDialog({ open, allowShared, onClose, onIngested }: { open: boolean; allowShared: boolean; onClose: () => void; onIngested: () => void }) {
  const toast = useToast();
  const [draft, setDraft] = useState<IngestDraft>(EMPTY);
  const [busy, setBusy] = useState(false);
  const [errors, setErrors] = useState<Record<string, string>>({});
  const [failure, setFailure] = useState<string | null>(null);
  const [result, setResult] = useState<RagIngestResponse | null>(null);
  const [pdf, setPdf] = useState<File | null>(null);
  const fileRef = useRef<HTMLInputElement>(null);
  const { factories } = useMyFactories();

  // Without the shared library to choose, a document is for one of the caller's companies.
  useEffect(() => {
    if (!allowShared && !draft.factoryId && factories?.length) setDraft((d) => ({ ...d, factoryId: factories[0].id }));
  }, [allowShared, draft.factoryId, factories]);

  const contentBytes = useMemo(() => new TextEncoder().encode(draft.content).length, [draft.content]);
  const tooLarge = !pdf && contentBytes > RAG_MAX_CONTENT_BYTES;
  const tags = draft.tags.split(",").map((t) => t.trim()).filter(Boolean);

  function set<K extends keyof IngestDraft>(k: K, v: IngestDraft[K]) {
    setDraft((d) => ({ ...d, [k]: v }));
    setErrors((e) => ({ ...e, [k]: "" }));
  }

  function close() {
    if (busy) return;
    setDraft(EMPTY);
    setPdf(null);
    setErrors({});
    setFailure(null);
    setResult(null);
    onClose();
  }

  async function loadFile(file: File) {
    if (file.type === "application/pdf" || /\.pdf$/i.test(file.name)) {
      if (file.size > KNOWLEDGE_MAX_PDF_BYTES) {
        setErrors((e) => ({ ...e, content: `That PDF is ${formatSize(file.size)}; the limit is ${formatSize(KNOWLEDGE_MAX_PDF_BYTES)}.` }));
        return;
      }
      setPdf(file);
      setDraft((d) => ({ ...d, title: d.title || file.name.replace(/\.[^.]+$/, "") }));
      setErrors((e) => ({ ...e, content: "", file: "" }));
      return;
    }
    if (file.size > RAG_MAX_CONTENT_BYTES) {
      setErrors((e) => ({ ...e, content: `That file is ${(file.size / 1024).toFixed(0)} KB; the API accepts at most 200 KB of text.` }));
      return;
    }
    const text = await file.text();
    setDraft((d) => ({ ...d, content: text, title: d.title || file.name.replace(/\.[^.]+$/, "") }));
    setErrors((e) => ({ ...e, content: "" }));
  }

  function validate(): boolean {
    const next: Record<string, string> = {};
    if (!draft.title.trim()) next.title = "A title is required.";
    else if (draft.title.trim().length > 280) next.title = "At most 280 characters.";

    if (!pdf) {
      if (!draft.content.trim()) next.content = "Paste the document text, load a text file or choose a PDF.";
      else if (tooLarge) next.content = "The text is larger than 200 KB.";
    }
    if (tags.length > 32) next.tags = "At most 32 tags.";
    else if (tags.some((t) => t.length > 64)) next.tags = "Each tag can be at most 64 characters.";
    if (draft.url.trim()) {
      try {
        new URL(draft.url.trim());
      } catch {
        next.url = "Enter a full URL, e.g. https://intranet/manuals/needle.pdf";
      }
    }
    setErrors(next);
    return Object.keys(next).length === 0;
  }

  async function submit(e: React.FormEvent) {
    e.preventDefault();
    if (busy || !validate()) return;
    setBusy(true);
    setFailure(null);
    const body: RagIngestRequest = {
      title: draft.title.trim(),
      source: draft.source,
      content: draft.content,

      ...(tags.length ? { tags } : {}),
      ...(draft.url.trim() ? { url: draft.url.trim() } : {}),
      ...(draft.factoryId ? { factoryId: draft.factoryId } : {})
    };
    try {
      const res = pdf
        ? await uploadPdf(pdf, draft, tags)
        : await apiJson<RagIngestResponse>("/api/rag/ingest", { method: "POST", body, timeoutMs: 120_000 });
      setResult(res);
      toast.push({
        tone: res.embedded && !res.usageWarnings?.length ? "success" : "info",
        title: pdf ? "PDF added" : res.embedded ? "Document ingested" : "Document stored without vectors",
        description: pdf
          ? "Its text, tables, charts and scanned pages reach Ask within a few minutes."
          : `${res.chunks} chunk(s) · ${res.provider}/${res.model}`
      });
      onIngested();
    } catch (err) {
      if (isApiError(err) && Object.keys(err.fieldErrors).length) {
        setErrors(Object.fromEntries(Object.entries(err.fieldErrors).map(([k, v]) => [k, v.join(" ")])));
      }
      setFailure(errorMessage(err));
    } finally {
      setBusy(false);
    }
  }

  return (
    <Modal
      open={open}
      onClose={close}
      locked={busy}
      title="Add a document"
      description={
        allowShared
          ? "Saved here, then copied to Ask within a few minutes: to the chosen company only, or to the shared library every company searches."
          : "Saved here, then copied to Ask within a few minutes. Only your company's questions use it."
      }
      className="sm:max-w-2xl"
      testId="kb-ingest-dialog"
      footer={
        result ? (
          <>
            <Button variant="ghost" onClick={() => { setResult(null); setDraft(EMPTY); setPdf(null); }}>Add another</Button>
            <Button variant="primary" onClick={close}>Done</Button>
          </>
        ) : (
          <>
            <Button variant="ghost" onClick={close} disabled={busy}>Cancel</Button>
            <Button variant="primary" type="submit" form="kb-ingest-form" disabled={busy || tooLarge} data-testid="kb-ingest-submit">
              <Upload size={13} /> {busy ? "Ingesting…" : "Ingest document"}
            </Button>
          </>
        )
      }
    >
      {result ? (
        <div className="space-y-3" data-testid="kb-ingest-result">
          <Callout tone={result.embedded ? "success" : "warning"} title={result.embedded ? "Stored and embedded" : "Stored without vectors"}>
            <span className="font-mono">{result.documentId}</span>: {result.chunks} chunk(s) with {result.provider}/{result.model} ({result.dims} dims).
            {result.warning && <span className="block mt-1">{result.warning}</span>}
          </Callout>
          {!result.embedded && <p className="text-caption text-fg-secondary">Keyword search finds it now. Review a reindex once the embedder is available to add vectors.</p>}
          {!!result.usageWarnings?.length && (
            <Callout tone="warning" title="Monthly limit" testId="kb-ingest-usage-warning">
              <ul className="space-y-0.5">{result.usageWarnings.map((w) => <li key={w}>{w}</li>)}</ul>
            </Callout>
          )}
        </div>
      ) : (
        <form id="kb-ingest-form" onSubmit={submit} noValidate className="space-y-4">
          {failure && <Callout tone="danger" title="Not ingested">{failure}</Callout>}
          <div className="grid gap-4 sm:grid-cols-2">
            <Field label="Title *" error={errors.title}>
              {(p) => <Input id={p.id} aria-describedby={p.describedBy} aria-invalid={p.invalid} value={draft.title} maxLength={280} onChange={(e) => set("title", e.target.value)} data-testid="kb-title" />}
            </Field>

            <Field label="Source *" error={errors.source}>
              {(p) => (
                <Select id={p.id} aria-describedby={p.describedBy} value={draft.source} onChange={(e) => set("source", e.target.value as RagSource)} data-testid="kb-source">
                  {RAG_SOURCES.map((s) => <option key={s} value={s}>{SOURCE_LABEL[s]}</option>)}
                </Select>
              )}
            </Field>
            <Field label="For *" hint="A company's document is only ever used for that company's questions." className="sm:col-span-2">
              {(p) => (
                <Select id={p.id} aria-describedby={p.describedBy} value={draft.factoryId} onChange={(e) => set("factoryId", e.target.value)} data-testid="kb-for-select">
                  {allowShared && <option value="">Shared library (every company)</option>}
                  {(factories ?? []).map((f) => <option key={f.id} value={f.id}>{f.code} · {f.name}</option>)}
                </Select>
              )}
            </Field>
            <Field label="Tags" hint="Comma-separated, e.g. needle, sewing, safety" error={errors.tags}>
              {(p) => <Input id={p.id} aria-describedby={p.describedBy} aria-invalid={p.invalid} value={draft.tags} onChange={(e) => set("tags", e.target.value)} />}
            </Field>
            <Field label="Source URL" hint="Optional link to the original document" error={errors.url} className="sm:col-span-2">
              {(p) => <Input id={p.id} aria-describedby={p.describedBy} aria-invalid={p.invalid} type="url" value={draft.url} onChange={(e) => set("url", e.target.value)} placeholder="https://" />}
            </Field>
          </div>
          {pdf ? (
            <div className="surface-2 flex items-start gap-3 rounded-[var(--radius-control)] p-3" data-testid="kb-pdf-file">
              <BookOpenText size={18} className="mt-0.5 shrink-0 text-fg-secondary" aria-hidden />
              <div className="min-w-0 flex-1">
                <p className="truncate text-body font-medium">{pdf.name}</p>
                <p className="text-caption text-fg-secondary">
                  {formatSize(pdf.size)} · Ask reads its text, tables, charts, diagrams and pictures, and scanned pages too.
                </p>
                {errors.file && <p className="mt-1 text-caption text-[var(--risk-high)]">{errors.file}</p>}
              </div>
              <Button type="button" variant="ghost" size="sm" onClick={() => setPdf(null)} disabled={busy}>Remove</Button>
            </div>
          ) : (
          <Field
            label="Content *"
            hint={`Plain text or Markdown · ${(contentBytes / 1024).toFixed(1)} KB of 200 KB`}
            error={errors.content || (tooLarge ? "The text is larger than 200 KB." : null)}
          >
            {(p) => (
              <TextArea
                id={p.id}
                aria-describedby={p.describedBy}
                aria-invalid={p.invalid || tooLarge}
                rows={10}
                value={draft.content}
                onChange={(e) => set("content", e.target.value)}
                className="font-mono text-[13px]"
                data-testid="kb-content"
              />
            )}
          </Field>
          )}
          <div className="flex flex-wrap items-center gap-2">
            <input
              ref={fileRef}
              type="file"
              accept={ACCEPTED_FILES}
              className="sr-only"
              aria-label="Choose a PDF or a text file"
              data-testid="kb-file-input"
              onChange={(e) => {
                const f = e.target.files?.[0];
                if (f) void loadFile(f);
                e.target.value = "";
              }}
            />
            <Button type="button" variant="secondary" size="sm" onClick={() => fileRef.current?.click()}>
              <Upload size={13} /> {pdf ? "Choose another file" : "Choose a PDF or text file"}
            </Button>
            <span className="text-caption text-fg-tertiary">
              A PDF (up to {formatSize(KNOWLEDGE_MAX_PDF_BYTES)}) is uploaded as is. A .txt or .md file is read in your browser and sent as text.
            </span>
          </div>
        </form>
      )}
    </Modal>
  );
}

// ── Reindex ─────────────────────────────────────────────────────────────────

function ReindexDialog({ open, onClose, onDone }: { open: boolean; onClose: () => void; onDone: () => void }) {
  const toast = useToast();
  const [plan, setPlan] = useState<ReindexPlan | null>(null);
  const [loading, setLoading] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [ack, setAck] = useState(false);
  const [outcome, setOutcome] = useState<ReindexOutcome | null>(null);

  async function loadPlan() {
    setLoading(true);
    setError(null);
    setAck(false);
    try {
      setPlan(await apiJson<ReindexPlan>("/api/rag/reindex/plan"));
    } catch (e) {
      setError(reindexFailure(e).message);
    } finally {
      setLoading(false);
    }
  }

  // Load a fresh plan every time the dialog opens.
  useEffect(() => {
    if (!open) return;
    setPlan(null);
    setOutcome(null);
    void loadPlan();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [open]);

  async function confirm() {
    if (!plan || busy) return;
    setBusy(true);
    setError(null);
    try {
      const res = await apiJson<ReindexOutcome>("/api/rag/reindex", { method: "POST", body: { confirmPlanId: plan.planId }, timeoutMs: 15 * 60_000 });
      setOutcome(res);
      toast.push({ title: "Reindex complete", description: `${res.documents} document(s), ${res.chunks} chunk(s) re-embedded.` });
      onDone();
    } catch (e) {
      const f = reindexFailure(e);
      setError(f.message);
      if (f.plan) {
        setPlan(f.plan);
        setAck(false);
      }
    } finally {
      setBusy(false);
    }
  }

  const nothingToDo = plan && !plan.requiresReindex;

  return (
    <Modal
      open={open}
      onClose={onClose}
      locked={busy}
      title="Review reindex"
      description="Re-embeds stored documents with the current embedding settings. Nothing changes until you confirm this exact plan."
      className="sm:max-w-2xl"
      testId="kb-reindex-dialog"
      footer={
        outcome || nothingToDo ? (
          <Button variant="primary" onClick={onClose}>Close</Button>
        ) : (
          <>
            <Button variant="ghost" onClick={onClose} disabled={busy}>Cancel</Button>
            <Button variant="secondary" onClick={() => void loadPlan()} disabled={busy || loading}>Refresh plan</Button>
            <Button variant="danger" onClick={() => void confirm()} disabled={!plan || !ack || busy || loading} data-testid="kb-reindex-confirm">
              {busy ? "Re-embedding…" : "Confirm and re-embed"}
            </Button>
          </>
        )
      }
    >
      {error && <Callout tone="danger" className="mb-3" title="Nothing was changed">{error}</Callout>}
      {outcome ? (
        <Callout tone="success" title="Reindex complete"><ReindexOutcomeView outcome={outcome} /></Callout>
      ) : loading && !plan ? (
        <SkeletonRows rows={3} rowHeight="h-16" />
      ) : plan ? (
        nothingToDo ? (
          <Callout tone="success" title="Nothing to reindex" testId="kb-reindex-nothing">
            Every document already has vectors that match {plan.current.provider}/{plan.current.model}/{plan.current.dimensions}.
          </Callout>
        ) : (
          <div className="space-y-4">
            <ReindexPlanView plan={plan} />
            <label className="flex items-start gap-2 text-caption text-fg-secondary">
              <input type="checkbox" checked={ack} onChange={(e) => setAck(e.target.checked)} className="mt-0.5 accent-[var(--accent)]" data-testid="kb-reindex-ack" />
              <span>I reviewed this plan. Re-embed {plan.documents} document(s) ({plan.chunks} chunks){plan.cost.estimateUsd ? ` at an estimated ${plan.cost.isUpperBound ? "≤ " : ""}$${plan.cost.estimateUsd.toFixed(4)}` : ""}.</span>
            </label>
          </div>
        )
      ) : null}
    </Modal>
  );
}
