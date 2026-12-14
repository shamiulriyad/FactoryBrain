"use client";

// The QC Defect Agent of one company: the AI that checks garments from the
// live camera (Inspect a garment). Its card shows the last 7 days, and
// "Replay latest check" plays the company's latest real AI inspection step
// by step — the photo, the garment the AI named, the defects it boxed, who
// was alerted and what the inspector decided — then why it helps. A replay
// reads stored records only: nothing is saved and no AI call is made.

import { useEffect, useState, type ReactNode } from "react";
import Link from "next/link";
import { useRouter } from "next/navigation";
import { motion, useReducedMotion } from "framer-motion";
import { ArrowUpRight, Bell, Camera, Check, ClipboardCheck, Gauge, Loader2, Play, ScanSearch, Shirt, Sparkles } from "lucide-react";
import { Modal } from "@/components/ui/Modal";
import { Button } from "@/components/ui/Button";
import { Badge } from "@/components/ui/Badge";
import { Callout } from "@/components/ui/Callout";
import { AgentAvatar } from "@/components/agents/AgentAvatar";
import { StepRow } from "@/components/agents/RunStory";
import { InspectionImage, overlaysFor } from "@/components/qc/InspectionImage";
import { useResource } from "@/lib/useResource";
import { apiJson, errorMessage } from "@/lib/api";
import { ago } from "@/lib/agents";
import { cn } from "@/lib/cn";
import { AUTO_PRODUCT, OUTCOME_LABEL, OUTCOME_TONE, SEVERITY_TONE, STAGE_LABEL, findingLabel, formatConfidence } from "@/lib/qcInspection";
import { companyInspectionsPath, companySummaryPath, fetchInspectionAlerts, fetchInspectionImage } from "@/services/qc.api";
import type { QcAlertList, QcInspectionDetail, QcInspectionListItem, QcInspectionPage, QcSeverity, QcSummary } from "@/services/contracts";

export const QC_AGENT_ID = "qc-defect-agent";

const ANALYSED = new Set(["completed", "reviewed"]);

/** Replay candidates in order: analysed checks that found something (newest first), then the other analysed ones. */
function replayCandidates(items: QcInspectionListItem[]): QcInspectionListItem[] {
  const analysed = items.filter((i) => ANALYSED.has(i.status));
  return [...analysed.filter((i) => i.predictionCount > 0), ...analysed.filter((i) => i.predictionCount === 0)];
}

/** How many checks to try before giving up on finding one whose photo is still stored. */
const MAX_PHOTO_TRIES = 8;

/**
 * The check a replay shows: the first candidate whose photo still opens, so a
 * check whose photo was lost (saved before photos moved to lasting storage)
 * is skipped instead of replayed with a broken picture. undefined while checking.
 */
function useReplayPick(items: QcInspectionListItem[] | undefined): QcInspectionListItem | null | undefined {
  const [pick, setPick] = useState<QcInspectionListItem | null | undefined>(undefined);
  const ids = items ? replayCandidates(items).slice(0, MAX_PHOTO_TRIES).map((i) => i.id).join(",") : null;
  useEffect(() => {
    if (ids === null || !items) return;
    const candidates = replayCandidates(items).slice(0, MAX_PHOTO_TRIES);
    const ctrl = new AbortController();
    setPick(undefined);
    (async () => {
      for (const c of candidates) {
        try {
          URL.revokeObjectURL(await fetchInspectionImage(`/api/qc/inspections/${c.id}/image`, ctrl.signal));
          if (!ctrl.signal.aborted) setPick(c);
          return;
        } catch {
          if (ctrl.signal.aborted) return;
        }
      }
      if (!ctrl.signal.aborted) setPick(null);
    })();
    return () => ctrl.abort();
    // eslint-disable-next-line react-hooks/exhaustive-deps -- re-run only when the candidate ids change
  }, [ids]);
  return pick;
}

