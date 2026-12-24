// Excel AI Analysis: client for /api/excel-ai/**. Response shapes are checked
// at runtime with zod; the API omits null fields, so optional = null.

import { z } from "zod";
import { ApiError, apiJson, errorFromResponse, isApiError } from "@/lib/api";
import { apiFetch } from "@/lib/auth";

/**
 * Build-time switch for the menu entry (the API has its own, EXCEL_AI_ENABLED).
 * On by default (switched on in production on 2026-12-15); NEXT_PUBLIC_EXCEL_AI_ENABLED=false at build time hides it.
 * Set it in the hosting provider's environment: next.config.mjs reloads only the repo-root .env files.
 */
export const EXCEL_AI_ENABLED: boolean = process.env.NEXT_PUBLIC_EXCEL_AI_ENABLED !== "false";

const capabilities = z.object({
  view: z.boolean(),
  queryInternal: z.boolean(),
  uploadExternal: z.boolean(),
  runAnalysis: z.boolean(),
  simulate: z.boolean(),
  export: z.boolean(),
  applyDraft: z.boolean(),
  scheduleReport: z.boolean(),
  viewAllSessions: z.boolean(),
  manageSettings: z.boolean(),
  readOnly: z.boolean(),
  uploadDisabledReason: z.string().optional(),
  applyDisabledReason: z.string().optional(),
});

const limits = z.object({
  maxFileMb: z.number(),
  supervisorMaxFileMb: z.number(),
  maxSheets: z.number(),
  maxRows: z.number(),
  maxColumns: z.number(),
  maxFilesPerSession: z.number(),
  dailyUploadsPerUser: z.number(),
  retentionDays: z.number(),
  maxSteps: z.number(),
  maxToolCalls: z.number(),
  dailyTokenBudget: z.number(),
});

/** The analysis rules in force: the factory's active ruleset version, or the defaults (no version). */
export const excelAiRulesetSchema = z.object({
  label: z.string(), id: z.string().optional(), version: z.number().optional(), maxUtilizationPct: z.number(),
  overtimeEfficiencyPct: z.number().optional(), changeoverLossPct: z.number(), minBatch: z.number(), atRiskMarginPct: z.number(),
  dhuThresholdPct: z.number(), reconcileTolerancePct: z.number(),
});
export type ExcelAiRuleset = z.infer<typeof excelAiRulesetSchema>;

export const excelAiStatusSchema = z.object({
  factoryId: z.string(),
  factoryName: z.string(),
  health: z.enum(["online", "degraded"]),
  healthReason: z.string().optional(),
  provider: z.string().optional(),
  model: z.string().optional(),
  promptVersion: z.string(),
  capabilities,
  limits,
  ruleset: excelAiRulesetSchema,
  checkedAt: z.string(),
});
export type ExcelAiStatus = z.infer<typeof excelAiStatusSchema>;
export type ExcelAiCapabilities = z.infer<typeof capabilities>;

export const excelAiSessionSchema = z.object({
  id: z.string(),
  factoryId: z.string(),
  title: z.string(),
  status: z.enum(["ACTIVE", "DELETED"]),
  createdAt: z.string(),
  lastActiveAt: z.string(),
  ownerEmail: z.string(),
  isMine: z.boolean(),
  messageCount: z.number(),
});
export type ExcelAiSession = z.infer<typeof excelAiSessionSchema>;

const sessionPage = z.object({
  items: z.array(excelAiSessionSchema),
  page: z.number(),
  pageSize: z.number(),
  total: z.number(),
});
export type ExcelAiSessionPage = z.infer<typeof sessionPage>;

const sessionDetail = z.object({
  session: excelAiSessionSchema,
  messages: z.array(z.object({
    id: z.string(),
    role: z.enum(["USER", "ASSISTANT"]),
    content: z.record(z.unknown()),
    runId: z.string().optional(),
    createdAt: z.string(),
  })),
});
export type ExcelAiSessionDetail = z.infer<typeof sessionDetail>;

// ── Uploaded datasets (phase E3) ────────────────────────────────────────────

const note = z.object({ code: z.string(), params: z.record(z.string()).optional() });
export type DatasetNote = z.infer<typeof note>;
const issue = z.object({ code: z.string(), count: z.number(), rows: z.array(z.number()) });
export type DatasetIssue = z.infer<typeof issue>;

export const excelAiDatasetSchema = z.object({
  id: z.string(),
  sessionId: z.string(),
  factoryId: z.string(),
  origin: z.string(),
  fileName: z.string(),
  sizeBytes: z.number(),
  status: z.enum(["AWAITING_UPLOAD", "PARSING", "MAPPING_NEEDED", "READY", "REJECTED", "DELETED"]),
  rejectCode: z.string().optional(),
  rejectParams: z.record(z.string()).optional(),
  createdAt: z.string(),
  expiresAt: z.string(),
  isOwner: z.boolean(),
  version: z.number(),
});
export type ExcelAiDataset = z.infer<typeof excelAiDatasetSchema>;

