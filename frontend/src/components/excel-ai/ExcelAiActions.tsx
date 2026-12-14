"use client";

// Excel AI phase E7: acting on answers. Apply to plan (preview → confirm → a proposal
// in the Approvals queue; one idempotency key per confirmed proposal, so a retry or a
// double click sends it once), save an answer as a template and run templates again
// (without the language model), the analysis rules (an administrator proposes, another
// approves), and the proposal as the approver sees it in Approvals. The API enforces
// every rule; these views carry them and explain refusals.

import { useEffect, useMemo, useState } from "react";
import Link from "next/link";
import { CheckCircle2, Play, Send } from "lucide-react";
import { Badge, type BadgeTone } from "@/components/ui/Badge";
import { Button } from "@/components/ui/Button";
import { Callout } from "@/components/ui/Callout";
import { Field } from "@/components/ui/Field";
import { Input } from "@/components/ui/Input";
import { ConfirmDialog, Modal } from "@/components/ui/Modal";
import { Skeleton } from "@/components/ui/Skeleton";
import { useToast } from "@/components/ui/Toast";
import { formatDate, formatDateTime, formatNumber } from "@/lib/format";
import { useT } from "@/lib/useT";
import {
  excelAiActionApi, excelAiInsightApi, type ExcelAiApplyPreview, type ExcelAiMetrics, type ExcelAiOrderOption, type ExcelAiProposal, type ExcelAiRulesetList, type ExcelAiTemplate,
} from "@/lib/excelAi";
import { explainExcelAiError } from "@/components/excel-ai/ExcelAiDatasets";

type T = ReturnType<typeof useT>["t"];

function newKey(): string {
  return typeof crypto !== "undefined" && "randomUUID" in crypto ? crypto.randomUUID() : `${Date.now()}-${Math.random().toString(36).slice(2)}`;
}