export function QcAgentCard({ factoryId, factoryName, onReplay }: { factoryId: string; factoryName: string; onReplay: (inspectionId: string) => void }) {
  const list = useResource<QcInspectionPage>(companyInspectionsPath(factoryId));
  const summary = useResource<QcSummary>(companySummaryPath(factoryId));
  const items = list.data?.items ?? [];
  const latest = items[0];
  const replay = useReplayPick(list.data?.items);
  const analysedCount = replayCandidates(items).length;
  const router = useRouter();
  // Nothing to replay (no check yet, or no stored photo): offer the camera instead of a dead button.
  const noPhoto = list.data !== undefined && replay === null;
  // What the AI found in the last 7 days (reviewed or not), from the latest checks.
  const weekAgo = Date.now() - 7 * 86_400_000;
  const found = items.filter((i) => new Date(i.createdAt).getTime() >= weekAgo).reduce((n, i) => n + i.predictionCount, 0);
  return (
    <li className="surface p-4 md:p-5 flex flex-col gap-4" data-testid="agent-card" data-agent-id={QC_AGENT_ID}>
      <div className="flex items-start gap-3">
        <AgentAvatar agentId={QC_AGENT_ID} size={40} />
        <div className="min-w-0 flex-1">
          <div className="flex flex-wrap items-center gap-2">
            <h3 className="text-[15px] leading-[22px] font-semibold text-fg-primary">QC Defect Agent</h3>
            <Badge tone="success" dot>live camera</Badge>
          </div>
          <p className="mt-1 text-body text-fg-secondary">
            Looks at every garment the QC camera sees, names it, boxes the defects, and alerts the QC officer and the line&apos;s supervisor at once when one is major or critical.
          </p>
        </div>
      </div>
      <dl className="grid grid-cols-3 gap-2 text-caption">
        <div className="surface-2 px-2.5 py-2"><dt className="text-fg-tertiary">Checks (7 d)</dt><dd className="mt-0.5 text-fg-primary font-medium tabular-nums">{summary.data ? summary.data.totals.inspections : "—"}</dd></div>
        <div className="surface-2 px-2.5 py-2"><dt className="text-fg-tertiary">Defects found</dt><dd className="mt-0.5 text-fg-primary font-medium tabular-nums">{list.data ? found : "—"}</dd></div>
        <div className="surface-2 px-2.5 py-2"><dt className="text-fg-tertiary">Last check</dt><dd className="mt-0.5 text-fg-primary font-medium">{list.data ? ago(latest?.createdAt) : "—"}</dd></div>
      </dl>
      <div>
        <p className="eyebrow mb-1.5">Reads</p>
        <div className="flex flex-wrap gap-1.5"><span className="badge">camera photos</span><span className="badge">defect types</span><span className="badge">lines</span></div>
      </div>
      <div className="mt-auto flex items-center justify-between gap-2 pt-3 border-t border-border-subtle">
        <Link href="/app/vision" className="text-caption text-accent hover:underline inline-flex items-center gap-1" data-testid="qc-agent-open">
          Open the camera <ArrowUpRight size={12} />
        </Link>
        {noPhoto ? (
          <Button variant="primary" size="sm" onClick={() => router.push("/app/vision")} data-testid="qc-agent-take-photo"
            title={`Check a garment with the camera for ${factoryName}`}>
            <Camera size={13} /> Take a photo
          </Button>
        ) : (
          <Button variant="primary" size="sm" disabled={!replay} onClick={() => replay && onReplay(replay.id)} data-testid="qc-agent-replay"
            title={replay ? `Replays ${replay.reference}` : "Finding the latest check with a photo…"}>
            {list.data && replay === undefined && analysedCount > 0 ? <Loader2 size={13} className="animate-spin" /> : <Play size={13} />} Replay latest check
          </Button>
        )}
      </div>
      {noPhoto && (
        <p className="text-caption text-fg-tertiary -mt-2" data-testid="qc-agent-no-photo">
          {analysedCount === 0
            ? <>No AI check yet for {factoryName}. Take a photo to run the first one, then replay it here.</>
            : <>No saved photo to replay. Take a photo of a garment; once the AI has checked it you can replay it here.</>}
        </p>
      )}
    </li>
  );
}