const sheetInfo = z.object({
  name: z.string(), hidden: z.boolean(), parsed: z.boolean(), skipReason: z.string().optional(),
  headerRow: z.number().optional(), headerRows: z.number(), rows: z.number(), columns: z.number(),
});
export type DatasetSheetInfo = z.infer<typeof sheetInfo>;
const columnProfile = z.object({
  name: z.string(), letter: z.string(), type: z.enum(["string", "number", "date", "boolean"]), unit: z.string().optional(),
  filled: z.number(), empty: z.number(), emptyRate: z.number(), distinct: z.number(), distinctCapped: z.boolean(),
  min: z.string().optional(), max: z.string().optional(), samples: z.array(z.string()), issues: z.array(issue),
});
export type DatasetColumn = z.infer<typeof columnProfile>;
const proposal = z.object({ column: z.string(), concept: z.string(), confidence: z.enum(["high", "medium"]), matchedName: z.string() });
const sheetProfile = z.object({
  sheet: z.string(), headerRow: z.number().optional(), headerRows: z.number(), rows: z.number(),
  columns: z.array(columnProfile), duplicateRows: issue.optional(), totalsRowsExcluded: z.array(z.number()),
  repeatedHeadersSkipped: z.number(), notes: z.array(note), proposed: z.array(proposal),
});
export type DatasetSheetProfile = z.infer<typeof sheetProfile>;
const qualityStatus = z.enum(["ok", "warning", "blocking"]);
export type QualityStatus = z.infer<typeof qualityStatus>;
const quality = z.object({
  sheet: z.string(), rows: z.number(), status: qualityStatus,
  columns: z.array(z.object({
    column: z.string(), concept: z.string(), status: qualityStatus, empty: z.number(), invalid: z.number(), outOfRange: z.number(), issues: z.array(issue),
  })),
  duplicateRows: issue.optional(), keyColumns: z.array(z.string()), duplicateKeys: issue.optional(), notes: z.array(note),
});
export type DatasetQuality = z.infer<typeof quality>;
const sheetMapping = z.object({ sheet: z.string(), columns: z.record(z.string()), confirmedAt: z.string(), confirmedBy: z.string(), quality });

export const excelAiDatasetDetailSchema = z.object({
  dataset: excelAiDatasetSchema,
  sheets: z.array(sheetInfo),
  profile: z.object({
    kind: z.string(), fileHash: z.string(), scan: z.string(), scanEngine: z.string().optional(),
    sheets: z.array(sheetProfile), notes: z.array(note), profiledAt: z.string(),
  }).optional(),
  mapping: z.object({ sheets: z.array(sheetMapping) }),
  snapshot: z.unknown().optional(),
  concepts: z.array(z.object({ id: z.string(), type: z.string() })),
});
export type ExcelAiDatasetDetail = z.infer<typeof excelAiDatasetDetailSchema>;

const uploadInit = z.object({
  dataset: excelAiDatasetSchema,
  upload: z.object({
    mode: z.enum(["direct", "api"]), url: z.string(), method: z.string(), headers: z.record(z.string()),
    expiresAt: z.string(), maxBytes: z.number(),
  }),
});

/** What a person sees while a file goes up: sending, then checking (parse + profile on the server). */
export type UploadStage = "sending" | "checking";

const q = (factoryId: string | null) => (factoryId ? `factoryId=${encodeURIComponent(factoryId)}` : "");

export const excelAiPaths = {
  status: (factoryId: string | null) => `/api/excel-ai/status?${q(factoryId)}`,
  sessions: (factoryId: string | null, search = "", when: { from?: string; to?: string; page?: number } = {}) =>
    `/api/excel-ai/sessions?pageSize=50&${q(factoryId)}${search ? `&search=${encodeURIComponent(search)}` : ""}${when.from ? `&from=${when.from}` : ""}${when.to ? `&to=${when.to}` : ""}${(when.page ?? 1) > 1 ? `&page=${when.page}` : ""}`,
  datasets: (sessionId: string) => `/api/excel-ai/datasets?sessionId=${encodeURIComponent(sessionId)}`,
  dataset: (id: string) => `/api/excel-ai/datasets/${encodeURIComponent(id)}`,
  catalog: (factoryId: string | null) => `/api/excel-ai/catalog?${q(factoryId)}`,
};

/** GET /api/excel-ai/catalog: the internal sources the caller may query, with when each last changed (absent = no data yet). */
export const excelAiCatalogSchema = z.object({
  factoryId: z.string(),
  sources: z.array(z.object({
    id: z.string(), title: z.string(), description: z.string(), scope: z.string(), lastUpdated: z.string().optional(), personLevel: z.boolean(),
  }).passthrough()),
  checkedAt: z.string(),
}).passthrough();
export type ExcelAiCatalog = z.infer<typeof excelAiCatalogSchema>;

/** Upload and parsing can take a while for a large workbook. */
const UPLOAD_TIMEOUT_MS = 5 * 60_000;