function ItemsTable({ items, testId }: { items: ExcelAiProposal["items"]; testId?: string }) {
  const { t } = useT();
  return (
    <div className="overflow-auto rounded-md border border-border-subtle">
      <table className="w-full text-caption" data-testid={testId}>
        <thead className="bg-surface-2">
          <tr>
            <th scope="col" className="px-2 py-1.5 text-left font-medium text-fg-secondary">{t("excelAi.apply.line")}</th>
            <th scope="col" className="px-2 py-1.5 text-right font-medium text-fg-secondary">{t("excelAi.apply.quantity")}</th>
            <th scope="col" className="px-2 py-1.5 text-left font-medium text-fg-secondary">{t("excelAi.apply.dates")}</th>
          </tr>
        </thead>
        <tbody className="divide-y divide-border-subtle">
          {items.map((i) => (
            <tr key={i.lineId}>
              <td className="px-2 py-1 text-fg-primary">{i.lineName}</td>
              <td className="px-2 py-1 text-right tabular-nums text-fg-primary">{formatNumber(i.quantity)}</td>
              <td className="px-2 py-1 text-fg-secondary">{formatDate(i.plannedStart)} – {formatDate(i.plannedEnd)}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

// ── Apply to plan ───────────────────────────────────────────────────────────

export function ApplyDialog({ target, onClose }: { target: { runId: string; base: string } | null; onClose: () => void }) {
  const { t } = useT();
  const [orders, setOrders] = useState<ExcelAiOrderOption[] | null>(null);
  const [orderId, setOrderId] = useState("");
  const [note, setNote] = useState("");
  const [preview, setPreview] = useState<ExcelAiApplyPreview | null>(null);
  const [sent, setSent] = useState<ExcelAiApplyPreview | null>(null);
  const [confirming, setConfirming] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  // One key per proposal being confirmed: a retry after a lost reply returns the same proposal.
  const [key, setKey] = useState(newKey);
  const runId = target?.runId;

  useEffect(() => {
    if (!runId) return;
    let live = true;
    setOrders(null); setOrderId(""); setNote(""); setPreview(null); setSent(null); setError(null); setKey(newKey());
    excelAiActionApi.orders(runId).then((o) => { if (live) setOrders(o); }, (e: unknown) => { if (live) setError(explainExcelAiError(t, e)); });
    return () => { live = false; };
    // t changes identity every render; the dialog depends on the run only.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [runId]);

  const body = target && orderId ? { runId: target.runId, base: target.base, orderId, note: note.trim() || undefined } : null;
  const blocking = preview?.conflicts.some((c) => c.blocking) ?? true;

  async function doPreview() {
    if (!body) return;
    setBusy(true); setError(null); setPreview(null);
    try { setPreview(await excelAiActionApi.preview(body)); }
    catch (e) { setError(explainExcelAiError(t, e)); }
    finally { setBusy(false); }
  }

  async function doSend() {
    if (!body) return;
    setBusy(true); setError(null);
    try { setSent(await excelAiActionApi.propose(body, key)); setConfirming(false); }
    catch (e) { setError(explainExcelAiError(t, e)); setConfirming(false); }
    finally { setBusy(false); }
  }

  const proposal = sent?.proposal;
  const lineCount = preview?.items.length ?? 0;
  const first = preview?.items[0];
  return (
    <Modal open={!!target} onClose={onClose} title={t("excelAi.apply.title")} description={t("excelAi.apply.intro")} className="max-w-2xl" testId="excel-ai-apply"
      footer={proposal ? <Button onClick={onClose}>{t("excelAi.apply.done")}</Button> : (
        <>
          <Button variant="secondary" disabled={!body || busy} onClick={() => void doPreview()} data-testid="excel-ai-apply-preview">{t("excelAi.apply.preview")}</Button>
          <Button iconLeft={<Send size={14} />} disabled={!preview || blocking || busy} onClick={() => setConfirming(true)} data-testid="excel-ai-apply-send">{t("excelAi.apply.send")}</Button>
        </>
      )}>
      {proposal ? (
        <Callout tone="success" testId="excel-ai-apply-sent">
          <p className="flex items-center gap-1.5 font-medium"><CheckCircle2 size={14} aria-hidden />{t("excelAi.apply.sent", { proposed: formatNumber(proposal.proposed), order: proposal.orderNumber })}</p>
          <p className="mt-1">{t("excelAi.apply.sentHint")}</p>
          <Link href="/app/approvals" className="mt-1 inline-block underline underline-offset-4">{t("excelAi.apply.openApprovals")}</Link>
        </Callout>
      ) : (
        <div className="space-y-3">
          {!orders && !error ? <Skeleton className="h-10" /> : (
            <Field label={t("excelAi.apply.order")} hint={orders && orders.length === 0 ? t("excelAi.apply.noOrders") : undefined}>
              {({ id, describedBy }) => (
                <select id={id} aria-describedby={describedBy} value={orderId} disabled={!orders?.length}
                  onChange={(e) => { setOrderId(e.target.value); setPreview(null); setKey(newKey()); }}
                  className="w-full rounded-md border border-border-subtle bg-surface-1 px-3 py-2 text-body" data-testid="excel-ai-apply-order">
                  <option value="">{t("excelAi.apply.chooseOrder")}</option>
                  {(orders ?? []).map((o) => (
                    <option key={o.id} value={o.id}>
                      {t("excelAi.apply.orderOption", { order: o.orderNumber, style: o.style ?? "—", quantity: formatNumber(o.quantity), allocated: formatNumber(o.allocated), due: formatDate(o.dueDate) })}
                    </option>
                  ))}
                </select>
              )}
            </Field>
          )}
          <Field label={t("excelAi.apply.note")}>
            {({ id }) => <Input id={id} value={note} maxLength={500} onChange={(e) => { setNote(e.target.value); setPreview(null); }} placeholder={t("excelAi.apply.notePlaceholder")} />}
          </Field>
          {error && <Callout tone="danger" testId="excel-ai-apply-error">{error}</Callout>}
          {preview && (
            <section className="space-y-2" aria-live="polite" data-testid="excel-ai-apply-result">
              <p className="text-caption text-fg-secondary">
                {t("excelAi.apply.numbers", { order: preview.orderNumber, quantity: formatNumber(preview.orderQuantity), allocated: formatNumber(preview.alreadyAllocated), proposed: formatNumber(preview.proposed) })}
              </p>
              <ItemsTable items={preview.items} testId="excel-ai-apply-items" />
              {preview.conflicts.length > 0 && (
                <Callout tone={blocking ? "danger" : "warning"} testId="excel-ai-apply-conflicts">
                  <ul className="list-disc pl-4">{preview.conflicts.map((c, i) => <li key={i}>{c.blocking ? t("excelAi.apply.blocking") : t("excelAi.apply.check")}: {c.message}</li>)}</ul>
                </Callout>
              )}
              <details className="text-caption text-fg-secondary">
                <summary className="cursor-pointer">{t("excelAi.simulate.assumptions")} · {preview.ruleset}</summary>
                <ul className="mt-1 list-disc pl-5">{preview.assumptions.map((a, i) => <li key={i}>{a}</li>)}</ul>
              </details>
              <p className="text-caption text-fg-tertiary">{t("excelAi.apply.nothingYet")}</p>
            </section>
          )}
        </div>
      )}
      <ConfirmDialog open={confirming} busy={busy} title={t("excelAi.apply.confirmTitle")} confirmLabel={t("excelAi.apply.send")}
        description={preview && first ? t("excelAi.apply.confirm", {
          proposed: formatNumber(preview.proposed), order: preview.orderNumber, lines: lineCount, from: formatDate(first.plannedStart), to: formatDate(first.plannedEnd),
        }) : undefined}
        onCancel={() => setConfirming(false)} onConfirm={() => void doSend()} />
    </Modal>
  );
}

// ── Proposal (as the approver sees it) ──────────────────────────────────────

const PROPOSAL_TONE: Record<ExcelAiProposal["status"], BadgeTone> = { PENDING_APPROVAL: "warning", APPROVED: "success", REJECTED: "danger" };

export function ProposalView({ proposal: p }: { proposal: ExcelAiProposal }) {
  const { t } = useT();
  return (
    <section className="space-y-2" data-testid="excel-ai-proposal">
      <div className="flex flex-wrap items-center gap-2">
        <p className="eyebrow">{t("excelAi.proposal.title")}</p>
        <Badge tone={PROPOSAL_TONE[p.status]}>{t(`excelAi.proposal.status.${p.status}`)}</Badge>
      </div>
      <p className="text-body text-fg-primary">{t("excelAi.proposal.summary", { proposed: formatNumber(p.proposed), order: p.orderNumber, lines: p.items.length })}</p>
      <ItemsTable items={p.items} testId="excel-ai-proposal-items" />
      <dl className="grid grid-cols-[auto_1fr] gap-x-4 gap-y-1 text-caption">
        <dt className="text-fg-tertiary">{t("excelAi.proposal.by")}</dt><dd className="text-fg-secondary">{p.createdByEmail} · {formatDateTime(p.createdAt)}</dd>
        <dt className="text-fg-tertiary">{t("excelAi.proposal.question")}</dt><dd className="text-fg-secondary">{p.question || "—"}</dd>
        {p.note && <><dt className="text-fg-tertiary">{t("excelAi.proposal.note")}</dt><dd className="text-fg-secondary">{p.note}</dd></>}
        <dt className="text-fg-tertiary">{t("excelAi.proposal.rules")}</dt><dd className="text-fg-secondary">{p.ruleset}</dd>
        <dt className="text-fg-tertiary">{t("excelAi.proposal.run")}</dt><dd className="font-mono text-fg-secondary break-all">{p.runId}</dd>
        {p.allocationIds.length > 0 && <><dt className="text-fg-tertiary">{t("excelAi.proposal.created")}</dt><dd className="text-fg-secondary">{t("excelAi.proposal.allocations", { count: p.allocationIds.length })}</dd></>}
      </dl>
      {p.sources.length > 0 && (
        <div className="text-caption text-fg-secondary"><p className="font-medium text-fg-tertiary">{t("excelAi.answer.sources")}</p>
          <ul className="list-disc pl-5">{p.sources.map((s, i) => <li key={i}>{s}</li>)}</ul></div>
      )}
      <details className="text-caption text-fg-secondary">
        <summary className="cursor-pointer">{t("excelAi.simulate.assumptions")}</summary>
        <ul className="mt-1 list-disc pl-5">{p.assumptions.map((a, i) => <li key={i}>{a}</li>)}</ul>
      </details>
      <p className="text-caption text-fg-tertiary">{t("excelAi.proposal.how")}</p>
    </section>
  );
}

// ── Templates ───────────────────────────────────────────────────────────────

export function SaveTemplateDialog({ runId, onClose }: { runId: string | null; onClose: () => void }) {
  const { t } = useT();
  const toast = useToast();
  const [name, setName] = useState("");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  useEffect(() => { if (runId) { setName(""); setError(null); } }, [runId]);
  async function save() {
    if (!runId || !name.trim()) return;
    setBusy(true); setError(null);
    try {
      await excelAiActionApi.saveTemplate(runId, name.trim());
      toast.push({ tone: "success", title: t("excelAi.templates.saved", { name: name.trim() }) });
      onClose();
    } catch (e) { setError(explainExcelAiError(t, e)); }
    finally { setBusy(false); }
  }
  return (
    <Modal open={!!runId} onClose={onClose} title={t("excelAi.templates.saveTitle")} description={t("excelAi.templates.saveIntro")} testId="excel-ai-save-template"
      footer={<Button disabled={busy || !name.trim()} onClick={() => void save()} data-testid="excel-ai-save-template-confirm">{t("excelAi.templates.save")}</Button>}>
      <Field label={t("excelAi.templates.name")}>
        {({ id }) => <Input id={id} value={name} maxLength={80} autoFocus onChange={(e) => setName(e.target.value)} data-testid="excel-ai-template-name"
          onKeyDown={(e) => { if (e.key === "Enter") void save(); }} />}
      </Field>
      {error && <div className="mt-2"><Callout tone="danger">{error}</Callout></div>}
    </Modal>
  );
}

export function TemplatesDialog({ open, factoryId, onClose, onOpenSession }: { open: boolean; factoryId: string; onClose: () => void; onOpenSession: (id: string) => void }) {
  const { t } = useT();
  const toast = useToast();
  const [list, setList] = useState<ExcelAiTemplate[] | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState<string | null>(null);
  const [renaming, setRenaming] = useState<{ id: string; name: string } | null>(null);
  const [deleting, setDeleting] = useState<ExcelAiTemplate | null>(null);

  async function load() {
    try { setList(await excelAiActionApi.templates(factoryId)); setError(null); }
    catch (e) { setError(explainExcelAiError(t, e)); }
  }
  useEffect(() => { if (open) { setList(null); void load(); } }, [open, factoryId]); // eslint-disable-line react-hooks/exhaustive-deps

  async function act(id: string, work: () => Promise<void>) {
    setBusy(id);
    try { await work(); }
    catch (e) { toast.push({ tone: "error", title: explainExcelAiError(t, e) }); }
    finally { setBusy(null); }
  }

  return (
    <Modal open={open} onClose={onClose} title={t("excelAi.templates.title")} description={t("excelAi.templates.intro")} className="max-w-2xl" testId="excel-ai-templates">
      <Callout tone="info">{t("excelAi.templates.noSchedule")}</Callout>
      <div className="mt-3">
        {error ? <Callout tone="danger">{error}</Callout>
          : !list ? <Skeleton className="h-24" />
          : list.length === 0 ? <p className="text-caption text-fg-tertiary">{t("excelAi.templates.none")}</p>
          : (
            <ul className="divide-y divide-border-subtle" data-testid="excel-ai-template-list">
              {list.map((x) => (
                <li key={x.id} className="space-y-1 py-2 text-caption">
                  {renaming?.id === x.id ? (
                    <div className="flex gap-2">
                      <Input value={renaming.name} maxLength={80} aria-label={t("excelAi.context.rename")} onChange={(e) => setRenaming({ id: x.id, name: e.target.value })} />
                      <Button size="sm" disabled={!renaming.name.trim() || busy === x.id}
                        onClick={() => void act(x.id, async () => { await excelAiActionApi.renameTemplate(x.id, renaming.name.trim()); setRenaming(null); await load(); })}>
                        {t("excelAi.context.rename")}
                      </Button>
                    </div>
                  ) : <p className="font-medium text-fg-primary">{x.name}</p>}
                  <p className="text-fg-secondary">{x.question}</p>
                  <p className="text-fg-tertiary">
                    {t("excelAi.templates.meta", { tools: x.tools.length, saved: formatDate(x.baseDate) })}
                    {x.lastRunAt ? ` · ${t("excelAi.templates.lastRun", { time: formatDateTime(x.lastRunAt) })}` : ""}
                  </p>
                  <div className="flex flex-wrap gap-2">
                    <Button size="sm" iconLeft={<Play size={14} />} disabled={busy === x.id} data-testid="excel-ai-template-run"
                      onClick={() => void act(x.id, async () => {
                        const r = await excelAiActionApi.runTemplate(x.id);
                        toast.push({ tone: r.failed > 0 ? "error" : "success", title: t(r.failed > 0 ? "excelAi.templates.ranWithErrors" : "excelAi.templates.ran", { name: x.name, failed: r.failed }) });
                        onOpenSession(r.sessionId);
                        onClose();
                      })}>
                      {t("excelAi.templates.run")}
                    </Button>
                    <Button size="sm" variant="ghost" disabled={busy === x.id} onClick={() => setRenaming({ id: x.id, name: x.name })}>{t("excelAi.context.rename")}</Button>
                    <Button size="sm" variant="ghost" disabled={busy === x.id} onClick={() => setDeleting(x)}>{t("excelAi.context.delete")}</Button>
                  </div>
                </li>
              ))}
            </ul>
          )}
      </div>
      <ConfirmDialog open={!!deleting} tone="danger" title={t("excelAi.context.delete")} confirmLabel={t("excelAi.context.delete")}
        description={deleting ? t("excelAi.templates.deleteConfirm", { name: deleting.name }) : undefined} onCancel={() => setDeleting(null)}
        onConfirm={() => deleting && void act(deleting.id, async () => { await excelAiActionApi.deleteTemplate(deleting.id); setDeleting(null); await load(); })} />
    </Modal>
  );
}

// ── Analysis rules (administrators) ─────────────────────────────────────────

const PARAMS = ["maxUtilizationPct", "overtimeEfficiencyPct", "changeoverLossPct", "minBatch", "atRiskMarginPct", "dhuThresholdPct", "reconcileTolerancePct"] as const;
type Param = (typeof PARAMS)[number];
const VERSION_TONE: Record<string, BadgeTone> = { PENDING_APPROVAL: "warning", ACTIVE: "success", RETIRED: "neutral", REJECTED: "danger" };

function paramText(t: T, params: Record<string, unknown>): string {
  const parts = PARAMS.filter((k) => typeof params[k] === "number").map((k) => `${t(`excelAi.ruleset.${k}`)}: ${formatNumber(params[k] as number)}`);
  return parts.length ? parts.join(" · ") : t("excelAi.rulesets.noChange");
}

export function RulesetsDialog({ open, factoryId, onClose }: { open: boolean; factoryId: string; onClose: () => void }) {
  const { t } = useT();
  const toast = useToast();
  const [data, setData] = useState<ExcelAiRulesetList | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [form, setForm] = useState<Record<Param, string>>({} as Record<Param, string>);
  const [note, setNote] = useState("");
  const [rejectNote, setRejectNote] = useState("");
  const [busy, setBusy] = useState(false);

  async function load() {
    try {
      const d = await excelAiActionApi.rulesets(factoryId);
      setData(d); setError(null);
      const a = d.active as unknown as Record<string, number | undefined>;
      setForm(Object.fromEntries(PARAMS.map((k) => [k, a[k] === undefined ? "" : String(a[k])])) as Record<Param, string>);
    } catch (e) { setError(explainExcelAiError(t, e)); }
  }
  useEffect(() => { if (open) { setData(null); setNote(""); setRejectNote(""); void load(); } }, [open, factoryId]); // eslint-disable-line react-hooks/exhaustive-deps

  const pending = useMemo(() => data?.versions.find((v) => v.status === "PENDING_APPROVAL") ?? null, [data]);

  async function run(work: () => Promise<unknown>, done: string) {
    setBusy(true);
    try { await work(); toast.push({ tone: "success", title: done }); await load(); }
    catch (e) { toast.push({ tone: "error", title: explainExcelAiError(t, e) }); }
    finally { setBusy(false); }
  }

  function propose() {
    const params: Record<string, number> = {};
    for (const k of PARAMS) { const v = form[k]?.trim(); if (v) params[k] = Number(v); }
    void run(async () => { await excelAiActionApi.proposeRuleset(factoryId, params, note.trim()); setNote(""); }, t("excelAi.rulesets.proposed"));
  }

  return (
    <Modal open={open} onClose={onClose} title={t("excelAi.rulesets.title")} description={t("excelAi.rulesets.intro")} className="max-w-3xl" testId="excel-ai-rulesets">
      {error ? <Callout tone="danger">{error}</Callout> : !data ? <Skeleton className="h-40" /> : (
        <div className="space-y-4">
          <p className="text-caption text-fg-secondary" data-testid="excel-ai-rulesets-active">
            {t("excelAi.rulesets.active", { label: data.active.version !== undefined ? t("excelAi.answer.rulesVersion", { version: data.active.version }) : t("excelAi.answer.rulesDefault") })}
          </p>

          {pending && (
            <section className="rounded-md border border-border-subtle p-3 text-caption" data-testid="excel-ai-rulesets-pending">
              <p className="font-medium text-fg-primary">{t("excelAi.rulesets.pending", { version: pending.version, by: pending.createdByEmail })}</p>
              <p className="mt-1 text-fg-secondary">{paramText(t, pending.params)}</p>
              {pending.changeNote && <p className="mt-1 text-fg-tertiary">“{pending.changeNote}”</p>}
              <div className="mt-2 flex flex-wrap items-end gap-2">
                <Button size="sm" disabled={busy || pending.isMine} title={pending.isMine ? t("excelAi.rulesets.ownChange") : undefined}
                  onClick={() => void run(() => excelAiActionApi.decideRuleset(pending.id, true), t("excelAi.rulesets.approved"))} data-testid="excel-ai-rulesets-approve">
                  {t("excelAi.rulesets.approve")}
                </Button>
                <Input value={rejectNote} onChange={(e) => setRejectNote(e.target.value)} placeholder={t("excelAi.rulesets.rejectReason")} aria-label={t("excelAi.rulesets.rejectReason")} className="max-w-xs" />
                <Button size="sm" variant="secondary" disabled={busy || !rejectNote.trim()}
                  onClick={() => void run(() => excelAiActionApi.decideRuleset(pending.id, false, rejectNote), t("excelAi.rulesets.rejected"))}>
                  {pending.isMine ? t("excelAi.rulesets.withdraw") : t("excelAi.rulesets.reject")}
                </Button>
              </div>
              {pending.isMine && <p className="mt-1 text-fg-tertiary">{t("excelAi.rulesets.ownChange")}</p>}
            </section>
          )}

          <section className="space-y-2">
            <p className="text-body font-medium text-fg-primary">{t("excelAi.rulesets.proposeTitle")}</p>
            <div className="grid gap-3 sm:grid-cols-2">
              {PARAMS.map((k) => (
                <Field key={k} label={t(`excelAi.ruleset.${k}`)} hint={k === "overtimeEfficiencyPct" ? t("excelAi.rulesets.overtimeHint") : undefined}>
                  {({ id, describedBy }) => <Input id={id} type="number" inputMode="decimal" step="any" aria-describedby={describedBy} value={form[k] ?? ""}
                    disabled={!!pending} onChange={(e) => setForm((f) => ({ ...f, [k]: e.target.value }))} data-testid={`excel-ai-rule-${k}`} />}
                </Field>
              ))}
            </div>
            <Field label={t("excelAi.rulesets.why")}>
              {({ id }) => <Input id={id} value={note} maxLength={500} disabled={!!pending} onChange={(e) => setNote(e.target.value)} data-testid="excel-ai-rule-note" />}
            </Field>
            <Button disabled={busy || !!pending || !note.trim()} onClick={propose} data-testid="excel-ai-rulesets-propose">{t("excelAi.rulesets.propose")}</Button>
            {pending && <p className="text-caption text-fg-tertiary">{t("excelAi.rulesets.onePending")}</p>}
          </section>

          <section>
            <p className="text-body font-medium text-fg-primary">{t("excelAi.rulesets.history")}</p>
            <ul className="mt-1 divide-y divide-border-subtle text-caption" data-testid="excel-ai-rulesets-versions">
              {data.versions.length === 0 ? <li className="py-2 text-fg-tertiary">{t("excelAi.rulesets.noVersions")}</li> : data.versions.map((v) => (
                <li key={v.id} className="py-2">
                  <div className="flex flex-wrap items-center gap-2">
                    <span className="font-medium text-fg-primary">v{v.version}</span>
                    <Badge tone={VERSION_TONE[v.status] ?? "neutral"}>{t(`excelAi.rulesets.status.${v.status}`)}</Badge>
                    <span className="text-fg-tertiary">{v.createdByEmail} · {formatDateTime(v.createdAt)}{v.approvedByEmail ? ` · ${t("excelAi.rulesets.decidedBy", { by: v.approvedByEmail })}` : ""}</span>
                  </div>
                  <p className="mt-0.5 text-fg-secondary">{paramText(t, v.params)}</p>
                  {v.changeNote && <p className="text-fg-tertiary">“{v.changeNote}”</p>}
                </li>
              ))}
            </ul>
          </section>
        </div>
      )}
    </Modal>
  );
}

// ── Usage and quality (administrators) ──────────────────────────────────────

export function MetricsDialog({ open, factoryId, onClose }: { open: boolean; factoryId: string; onClose: () => void }) {
  const { t } = useT();
  const [days, setDays] = useState(7);
  const [m, setM] = useState<ExcelAiMetrics | null>(null);
  const [error, setError] = useState<string | null>(null);
  useEffect(() => {
    if (!open) return;
    let live = true;
    setM(null); setError(null);
    excelAiInsightApi.metrics(factoryId, days).then((x) => { if (live) setM(x); }, (e: unknown) => { if (live) setError(explainExcelAiError(t, e)); });
    return () => { live = false; };
    // t changes identity every render.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [open, factoryId, days]);

  const pct = (v: number) => `${formatNumber(Math.round(v * 1000) / 10)}%`;
  const ms = (v?: number) => (v === undefined ? "—" : t("excelAi.metrics.seconds", { s: formatNumber(Math.round(v / 100) / 10) }));
  const stat = (label: string, value: string, testId?: string) => (
    <div className="rounded-md border border-border-subtle p-2" data-testid={testId}>
      <p className="text-caption text-fg-tertiary">{label}</p>
      <p className="text-body font-medium tabular-nums text-fg-primary">{value}</p>
    </div>
  );
  return (
    <Modal open={open} onClose={onClose} title={t("excelAi.metrics.title")} description={t("excelAi.metrics.intro")} className="max-w-3xl" testId="excel-ai-metrics">
      <div className="mb-3 flex items-center gap-2 text-caption">
        <label htmlFor="excel-ai-metrics-days" className="text-fg-secondary">{t("excelAi.metrics.period")}</label>
        <select id="excel-ai-metrics-days" value={days} onChange={(e) => setDays(Number(e.target.value))} className="rounded-md border border-border-subtle bg-surface-1 px-2 py-1">
          {[1, 7, 30, 90].map((d) => <option key={d} value={d}>{t("excelAi.metrics.days", { days: d })}</option>)}
        </select>
      </div>
      {error ? <Callout tone="danger">{error}</Callout> : !m ? <Skeleton className="h-48" /> : (
        <div className="space-y-4">
          {m.alerts.length > 0 && (
            <Callout tone="warning" testId="excel-ai-metrics-alerts">
              <ul className="list-disc pl-4">{m.alerts.map((a) => <li key={a.code}>{t(`excelAi.metrics.alert.${a.code}`, { rate: pct(a.rate), threshold: pct(a.threshold), count: a.count, of: a.of })}</li>)}</ul>
            </Callout>
          )}
          <section>
            <p className="mb-1 text-body font-medium text-fg-primary">{t("excelAi.metrics.questions")}</p>
            <div className="grid grid-cols-2 gap-2 sm:grid-cols-4">
              {stat(t("excelAi.metrics.runs"), formatNumber(m.runs.total), "excel-ai-metrics-runs")}
              {stat(t("excelAi.metrics.succeeded"), formatNumber(m.runs.succeeded))}
              {stat(t("excelAi.metrics.failed"), formatNumber(m.runs.failed))}
              {stat(t("excelAi.metrics.open"), formatNumber(m.runs.open + m.queueDepth))}
              {stat(t("excelAi.metrics.p50"), ms(m.runs.p50Ms))}
              {stat(t("excelAi.metrics.p95"), ms(m.runs.p95Ms))}
              {stat(t("excelAi.metrics.steps"), formatNumber(m.runs.stepsPerRun))}
              {stat(t("excelAi.metrics.tokens"), formatNumber(m.runs.inputTokens + m.runs.outputTokens))}
            </div>
            {Object.keys(m.runs.failedBy).length > 0 && (
              <p className="mt-1 text-caption text-fg-tertiary">{t("excelAi.metrics.failedBy")}: {Object.entries(m.runs.failedBy).map(([k, v]) => `${k} ${v}`).join(" · ")}</p>
            )}
          </section>
          <section>
            <p className="mb-1 text-body font-medium text-fg-primary">{t("excelAi.metrics.dataAndFiles")}</p>
            <div className="grid grid-cols-2 gap-2 sm:grid-cols-4">
              {stat(t("excelAi.metrics.toolCalls"), formatNumber(m.tools.calls))}
              {stat(t("excelAi.metrics.toolErrors"), `${formatNumber(m.tools.errors)} / ${formatNumber(m.tools.denied)}`)}
              {stat(t("excelAi.metrics.uploads"), formatNumber(m.uploads.total))}
              {stat(t("excelAi.metrics.uploadsRefused"), `${formatNumber(m.uploads.rejected)} (${formatNumber(m.uploads.parseFailed)})`)}
            </div>
          </section>
          <section>
            <p className="mb-1 text-body font-medium text-fg-primary">{t("excelAi.metrics.trust")}</p>
            <div className="grid grid-cols-2 gap-2 sm:grid-cols-4">
              {stat(t("excelAi.metrics.feedback"), `👍 ${formatNumber(m.feedback.up)} · 👎 ${formatNumber(m.feedback.down)}`, "excel-ai-metrics-feedback")}
              {stat(t("excelAi.metrics.proposals"), t("excelAi.metrics.proposalsValue", { sent: m.proposals.sent, approved: m.proposals.approved, rejected: m.proposals.rejected }))}
              {stat(t("excelAi.metrics.rejectionRate"), m.proposals.rejectionRate === undefined ? "—" : pct(m.proposals.rejectionRate))}
              {stat(t("excelAi.metrics.exports"), formatNumber(m.exports))}
            </div>
          </section>
          <p className="text-caption text-fg-tertiary">
            {m.modelPaused ? t("excelAi.metrics.paused", { until: formatDateTime(m.modelPausedUntil ?? m.to) }) : t("excelAi.metrics.modelOk")} · {t("excelAi.metrics.window", { from: formatDateTime(m.from), to: formatDateTime(m.to) })}
          </p>
        </div>
      )}
    </Modal>
  );
}