type Step = { key: string; icon: ReactNode; title: string };
const STEPS: Step[] = [
  { key: "photo", icon: <Camera size={15} />, title: "A camera picture arrives" },
  { key: "garment", icon: <Shirt size={15} />, title: "The AI names the garment" },
  { key: "defects", icon: <ScanSearch size={15} />, title: "It finds and boxes the defects" },
  { key: "severity", icon: <Gauge size={15} />, title: "Severity decides who must know" },
  { key: "alert", icon: <Bell size={15} />, title: "The right people are alerted" },
  { key: "decision", icon: <ClipboardCheck size={15} />, title: "A person decides" },
  { key: "value", icon: <Sparkles size={15} />, title: "Why this helps" }
];
const PACE = [1800, 1400, 2600, 1500, 1600, 1400];
/** When the defect alert went live; older checks were never alerted. */
const ALERTS_SINCE = Date.parse("2026-12-12T23:17:47Z");
const RANK: Record<QcSeverity, number> = { minor: 0, major: 1, critical: 2 };

export function QcReplay({ inspectionId, factoryName, onClose }: { inspectionId: string | null; factoryName: string; onClose: () => void }) {
  const reduce = useReducedMotion() ?? false;
  const [data, setData] = useState<{ id: string; detail: QcInspectionDetail; alerts: QcAlertList | null } | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [active, setActive] = useState(0);
  const [boxes, setBoxes] = useState(0);
  const [loadedFor, setLoadedFor] = useState<string | null>(null);

  if (inspectionId && loadedFor !== inspectionId) {
    setLoadedFor(inspectionId);
    setData(null); setError(null); setActive(0); setBoxes(0);
  }

  useEffect(() => {
    if (!inspectionId) return;
    const ctrl = new AbortController();
    Promise.all([
      apiJson<QcInspectionDetail>(`/api/qc/inspections/${encodeURIComponent(inspectionId)}`, { signal: ctrl.signal }),
      fetchInspectionAlerts(inspectionId, ctrl.signal).catch(() => null)
    ]).then(([detail, alerts]) => setData({ id: inspectionId, detail, alerts }), (e) => { if (!ctrl.signal.aborted) setError(errorMessage(e)); });
    return () => ctrl.abort();
  }, [inspectionId]);

  const ready = !!data && data.id === inspectionId;
  useEffect(() => {
    if (!ready || active >= STEPS.length - 1) return;
    const t = setTimeout(() => setActive((a) => a + 1), reduce ? 120 : PACE[active] ?? 1200);
    return () => clearTimeout(t);
  }, [ready, active, reduce]);

  const model = data?.detail.findings.filter((f) => f.source === "model") ?? [];
  const overlays = overlaysFor(model);
  // Boxes appear one by one once the defect step is reached.
  useEffect(() => {
    if (active < 2 || boxes >= overlays.length) return;
    const t = setTimeout(() => setBoxes((b) => b + 1), reduce ? 0 : 450);
    return () => clearTimeout(t);
  }, [active, boxes, overlays.length, reduce]);

  if (!inspectionId) return null;
  const d = data?.detail;
  const done = ready && active >= STEPS.length - 1;
  const visible = ready ? STEPS.slice(0, active + 1) : [];
  const worst = model.reduce<QcSeverity | null>((w, f) => (w === null || RANK[f.severity] > RANK[w] ? f.severity : w), null);
  const alerting = worst === "major" || worst === "critical";
  const sent = data?.alerts?.sent ?? [];

  return (
    <Modal
      open
      onClose={onClose}
      className="sm:max-w-4xl"
      testId="qc-replay"
      title={<span className="inline-flex items-center gap-2.5"><AgentAvatar agentId={QC_AGENT_ID} size={28} />QC Defect Agent · {factoryName}</span>}
      description={error ? "The inspection could not be loaded." : !d ? "Loading the latest check…" : `Replaying ${d.reference} from ${new Date(d.createdAt).toLocaleString("en-GB")} — real records, nothing new is saved.`}
      footer={
        <div className="flex w-full items-center justify-between gap-3">
          {d ? <Link href={`/app/qc/${d.id}`} className="text-caption text-accent hover:underline">Open this inspection</Link> : <span />}
          <Button variant={done ? "primary" : "secondary"} size="sm" onClick={onClose} data-autofocus data-testid="qc-replay-close">{done ? "Done" : "Close"}</Button>
        </div>
      }
    >
      {error && <Callout tone="danger">{error}</Callout>}
      {!d && !error && <p className="text-caption text-fg-tertiary inline-flex items-center gap-1.5"><Loader2 size={12} className="animate-spin" /> Loading…</p>}
      {d && (
        <>
          <div className="h-1 w-full rounded-full bg-surface-2 overflow-hidden mb-5" aria-hidden>
            <motion.div className="h-full rounded-full bg-accent" initial={false} animate={{ width: `${Math.round((active / (STEPS.length - 1)) * 100)}%` }} transition={{ duration: reduce ? 0 : 0.5 }} />
          </div>
          <div className="grid gap-5 md:grid-cols-[minmax(0,5fr)_minmax(0,7fr)]">
          <div className="md:sticky md:top-0 self-start" data-testid="qc-replay-image">
            <InspectionImage url={d.image.url} alt={`Inspection ${d.reference}`} width={d.image.width} height={d.image.height}
              overlays={active >= 2 ? overlays.slice(0, boxes) : []} />
            <p className="mt-1.5 text-[11px] text-fg-tertiary">{d.reference}{active >= 2 && overlays.length > 0 ? ` · ${Math.min(boxes, overlays.length)} of ${overlays.length} defect boxes` : ""}</p>
          </div>
          <ReplaySteps steps={visible} active={active} reduce={reduce}>
            {(key) => {
              switch (key) {
                case "photo":
                  return (
                    <>
                      <p>
                        From the {d.image.originalFileName?.startsWith("live-") ? "live camera" : "upload"} at the {STAGE_LABEL[d.stage].toLowerCase()} stage
                        {d.lineId ? <> on <span className="font-medium text-fg-primary">{d.lineId}</span></> : ""}, sent by {d.createdByEmail.split("@")[0]}.
                      </p>
                    </>
                  );
                case "garment":
                  return (
                    <p>
                      {d.productType && d.productType !== AUTO_PRODUCT
                        ? <>It is a <span className="font-medium text-fg-primary">{d.productType}</span>. Nobody had to type it — on the live camera the AI names the garment itself.</>
                        : <>The AI could not name this garment, so it was checked as a general garment.</>}
                      {d.analysis.model && <span className="text-fg-tertiary"> ({d.analysis.model})</span>}
                    </p>
                  );
                case "defects":
                  return model.length === 0 ? (
                    <p>No defect found — the piece looks good.</p>
                  ) : (
                    <>
                      <p>{model.length} defect{model.length === 1 ? "" : "s"} found{d.analysis.inferenceMs ? ` in ${(d.analysis.inferenceMs / 1000).toFixed(1)} s` : ""}{overlays.length > 0 ? ", each boxed on the photo" : ""}:</p>
                      <ul className="surface-2 divide-y divide-border-subtle" data-testid="qc-replay-defects">
                        {model.slice(0, 6).map((f, i) => (
                          <motion.li key={f.id} initial={reduce ? false : { opacity: 0, x: -8 }} animate={{ opacity: 1, x: 0 }} transition={{ delay: reduce ? 0 : i * 0.3 }}
                            className="px-2.5 py-1.5 flex flex-wrap items-center gap-2">
                            <Badge tone={SEVERITY_TONE[f.severity]}>{f.severity}</Badge>
                            <span className="font-medium text-fg-primary">{findingLabel(f)}</span>
                            <span className="text-fg-tertiary">{formatConfidence(f.confidence)} sure</span>
                            {f.recommendedAction && <span className="basis-full text-fg-secondary">→ {f.recommendedAction}</span>}
                          </motion.li>
                        ))}
                        {model.length > 6 && <li className="px-2.5 py-1.5 text-fg-tertiary">and {model.length - 6} more</li>}
                      </ul>
                    </>
                  );
                case "severity":
                  return alerting
                    ? <p>The worst is <Badge tone={SEVERITY_TONE[worst!]}>{worst}</Badge>, so it cannot wait for the end of the shift: people are told now.</p>
                    : <p>{worst ? <>Only <Badge tone="neutral">minor</Badge> defects, so</> : "Nothing found, so"} no alert is needed — it waits for the normal review.</p>;
                case "alert":
                  return sent.length > 0 ? (
                    <ul className="space-y-1.5" data-testid="qc-replay-alerted">
                      {sent.map((r, i) => (
                        <motion.li key={`${r.name}-${i}`} initial={reduce ? false : { opacity: 0, y: 6 }} animate={{ opacity: 1, y: 0 }} transition={{ delay: reduce ? 0 : i * 0.25 }}
                          className="surface-2 px-2.5 py-1.5 flex flex-wrap items-center gap-2">
                          <Bell size={12} className="text-accent" aria-hidden />
                          <span className="font-medium text-fg-primary">{r.name}</span>
                          <span className="text-fg-tertiary">{r.role}</span>
                          <span className="ml-auto text-fg-tertiary">{new Date(r.sentAt).toLocaleTimeString("en-GB")} · {r.read ? "opened" : "not opened yet"}</span>
                        </motion.li>
                      ))}
                    </ul>
                  ) : alerting ? (
                    <p>
                      No one was alerted for this check:{" "}
                      {new Date(d.createdAt).getTime() < ALERTS_SINCE ? "it ran before the defect alerts were switched on (13 Dec 2026)." : "the company has no active QC officer (or supervisor for this line) to tell."}
                    </p>
                  ) : (
                    <p>Nobody needed to be disturbed.</p>
                  );
                case "decision":
                  return d.review ? (
                    <p>
                      {d.review.reviewedByEmail?.split("@")[0] ?? "The inspector"} checked it and decided{" "}
                      <Badge tone={OUTCOME_TONE[d.review.outcome]}>{OUTCOME_LABEL[d.review.outcome]}</Badge>. The AI only suggests; a person always decides.
                    </p>
                  ) : (
                    <p>Waiting for the QC officer to choose Pass, Rework or Reject. The AI only suggests; a person always decides. <Link className="text-accent hover:underline" href={`/app/qc/${d.id}`}>Review it now</Link></p>
                  );
                case "value":
                  return (
                    <motion.div initial={reduce ? false : { opacity: 0, scale: 0.98 }} animate={{ opacity: 1, scale: 1 }} transition={{ duration: 0.4 }}
                      className="rounded-[var(--radius-card)] border border-[var(--accent)] p-3.5 space-y-2" data-testid="qc-replay-value">
                      <p className="text-body text-fg-primary">Every garment is checked the same careful way without stopping the line, and a big defect reaches the right people in seconds — before more pieces are made with the same fault.</p>
                      <ul className="space-y-1">
                        {[
                          `Checked ${d.analysis.inferenceMs ? `in ${(d.analysis.inferenceMs / 1000).toFixed(1)} s` : "automatically"}, with the garment named and each defect boxed — nobody typed anything.`,
                          alerting ? `${sent.length > 0 ? `${sent.length} ${sent.length === 1 ? "person was" : "people were"}` : "The QC officer and the line's supervisor are"} told at once, not at the end of the shift.` : "Minor or no defects don't disturb anyone.",
                          "The AI only suggests; the QC officer's Pass / Rework / Reject is what counts.",
                          "Every check feeds the quality report: defects per line and type, DHU and reject rate."
                        ].map((p, i) => (
                          <motion.li key={p} initial={reduce ? false : { opacity: 0, x: -6 }} animate={{ opacity: 1, x: 0 }} transition={{ delay: reduce ? 0 : 0.2 + i * 0.15 }} className="flex gap-2">
                            <Check size={13} className="mt-0.5 shrink-0 text-accent" aria-hidden /> <span>{p}</span>
                          </motion.li>
                        ))}
                      </ul>
                    </motion.div>
                  );
                default:
                  return null;
              }
            }}
          </ReplaySteps>
          </div>
        </>
      )}
    </Modal>
  );
}

function ReplaySteps({ steps, active, reduce, children }: { steps: Step[]; active: number; reduce: boolean; children: (key: string) => ReactNode }) {
  const [el, setEl] = useState<HTMLOListElement | null>(null);
  useEffect(() => {
    const last = el?.lastElementChild as HTMLElement | null;
    if (!last) return;
    const t = setTimeout(() => last.scrollIntoView({ block: "nearest", behavior: reduce ? "auto" : "smooth" }), 150);
    return () => clearTimeout(t);
  }, [el, active, reduce]);
  return (
    <ol ref={setEl} className={cn("relative space-y-1")} aria-live="polite">
      {steps.map((s, i) => (
        <StepRow key={s.key} step={s} state="done" last={i === steps.length - 1} reduce={reduce} testId={`qc-replay-step-${s.key}`}>
          {children(s.key)}
        </StepRow>
      ))}
    </ol>
  );
}