/** Send the file to the slot the API gave: straight to private storage (signed URL, no cookies or token) or to the API. */
async function sendFile(slot: z.infer<typeof uploadInit>["upload"], file: File): Promise<void> {
  const ctrl = new AbortController();
  const timer = setTimeout(() => ctrl.abort(), UPLOAD_TIMEOUT_MS);
  let res: Response;
  try {
    const init: RequestInit = { method: slot.method, headers: slot.headers, body: file, cache: "no-store", signal: ctrl.signal };
    res = slot.mode === "direct" ? await fetch(slot.url, { ...init, credentials: "omit" }) : await apiFetch(slot.url, init);
  } catch (e) {
    if ((e as Error).name === "AbortError") throw new ApiError({ status: 0, kind: "timeout", message: "The upload took too long. Check the connection and try again.", code: "upload_timeout" });
    throw new ApiError({ status: 0, kind: "network", message: "Could not reach the server. Check your connection and try again.", code: "upload_network" });
  } finally {
    clearTimeout(timer);
  }
  if (res.ok) return;
  if (slot.mode === "api") throw await errorFromResponse(res);
  // Storage answers in its own format; say plainly that the file did not arrive.
  throw new ApiError({ status: res.status, kind: "unavailable", message: "The file could not be stored. Try again.", code: "storage_upload_failed" });
}

export const excelAiApi = {
  async status(factoryId: string | null): Promise<ExcelAiStatus> {
    return excelAiStatusSchema.parse(await apiJson(excelAiPaths.status(factoryId)));
  },
  async sessions(factoryId: string | null, search = ""): Promise<ExcelAiSessionPage> {
    return sessionPage.parse(await apiJson(excelAiPaths.sessions(factoryId, search)));
  },
  async createSession(factoryId: string | null, title?: string): Promise<ExcelAiSessionDetail> {
    return sessionDetail.parse(await apiJson("/api/excel-ai/sessions", { method: "POST", body: { factoryId, title } }));
  },
  async renameSession(id: string, title: string): Promise<ExcelAiSession> {
    return excelAiSessionSchema.parse(await apiJson(`/api/excel-ai/sessions/${encodeURIComponent(id)}`, { method: "PUT", body: { title } }));
  },
  async deleteSession(id: string): Promise<ExcelAiSession> {
    return excelAiSessionSchema.parse(await apiJson(`/api/excel-ai/sessions/${encodeURIComponent(id)}`, { method: "DELETE" }));
  },
  /**
   * Upload a file into a session: ask for a slot, send the bytes, then ask the API to check and profile it.
   * Resolves with the dataset (status MAPPING_NEEDED, or REJECTED with a reason the person can act on).
   */
  async uploadFile(factoryId: string, sessionId: string, file: File, onStage?: (s: UploadStage) => void): Promise<ExcelAiDatasetDetail> {
    onStage?.("sending");
    const slot = uploadInit.parse(await apiJson("/api/excel-ai/uploads/init", {
      method: "POST", body: { factoryId, sessionId, fileName: file.name, sizeBytes: file.size },
    }));
    await sendFile(slot.upload, file);
    onStage?.("checking");
    return excelAiDatasetDetailSchema.parse(await apiJson(`/api/excel-ai/uploads/${encodeURIComponent(slot.dataset.id)}/complete`, {
      method: "POST", timeoutMs: UPLOAD_TIMEOUT_MS,
    }));
  },
  async datasets(sessionId: string): Promise<ExcelAiDataset[]> {
    return z.array(excelAiDatasetSchema).parse(await apiJson(excelAiPaths.datasets(sessionId)));
  },
  async dataset(id: string): Promise<ExcelAiDatasetDetail> {
    return excelAiDatasetDetailSchema.parse(await apiJson(excelAiPaths.dataset(id)));
  },
  /** Confirm one sheet's mapping (column → concept id, "" = not mapped); returns the dataset with its quality report. */
  async mapDataset(id: string, sheet: string, columns: Record<string, string>, expectedVersion: number): Promise<ExcelAiDatasetDetail> {
    return excelAiDatasetDetailSchema.parse(await apiJson(`${excelAiPaths.dataset(id)}/mapping`, {
      method: "POST", body: { sheet, columns, expectedVersion },
    }));
  },
  async deleteDataset(id: string): Promise<ExcelAiDataset> {
    return excelAiDatasetSchema.parse(await apiJson(excelAiPaths.dataset(id), { method: "DELETE" }));
  },
};

// ── Asking the assistant (phase E4) ─────────────────────────────────────────
// Answers are typed blocks. Tables, charts and sources are filled by the server
// from tool results; each block is checked on its own so one bad block shows an
// error card and the rest of the answer still renders.

const cell = z.union([z.string(), z.number(), z.boolean(), z.null()]);
const period = z.object({ from: z.string(), to: z.string() });
const provenance = z.array(z.string());

export const blockSchemas = {
  summary: z.object({ type: z.literal("summary"), text: z.string(), confidence: z.enum(["high", "medium", "low"]), dataQuality: z.enum(["ok", "warnings"]) }),
  table: z.object({
    type: z.literal("table"), title: z.string(),
    columns: z.array(z.object({ key: z.string(), label: z.string(), type: z.string(), unit: z.string().optional(), role: z.string() })),
    rows: z.array(z.array(cell)), totals: z.array(cell).optional(), totalRows: z.number(), truncated: z.boolean(), hiddenGroups: z.number(),
    notes: z.array(z.string()), period: period.optional(), sourceLabel: z.string(), provenance,
  }),
  chart: z.object({
    type: z.literal("chart"), kind: z.enum(["bar", "line", "stacked", "pie"]), title: z.string(), xKey: z.string(), xLabel: z.string(),
    categories: z.array(z.string()),
    series: z.array(z.object({ key: z.string(), label: z.string(), unit: z.string().optional(), values: z.array(z.number().nullable()) })),
    provenance,
  }),
  decision: z.object({
    type: z.literal("decision"), recommendation: z.string(), rationale: z.array(z.string()), alternatives: z.array(z.string()),
    risks: z.array(z.string()), assumptions: z.array(z.string()), needsApprovalFrom: z.array(z.string()), provenance,
  }),
  warnings: z.object({
    type: z.literal("warnings"),
    items: z.array(z.object({ text: z.string().optional(), code: z.string().optional(), params: z.record(z.string()).optional() })),
  }),
  clarification: z.object({ type: z.literal("clarification"), question: z.string(), options: z.array(z.string()) }),
  actions: z.object({
    type: z.literal("actions"),
    items: z.array(z.object({
      id: z.enum(["export", "apply_draft", "chart", "simulate"]), enabled: z.boolean(), disabledReason: z.string().optional(), target: z.string().optional(),
    })),
  }),
  sources: z.object({
    type: z.literal("sources"),
    internal: z.array(z.object({
      sourceId: z.string(), title: z.string(), asOf: z.string().optional(), from: z.string(), to: z.string(), scope: z.string(),
      dataSource: z.string().optional(), queryHash: z.string(),
    })),
    external: z.array(z.object({ datasetId: z.string(), file: z.string(), sheet: z.string() })),
  }),
} as const;

export type BlockType = keyof typeof blockSchemas;
export type AnswerBlock = { [K in BlockType]: z.infer<(typeof blockSchemas)[K]> }[BlockType];
export type TableBlock = z.infer<typeof blockSchemas.table>;
export type ChartBlock = z.infer<typeof blockSchemas.chart>;
export type ActionsBlock = z.infer<typeof blockSchemas.actions>;
export type ActionItem = ActionsBlock["items"][number];
/** A block as received: checked, or kept as an error card with its type (never rendered raw). */
export type ParsedBlock = { ok: true; block: AnswerBlock } | { ok: false; type: string };

/**
 * Drops null-valued object fields: stored answers keep them (the database stores the JSON as written), while the
 * live stream and the schemas treat a missing field as null. Array items are kept — a null table cell is data.
 */
export function dropNulls(v: unknown): unknown {
  if (Array.isArray(v)) return v.map(dropNulls);
  if (v !== null && typeof v === "object") {
    const out: Record<string, unknown> = {};
    for (const [k, x] of Object.entries(v as Record<string, unknown>)) if (x !== null) out[k] = dropNulls(x);
    return out;
  }
  return v;
}

export function parseBlock(input: unknown): ParsedBlock {
  const raw = dropNulls(input);
  const type = typeof raw === "object" && raw !== null && typeof (raw as { type?: unknown }).type === "string" ? (raw as { type: string }).type : "";
  const schema = (blockSchemas as Record<string, z.ZodTypeAny>)[type];
  const r = schema?.safeParse(raw);
  return r?.success ? { ok: true, block: r.data as AnswerBlock } : { ok: false, type: type || "unknown" };
}

const answerContent = z.object({
  runId: z.string(), language: z.string(), blocks: z.array(z.unknown()), aiGenerated: z.boolean(),
  modelProvider: z.string().optional(), modelName: z.string().optional(), promptVersion: z.string(), ruleset: z.string().optional(),
  dataAsOf: z.string().optional(), verified: z.boolean(),
});
export type ExcelAiAnswer = Omit<z.infer<typeof answerContent>, "blocks"> & { blocks: ParsedBlock[] };

export function parseAnswer(raw: unknown): ExcelAiAnswer | null {
  const r = answerContent.safeParse(dropNulls(raw));
  return r.success ? { ...r.data, blocks: r.data.blocks.map(parseBlock) } : null;
}

const runStatus = z.enum(["QUEUED", "RUNNING", "SUCCEEDED", "FAILED", "CANCELLED"]);
export type ExcelAiRunStatus = z.infer<typeof runStatus>;
export const isRunOpen = (s: ExcelAiRunStatus) => s === "QUEUED" || s === "RUNNING";

const stepLabel = z.object({ code: z.string(), params: z.record(z.string()) });
export type StepLabel = z.infer<typeof stepLabel>;

export const excelAiRunSchema = z.object({
  id: z.string(), sessionId: z.string(), factoryId: z.string(), status: runStatus, startedAt: z.string(), endedAt: z.string().optional(),
  stepCount: z.number(), modelProvider: z.string().optional(), modelName: z.string().optional(), promptVersion: z.string(),
  errorCode: z.string().optional(), inputTokens: z.number().optional(), outputTokens: z.number().optional(), isOwner: z.boolean(),
  messageId: z.string().optional(), answerMessageId: z.string().optional(),
});
export type ExcelAiRun = z.infer<typeof excelAiRunSchema>;

const stepType = z.enum(["PLAN", "TOOL", "VALIDATE", "ANSWER", "CLARIFY", "ERROR"]);
const stepStatus = z.enum(["OK", "ERROR", "DENIED"]);
const runStep = z.object({
  idx: z.number(), type: stepType, tool: z.string().optional(), status: stepStatus, durationMs: z.number(), label: stepLabel,
});
export type ExcelAiStep = z.infer<typeof runStep>;

export const excelAiTraceSchema = z.object({
  run: excelAiRunSchema,
  steps: z.array(runStep.extend({ createdAt: z.string(), input: z.unknown(), output: z.unknown().optional() })),
  answer: z.unknown().optional(),
});
export type ExcelAiTrace = z.infer<typeof excelAiTraceSchema>;

/** What the page hears while a run goes on (server-sent events, or the polling fallback). */
export type RunEvent =
  | { event: "run"; runId: string; status: ExcelAiRunStatus }
  | { event: "step"; step: ExcelAiStep }
  | { event: "done"; runId: string; status: ExcelAiRunStatus; errorCode?: string; messageId?: string; answer: ExcelAiAnswer | null };

const sseRun = z.object({ runId: z.string(), status: runStatus });
const sseDone = z.object({ runId: z.string(), status: runStatus, errorCode: z.string().optional(), messageId: z.string().optional(), answer: z.unknown().optional() });

function toRunEvent(name: string, data: unknown): RunEvent | null {
  if (name === "run") { const r = sseRun.safeParse(data); return r.success ? { event: "run", ...r.data } : null; }
  if (name === "step") { const r = runStep.safeParse(data); return r.success ? { event: "step", step: r.data } : null; }
  if (name === "done") {
    const r = sseDone.safeParse(data);
    return r.success ? { event: "done", runId: r.data.runId, status: r.data.status, errorCode: r.data.errorCode, messageId: r.data.messageId, answer: parseAnswer(r.data.answer) } : null;
  }
  return null; // block / clarification / error are all in "done" too
}

/** Read a text/event-stream body; resolves when the stream ends. */
async function readEvents(res: Response, onEvent: (e: RunEvent) => void, signal?: AbortSignal): Promise<void> {
  const reader = res.body?.getReader();
  if (!reader) return;
  const decoder = new TextDecoder();
  let buffer = "";
  const onAbort = () => { void reader.cancel().catch(() => undefined); };
  signal?.addEventListener("abort", onAbort);
  try {
    for (;;) {
      const { value, done } = await reader.read();
      if (done) break;
      buffer += decoder.decode(value, { stream: true }).replace(/\r\n/g, "\n");
      let cut: number;
      while ((cut = buffer.indexOf("\n\n")) >= 0) {
        const chunk = buffer.slice(0, cut);
        buffer = buffer.slice(cut + 2);
        let name = "message";
        const data: string[] = [];
        for (const line of chunk.split("\n")) {
          if (line.startsWith(":")) continue; // keep-alive comment
          if (line.startsWith("event:")) name = line.slice(6).trim();
          else if (line.startsWith("data:")) data.push(line.slice(5).trimStart());
        }
        if (data.length === 0) continue;
        try {
          const e = toRunEvent(name, JSON.parse(data.join("\n")));
          if (e) onEvent(e);
        } catch { /* a malformed event is skipped; the final state comes from "done" or polling */ }
      }
    }
  } finally {
    signal?.removeEventListener("abort", onAbort);
  }
}

const POLL_MS = 1500;
const POLL_LIMIT_MS = 5 * 60_000;

/** Fallback when streaming is unavailable or drops: poll the trace until the run ends. */
async function pollRun(runId: string, onEvent: (e: RunEvent) => void, seen: Set<number>, signal?: AbortSignal): Promise<void> {
  const started = Date.now();
  while (!signal?.aborted && Date.now() - started < POLL_LIMIT_MS) {
    const trace = excelAiTraceSchema.parse(await apiJson(`/api/excel-ai/runs/${encodeURIComponent(runId)}`));
    for (const s of trace.steps) {
      if (seen.has(s.idx)) continue;
      seen.add(s.idx);
      onEvent({ event: "step", step: { idx: s.idx, type: s.type, tool: s.tool, status: s.status, durationMs: s.durationMs, label: s.label } });
    }
    if (!isRunOpen(trace.run.status)) {
      onEvent({ event: "done", runId, status: trace.run.status, errorCode: trace.run.errorCode, messageId: trace.run.answerMessageId, answer: parseAnswer(trace.answer) });
      return;
    }
    await new Promise((r) => setTimeout(r, POLL_MS));
  }
  if (!signal?.aborted) throw new ApiError({ status: 0, kind: "timeout", message: "The assistant took too long.", code: "run_poll_timeout" });
}

export const excelAiRunApi = {
  /**
   * Ask in a session. Streams the run (server-sent events); falls back to polling when the
   * response is not a stream or the stream drops before "done". Rejects with the API's problem
   * (run_in_progress, token_budget, model_not_configured…) when the question is refused.
   */
  async ask(sessionId: string, text: string, onEvent: (e: RunEvent) => void, signal?: AbortSignal): Promise<void> {
    let res: Response;
    try {
      res = await apiFetch(`/api/excel-ai/sessions/${encodeURIComponent(sessionId)}/messages`, {
        method: "POST", headers: { "Content-Type": "application/json", Accept: "text/event-stream" },
        body: JSON.stringify({ text }), cache: "no-store", signal,
      });
    } catch (e) {
      if ((e as Error).name === "AbortError") return;
      throw new ApiError({ status: 0, kind: "network", message: "Could not reach the server. Check your connection and try again.", code: "ask_network" });
    }
    if (!res.ok) throw await errorFromResponse(res);

    let runId: string | null = null;
    let finished = false;
    const seen = new Set<number>();
    const relay = (e: RunEvent) => {
      if (e.event === "run") runId = e.runId;
      if (e.event === "step") seen.add(e.step.idx);
      if (e.event === "done") finished = true;
      onEvent(e);
    };
    if ((res.headers.get("content-type") ?? "").includes("text/event-stream")) {
      try { await readEvents(res, relay, signal); } catch { /* dropped: poll below */ }
    } else {
      const run = excelAiRunSchema.parse(await res.json());
      relay({ event: "run", runId: run.id, status: run.status });
    }
    if (!finished && runId && !signal?.aborted) await pollRun(runId, relay, seen, signal);
  },
  /** Follow a run already going (an analysis reopened while it works): polls until it ends. */
  async follow(runId: string, onEvent: (e: RunEvent) => void, signal?: AbortSignal): Promise<void> {
    onEvent({ event: "run", runId, status: "RUNNING" });
    await pollRun(runId, onEvent, new Set<number>(), signal);
  },
  async cancel(runId: string): Promise<ExcelAiRun> {
    return excelAiRunSchema.parse(await apiJson(`/api/excel-ai/runs/${encodeURIComponent(runId)}/cancel`, { method: "POST" }));
  },
  async trace(runId: string): Promise<ExcelAiTrace> {
    return excelAiTraceSchema.parse(await apiJson(`/api/excel-ai/runs/${encodeURIComponent(runId)}`));
  },
  async session(sessionId: string): Promise<ExcelAiSessionDetail> {
    return sessionDetail.parse(await apiJson(`/api/excel-ai/sessions/${encodeURIComponent(sessionId)}`));
  },
};

/** Accepted file types for the file picker (the API checks the content, not just the name). */
export const EXCEL_AI_ACCEPT = ".xlsx,.csv,application/vnd.openxmlformats-officedocument.spreadsheetml.sheet,text/csv";

/** The stable error code of an Excel AI problem response (`code`), else null. */
export function problemCode(e: unknown): string | null {
  if (!isApiError(e)) return null;
  const body = e.body as { code?: unknown } | null;
  return typeof body?.code === "string" ? body.code : e.code;
}

/** Which Appendix B starter prompts fit the user's roles (i18n keys under excelAi.starters). */
export function starterGroups(roles: string[]): string[] {
  const map: Record<string, string> = {
    PlanningOfficer: "planning", FactoryManager: "manager", ManagementViewer: "manager", FactoryAdmin: "manager", SuperAdmin: "manager",
    ProductionSupervisor: "manager", Merchandiser: "merchandiser", ProcurementOfficer: "procurement", StoreOfficer: "store",
    AccountsOfficer: "accounts", QcOfficer: "qc", CommercialOfficer: "commercial", HrOfficer: "hr", MaintenanceOfficer: "maintenance",
  };
  const groups = [...new Set(roles.map((r) => map[r]).filter((g): g is string => !!g))];
  return groups.length > 0 ? groups : ["manager"];
}

// ── Scenario panel (phase E6) ───────────────────────────────────────────────
// A what-if on an allocation proposal of the person's own answer, worked out by
// the server's allocator without the language model. Nothing is written.

export const excelAiScenarioBaseSchema = z.object({
  base: z.string(), tool: z.string(), lines: z.array(z.string()), requested: z.number(), requests: z.number(),
  from: z.string(), to: z.string(), smv: z.number(), ruleset: excelAiRulesetSchema,
});
export type ExcelAiScenarioBase = z.infer<typeof excelAiScenarioBaseSchema>;

export const excelAiSimulationSchema = z.object({
  base: z.string(), label: z.string(), table: z.unknown(), allocatedBefore: z.number(), allocatedAfter: z.number(),
  unallocatedBefore: z.number(), unallocatedAfter: z.number(), warnings: z.array(z.string()), assumptions: z.array(z.string()),
  ruleset: excelAiRulesetSchema,
});
export type ExcelAiSimulation = Omit<z.infer<typeof excelAiSimulationSchema>, "table"> & { table: ParsedBlock };

export type ExcelAiScenarioWrite = {
  base: string;
  label?: string;
  overtime?: { hoursPerDay: number; days: number; lines?: string[] };
  efficiencyChangePts?: number;
  operatorsChange?: number;
  unavailableLines?: string[];
  materialDelayDays?: number;
  quantity?: number;
  dueDate?: string;
};

export const excelAiScenarioApi = {
  async base(runId: string, base: string): Promise<ExcelAiScenarioBase> {
    return excelAiScenarioBaseSchema.parse(dropNulls(await apiJson(`/api/excel-ai/runs/${encodeURIComponent(runId)}/scenario?base=${encodeURIComponent(base)}`)));
  },
  async simulate(runId: string, body: ExcelAiScenarioWrite): Promise<ExcelAiSimulation> {
    const r = excelAiSimulationSchema.parse(dropNulls(await apiJson(`/api/excel-ai/runs/${encodeURIComponent(runId)}/simulate`, { method: "POST", body })));
    return { ...r, table: parseBlock(r.table) };
  },
};

// ── Actions (phase E7) ──────────────────────────────────────────────────────
// Export an answer as .xlsx; send an allocation proposal for approval (preview
// first; sending carries an idempotency key, so a retry or double click sends it
// once); the analysis ruleset's versions; saved templates (run again without the
// language model). The API enforces every rule; these calls only carry them.

const applyItem = z.object({ lineId: z.string(), lineName: z.string(), quantity: z.number(), plannedStart: z.string(), plannedEnd: z.string() });
export type ExcelAiApplyItem = z.infer<typeof applyItem>;

export const excelAiProposalSchema = z.object({
  id: z.string(), status: z.enum(["PENDING_APPROVAL", "APPROVED", "REJECTED"]), approvalId: z.string(), runId: z.string(), sessionId: z.string(),
  question: z.string(), orderId: z.string(), orderNumber: z.string(), items: z.array(applyItem), proposed: z.number(),
  assumptions: z.array(z.string()), sources: z.array(z.string()), ruleset: z.string(), note: z.string().optional(),
  createdByEmail: z.string(), createdAt: z.string(), decidedByEmail: z.string().optional(), decidedAt: z.string().optional(),
  allocationIds: z.array(z.string()), replayed: z.boolean(),
});
export type ExcelAiProposal = z.infer<typeof excelAiProposalSchema>;

export const excelAiApplyPreviewSchema = z.object({
  dryRun: z.boolean(), runId: z.string(), base: z.string(), orderId: z.string(), orderNumber: z.string(), orderQuantity: z.number(),
  alreadyAllocated: z.number(), proposed: z.number(), items: z.array(applyItem),
  conflicts: z.array(z.object({ code: z.string(), message: z.string(), blocking: z.boolean() })),
  assumptions: z.array(z.string()), ruleset: z.string(), proposal: excelAiProposalSchema.optional(),
});
export type ExcelAiApplyPreview = z.infer<typeof excelAiApplyPreviewSchema>;

const orderOption = z.object({
  id: z.string(), orderNumber: z.string(), buyer: z.string().optional(), style: z.string().optional(), quantity: z.number(), allocated: z.number(), dueDate: z.string(),
});
export type ExcelAiOrderOption = z.infer<typeof orderOption>;

const rulesetVersion = z.object({
  id: z.string(), version: z.number(), status: z.enum(["PENDING_APPROVAL", "ACTIVE", "RETIRED", "REJECTED"]), params: z.record(z.unknown()),
  changeNote: z.string().optional(), createdByEmail: z.string(), createdAt: z.string(), approvedByEmail: z.string().optional(),
  approvedAt: z.string().optional(), isMine: z.boolean(),
});
export type ExcelAiRulesetVersion = z.infer<typeof rulesetVersion>;
const rulesetList = z.object({ factoryId: z.string(), active: excelAiRulesetSchema, versions: z.array(rulesetVersion) });
export type ExcelAiRulesetList = z.infer<typeof rulesetList>;

export const excelAiTemplateSchema = z.object({
  id: z.string(), factoryId: z.string(), name: z.string(), question: z.string(), tools: z.array(z.string()), baseDate: z.string(),
  createdAt: z.string(), lastRunAt: z.string().optional(),
});
export type ExcelAiTemplate = z.infer<typeof excelAiTemplateSchema>;
const templateRun = z.object({ sessionId: z.string(), runId: z.string(), daysShifted: z.number(), steps: z.number(), failed: z.number() });
export type ExcelAiTemplateRun = z.infer<typeof templateRun>;

/** The file name the server gave (Content-Disposition, RFC 5987 first). */
function dispositionName(header: string | null): string | null {
  if (!header) return null;
  const star = /filename\*=UTF-8''([^;]+)/i.exec(header);
  if (star) { try { return decodeURIComponent(star[1].trim()); } catch { /* fall through */ } }
  const plain = /filename="?([^";]+)"?/i.exec(header);
  return plain ? plain[1].trim() : null;
}

/** Hand a file to the browser as a download. */
export function saveFile(blob: Blob, name: string) {
  const url = URL.createObjectURL(blob);
  const a = document.createElement("a");
  a.href = url;
  a.download = name;
  document.body.appendChild(a);
  a.click();
  a.remove();
  setTimeout(() => URL.revokeObjectURL(url), 1000);
}

async function send(path: string, init: RequestInit, code: string): Promise<Response> {
  let res: Response;
  try {
    res = await apiFetch(path, { cache: "no-store", ...init });
  } catch {
    throw new ApiError({ status: 0, kind: "network", message: "Could not reach the server. Check your connection and try again.", code });
  }
  if (!res.ok) throw await errorFromResponse(res);
  return res;
}

export const excelAiActionApi = {
  /** The answer of a run as .xlsx: downloads it and returns the file name. */
  async exportRun(runId: string): Promise<string> {
    const res = await send("/api/excel-ai/actions/export", { method: "POST", headers: { "Content-Type": "application/json" }, body: JSON.stringify({ runId }) }, "export_network");
    const name = dispositionName(res.headers.get("Content-Disposition")) ?? "analysis.xlsx";
    saveFile(await res.blob(), name);
    return name;
  },
  async orders(runId: string): Promise<ExcelAiOrderOption[]> {
    return z.array(orderOption).parse(dropNulls(await apiJson(`/api/excel-ai/runs/${encodeURIComponent(runId)}/orders`)));
  },
  async preview(body: { runId: string; base: string; orderId: string; note?: string }): Promise<ExcelAiApplyPreview> {
    return excelAiApplyPreviewSchema.parse(dropNulls(await apiJson("/api/excel-ai/actions/apply-draft?dryRun=true", { method: "POST", body })));
  },
  /** Sends the proposal; the same key returns the same proposal (a retry never sends twice). */
  async propose(body: { runId: string; base: string; orderId: string; note?: string }, idempotencyKey: string): Promise<ExcelAiApplyPreview> {
    const res = await send("/api/excel-ai/actions/apply-draft?dryRun=false", {
      method: "POST", headers: { "Content-Type": "application/json", "Idempotency-Key": idempotencyKey }, body: JSON.stringify(body),
    }, "apply_network");
    return excelAiApplyPreviewSchema.parse(dropNulls(await res.json()));
  },
  async rulesets(factoryId: string): Promise<ExcelAiRulesetList> {
    return rulesetList.parse(dropNulls(await apiJson(`/api/excel-ai/rulesets?factoryId=${encodeURIComponent(factoryId)}`)));
  },
  async proposeRuleset(factoryId: string, params: Record<string, number>, changeNote: string): Promise<ExcelAiRulesetVersion> {
    return rulesetVersion.parse(dropNulls(await apiJson("/api/excel-ai/rulesets", { method: "POST", body: { factoryId, params, changeNote } })));
  },
  async decideRuleset(id: string, approve: boolean, note?: string): Promise<ExcelAiRulesetVersion> {
    return rulesetVersion.parse(dropNulls(await apiJson(`/api/excel-ai/rulesets/${encodeURIComponent(id)}/${approve ? "approve" : "reject"}`, { method: "POST", body: { note: note?.trim() || null } })));
  },
  async templates(factoryId: string): Promise<ExcelAiTemplate[]> {
    return z.array(excelAiTemplateSchema).parse(dropNulls(await apiJson(`/api/excel-ai/templates?factoryId=${encodeURIComponent(factoryId)}`)));
  },
  async saveTemplate(runId: string, name: string): Promise<ExcelAiTemplate> {
    return excelAiTemplateSchema.parse(dropNulls(await apiJson("/api/excel-ai/templates", { method: "POST", body: { runId, name } })));
  },
  async renameTemplate(id: string, name: string): Promise<ExcelAiTemplate> {
    return excelAiTemplateSchema.parse(dropNulls(await apiJson(`/api/excel-ai/templates/${encodeURIComponent(id)}`, { method: "PUT", body: { title: name } })));
  },
  async deleteTemplate(id: string): Promise<ExcelAiTemplate> {
    return excelAiTemplateSchema.parse(dropNulls(await apiJson(`/api/excel-ai/templates/${encodeURIComponent(id)}`, { method: "DELETE" })));
  },
  async runTemplate(id: string): Promise<ExcelAiTemplateRun> {
    return templateRun.parse(await apiJson(`/api/excel-ai/templates/${encodeURIComponent(id)}/run`, { method: "POST", timeoutMs: 120_000 }));
  },
};

// ── Feedback and metrics (phase E8) ─────────────────────────────────────────

const metricsSchema = z.object({
  factoryId: z.string(), from: z.string(), to: z.string(),
  runs: z.object({
    total: z.number(), succeeded: z.number(), failed: z.number(), cancelled: z.number(), open: z.number(), failedBy: z.record(z.number()),
    p50Ms: z.number().optional(), p95Ms: z.number().optional(), stepsPerRun: z.number(), inputTokens: z.number(), outputTokens: z.number(),
  }),
  tools: z.object({ calls: z.number(), errors: z.number(), denied: z.number() }),
  uploads: z.object({ total: z.number(), rejected: z.number(), parseFailed: z.number(), rejectedBy: z.record(z.number()) }),
  feedback: z.object({ up: z.number(), down: z.number() }),
  proposals: z.object({ sent: z.number(), approved: z.number(), rejected: z.number(), pending: z.number(), rejectionRate: z.number().optional() }),
  exports: z.number(), queueDepth: z.number(), modelPaused: z.boolean(), modelPausedUntil: z.string().optional(),
  alerts: z.array(z.object({ code: z.string(), rate: z.number(), threshold: z.number(), count: z.number(), of: z.number() })),
});
export type ExcelAiMetrics = z.infer<typeof metricsSchema>;

export const excelAiInsightApi = {
  /** Thumbs up or down on an answer, with an optional reason; a new rating replaces the earlier one. */
  async feedback(runId: string, rating: "up" | "down", reason?: string): Promise<void> {
    await apiJson(`/api/excel-ai/runs/${encodeURIComponent(runId)}/feedback`, { method: "POST", body: { rating, reason: reason?.trim() || null } });
  },
  async metrics(factoryId: string, days: number): Promise<ExcelAiMetrics> {
    return metricsSchema.parse(dropNulls(await apiJson(`/api/excel-ai/metrics?factoryId=${encodeURIComponent(factoryId)}&days=${days}`)));
  },
};
