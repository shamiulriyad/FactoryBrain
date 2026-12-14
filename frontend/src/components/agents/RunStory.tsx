"use client";

// The run, shown as it happens: a step-by-step animation of what the agent
// does, built only from real data — the company's readings and the exact
// question (GET /working, read-only, fetched when the run starts), the run's
// answer (POST /run) and the documents the answer cited (the run history).
// It ends with why the run was useful. Nothing here is invented: while the
// documents are being searched the step waits for the server, and a failure
// is shown at the step where it happened.

import { useEffect, useRef, useState, type ReactNode } from "react";
import Link from "next/link";
import { motion, AnimatePresence, useReducedMotion } from "framer-motion";
import {
  Bell, Check, Database, FileSearch, FileText, Lightbulb, Loader2, MessageSquareText, ShieldCheck, Sparkles, XCircle
} from "lucide-react";
import { Modal } from "@/components/ui/Modal";
import { Button } from "@/components/ui/Button";
import { Badge, RISK_TONE } from "@/components/ui/Badge";
import { AgentAvatar } from "@/components/agents/AgentAvatar";
import { cn } from "@/lib/cn";
import { SLICE_COUNT_NOUN as SLICE_LABEL } from "@/lib/agentSlices";
import type { AgentDefinition, AgentReading, AgentRunResponse, AgentWorkingView } from "@/services/contracts";

export type RunStoryState = {
  /** Changes on every run, so the animation restarts. */
  id: number;
  agent: AgentDefinition;
  startedAt: number;
  working?: AgentWorkingView | null;
  workingFailed?: boolean;
  result?: AgentRunResponse;
  error?: { status?: number; message: string };
  finishedAt?: number;
  /** Documents the stored answer cited (from the run history); null = could not be loaded. */
  sources?: string[] | null;
};


/** Why each agent is worth running, in plain words. */
const VALUE: Record<string, string> = {
  "line-throughput-agent":
    "It finds the lines falling behind before the shift ends, so the supervisor can move operators or clear the bottleneck while there is still time to reach the target.",
  "maintenance-agent":
    "It spots machines that keep stopping or are offline and points to your maintenance procedure, so a breakdown is fixed before it stops a whole line.",
  "manager-agent":
    "It gives the manager one short list of the lines, orders and machines that need a decision, backed by your own documents — instead of walking the floor and asking around.",
  "merchandising-agent":
    "It tells the merchandiser which buyer orders are slipping — late TNA milestones, missing documents, PO conflicts, deliveries with no production order — so they chase the right buyer or department before the ship date is lost.",
  "planning-agent":
    "It shows the planner which orders are not fully on a line, will finish after their due date or are on hold, and which lines are overbooked, so the plan is fixed days before the shipment is at risk.",
  "store-agent":
    "It warns the store before fabric, trims or accessories run out, so purchase requests go out in time and no line stops waiting for material.",
  "quality-agent":
    "It points QA at the lines and defects causing the most rework and rejects, with the corrective action from your own quality manuals, so the problem is fixed at the line instead of at final inspection.",
  "workforce-agent":
    "It shows HR and the line chief where lateness, over-long breaks, unapproved overtime and missing punches are piling up — as counts, without naming anyone — so they can act under the company's own policy."
};
const DEFAULT_VALUE = "It checks your company's data against your own documents and tells the right people what needs attention.";

type StepKey = "read" | "question" | "search" | "finding" | "approval" | "alert" | "value";
const STEPS: { key: StepKey; icon: ReactNode; title: string }[] = [
  { key: "read", icon: <Database size={15} />, title: "Reads your company's data" },
  { key: "question", icon: <MessageSquareText size={15} />, title: "Writes one question" },
  { key: "search", icon: <FileSearch size={15} />, title: "Searches your documents" },
  { key: "finding", icon: <Lightbulb size={15} />, title: "Writes the finding" },
  { key: "approval", icon: <ShieldCheck size={15} />, title: "Approval check" },
  { key: "alert", icon: <Bell size={15} />, title: "Tells the floor" },
  { key: "value", icon: <Sparkles size={15} />, title: "Why this helps" }
];
/** How long each step stays on screen before the next one starts (ms). */
const PACE = [1400, 1800, 800, 1300, 1100, 1000];

/** The furthest step the data allows right now. */
function reachable(s: RunStoryState): number {
  if (!s.working && !s.workingFailed) return 0;
  if (!s.result) return 2; // the search step waits for the server (or shows its failure)
  return STEPS.length - 1;
}

export function RunStory({ story, onClose }: { story: RunStoryState | null; onClose: () => void }) {
  const reduce = useReducedMotion() ?? false;
  const [active, setActive] = useState(0);
  const [now, setNow] = useState(() => Date.now());
  const [shownFor, setShownFor] = useState<number | null>(null);

  // A new run starts the animation from the beginning.
  if (story && shownFor !== story.id) {
    setShownFor(story.id);
    setActive(0);
  }

  const limit = story ? reachable(story) : 0;
  useEffect(() => {
    if (!story || active >= limit) return;
    const t = setTimeout(() => setActive((a) => Math.min(a + 1, limit)), reduce ? 120 : PACE[active] ?? 1000);
    return () => clearTimeout(t);
  }, [story, active, limit, reduce]);

  const running = !!story && !story.result && !story.error;
  // Keep the newest step in view while the run plays out.
  const list = useRef<HTMLOListElement>(null);
  const note = useRef<HTMLDivElement>(null);
  const steps = Math.min(active, story?.error ? 2 : STEPS.length - 1);
  useEffect(() => {
    const last = (note.current ?? list.current?.lastElementChild) as HTMLElement | null;
    if (!last) return;
    const t = setTimeout(() => last.scrollIntoView({ block: "nearest", behavior: reduce ? "auto" : "smooth" }), 120);
    return () => clearTimeout(t);
  }, [steps, story?.result, story?.error, story?.sources, story?.working, reduce]);
  useEffect(() => {
    if (!running) return;
    const t = setInterval(() => setNow(Date.now()), 200);
    return () => clearInterval(t);
  }, [running]);

  if (!story) return null;
  const failed = !!story.error;
  const done = !!story.result && active >= STEPS.length - 1;
  const seconds = (((story.finishedAt ?? now) - story.startedAt) / 1000).toFixed(1);
  const company = story.agent.factoryName ?? "your company";
  const visible = STEPS.slice(0, steps + 1);
  const progress = failed ? 100 : Math.round((Math.min(active, STEPS.length - 1) / (STEPS.length - 1)) * 100);

  return (
    <Modal
      open
      onClose={onClose}
      className="sm:max-w-2xl"
      testId="agent-run-story"
      title={
        <span className="inline-flex items-center gap-2.5">
          <AgentAvatar agentId={story.agent.id} size={28} />
          {story.agent.name} · {company}
        </span>
      }
      description={
        failed ? "The run stopped — see where and why below."
          : story.result ? `Finished in ${seconds} s.${done ? " Here is what it did and why it matters." : ""}`
          : `Running… ${seconds} s`
      }
      footer={
        <div className="flex w-full items-center justify-between gap-3">
          <span className="text-caption text-fg-tertiary">
            {running ? "You can close this; the run continues and its result stays on the page." : "Every step above used real data from this run."}
          </span>
          <Button variant={done || failed ? "primary" : "secondary"} size="sm" onClick={onClose} data-autofocus data-testid="agent-run-story-close">
            {done || failed ? "Done" : "Close"}
          </Button>
        </div>
      }
    >
      <div className="h-1 w-full rounded-full bg-surface-2 overflow-hidden mb-5" aria-hidden>
        <motion.div
          className={cn("h-full rounded-full", failed ? "bg-[var(--risk-high)]" : "bg-accent")}
          initial={false}
          animate={{ width: `${progress}%` }}
          transition={{ duration: reduce ? 0 : 0.5, ease: "easeOut" }}
        />
      </div>

      <ol ref={list} className="relative space-y-1" aria-live="polite">
        {visible.map((step, i) => {
          const state: StepState =
            step.key === "read" && !story.working && !story.workingFailed ? "working"
            : step.key === "search" && failed ? "failed"
            : step.key === "search" && running ? "working"
            : "done";
          return (
            <StepRow key={step.key} step={step} state={state} last={i === visible.length - 1} reduce={reduce} testId={`agent-story-step-${step.key}`}>
              <StepBody stepKey={step.key} story={story} state={state} company={company} seconds={seconds} reduce={reduce} />
            </StepRow>
          );
        })}
      </ol>
      {failed && <div ref={note} className="pb-1"><FailureNote story={story} /></div>}
    </Modal>
  );
}

export type StepState = "working" | "done" | "failed";

export function StepRow({ step, state, last, reduce, children, testId }: {
  step: { icon: ReactNode; title: string }; state: StepState; last: boolean; reduce: boolean; children: ReactNode; testId: string;
}) {
  return (
    <motion.li
      initial={reduce ? false : { opacity: 0, y: 10 }}
      animate={{ opacity: 1, y: 0 }}
      transition={{ duration: 0.35, ease: [0.16, 1, 0.3, 1] }}
      className="relative pl-11 pb-4"
      data-testid={testId}
      data-state={state}
    >
      {!last && <span className="absolute left-[15px] top-8 bottom-0 w-px bg-border-subtle" aria-hidden />}
      <span
        className={cn(
          "absolute left-0 top-0 size-8 rounded-full border inline-flex items-center justify-center transition-colors",
          state === "done" && "bg-accent text-[var(--bg-canvas)] border-transparent",
          state === "working" && "bg-surface-2 text-accent border-[var(--accent)]",
          state === "failed" && "bg-[var(--risk-high)] text-white border-transparent"
        )}
        aria-hidden
      >
        {state === "done" ? <Check size={15} /> : state === "failed" ? <XCircle size={15} /> : step.icon}
        {state === "working" && !reduce && (
          <motion.span
            className="absolute inset-0 rounded-full border-2 border-[var(--accent)]"
            initial={{ opacity: 0.6, scale: 1 }}
            animate={{ opacity: 0, scale: 1.6 }}
            transition={{ duration: 1.2, repeat: Infinity, ease: "easeOut" }}
          />
        )}
      </span>
      <p className="text-body font-semibold text-fg-primary pt-1">{step.title}</p>
      <div className="mt-1.5 text-caption text-fg-secondary space-y-2">{children}</div>
    </motion.li>
  );
}

function StepBody({ stepKey, story, state, company, seconds, reduce }: {
  stepKey: StepKey; story: RunStoryState; state: StepState; company: string; seconds: string; reduce: boolean;
}) {
  const w = story.working;
  const r = story.result;
  switch (stepKey) {
    case "read":
      return <ReadStep story={story} company={company} reduce={reduce} />;
    case "question":
      return w ? (
        <>
          <p>It joins its job (&ldquo;{story.agent.purpose}&rdquo;) and those readings into one question:</p>
          <TypedText text={w.question} reduce={reduce} />
        </>
      ) : (
        <p>It joins its job and the readings into one question for the documents.</p>
      );
    case "search":
      if (state === "failed") return <p className="text-[var(--risk-high)] font-medium">{failureTitle(story)}</p>;
      if (state === "working") return <Searching collection={w?.rag.collection} seconds={seconds} reduce={reduce} />;
      return (
        <>
          <p>
            Your documents (manuals, SOPs, policies) answered with a{" "}
            <span className="font-medium text-fg-primary">{Math.round((r?.insight.confidence ?? 0) * 100)}% source match</span>. An answer that cites no document is never stored.
          </p>
          {story.sources === undefined ? (
            <p className="text-fg-tertiary inline-flex items-center gap-1.5"><Loader2 size={12} className="animate-spin" /> Loading the cited documents…</p>
          ) : story.sources && story.sources.length > 0 ? (
            <ul className="flex flex-wrap gap-1.5" data-testid="agent-story-sources">
              {story.sources.slice(0, 6).map((s, i) => (
                <motion.li
                  key={s}
                  initial={reduce ? false : { opacity: 0, scale: 0.9 }}
                  animate={{ opacity: 1, scale: 1 }}
                  transition={{ delay: reduce ? 0 : i * 0.12 }}
                  className="badge inline-flex items-center gap-1"
                >
                  <FileText size={11} aria-hidden /> {s}
                </motion.li>
              ))}
            </ul>
          ) : null}
        </>
      );
    case "finding":
      return r ? (
        <div className="surface-2 p-3 space-y-1.5" data-testid="agent-story-finding">
          <div className="flex flex-wrap items-center gap-2">
            <Badge tone={RISK_TONE[r.insight.riskTier] ?? "neutral"}>{r.insight.riskTier} risk</Badge>
          </div>
          <p className="text-body font-medium text-fg-primary"><Bold text={r.insight.title} /></p>
          <p className="whitespace-pre-wrap line-clamp-6"><Bold text={r.insight.finding} /></p>
          {r.insight.recommendationAction && <p className="text-fg-primary">→ {r.insight.recommendationAction}</p>}
        </div>
      ) : null;
    case "approval":
      return r ? (
        r.approvalPending ? (
          <p>
            Not low risk, so <span className="font-medium text-fg-primary">nothing changes on its own</span>: an approval is waiting for a manager of {company}
            {r.approvalReason ? ` (${r.approvalReason})` : ""}.{" "}
            <Link className="text-accent hover:underline" href={`/app/approvals?focus=${encodeURIComponent(r.insight.id)}`}>Open the approval</Link>
          </p>
        ) : (
          <p>Low risk, so the finding is simply stored under <Link className="text-accent hover:underline" href={`/app/insights?focus=${encodeURIComponent(r.insight.id)}`}>Insights</Link> — no approval needed.</p>
        )
      ) : null;
    case "alert":
      return r ? (
        r.floorAlertId ? (
          <p>A floor alert was raised for {company}, so the people on the floor see it too. <Link className="text-accent hover:underline" href="/app/activity">See the alert</Link></p>
        ) : (
          <p>No floor alert was needed this time.</p>
        )
      ) : null;
    case "value":
      return r ? <ValueCard story={story} company={company} seconds={seconds} reduce={reduce} /> : null;
  }
}

function ReadStep({ story, company, reduce }: { story: RunStoryState; company: string; reduce: boolean }) {
  const w = story.working;
  if (!w) {
    return story.workingFailed
      ? <p>It reads {company}&apos;s lines, targets, orders and machines (the details could not be shown here).</p>
      : <p className="inline-flex items-center gap-1.5"><Loader2 size={12} className="animate-spin" /> Opening {company}&apos;s lines, orders and machines…</p>;
  }
  const counts = countBySlice(w.readings);
  return (
    <>
      <p>
        Only {company}&apos;s data, {w.readingWindow}. It keeps just what needs attention
        {counts.length > 0 ? <>: {counts.map((c, i) => <span key={c.slice}>{i > 0 && ", "}<span className="font-medium text-fg-primary">{c.n} {SLICE_LABEL[c.slice] ?? c.slice}</span></span>)}.</> : "."}
      </p>
      {w.readings.length === 0 ? (
        <p className="surface-2 p-2.5">Nothing is behind plan or flagged right now, so this is a routine check.</p>
      ) : (
        <ul className="surface-2 divide-y divide-border-subtle" data-testid="agent-story-readings">
          {w.readings.slice(0, 4).map((x, i) => (
            <motion.li
              key={`${x.label}-${i}`}
              initial={reduce ? false : { opacity: 0, x: -8 }}
              animate={{ opacity: 1, x: 0 }}
              transition={{ delay: reduce ? 0 : 0.15 + i * 0.18 }}
              className="px-2.5 py-1.5 flex flex-wrap gap-x-2"
            >
              <span className="font-medium text-fg-primary">{x.label}</span>
              <span>{x.value}</span>
            </motion.li>
          ))}
          {w.readings.length > 4 && <li className="px-2.5 py-1.5 text-fg-tertiary">and {w.readings.length - 4} more</li>}
        </ul>
      )}
    </>
  );
}

/** The answer model writes **bold**: show it as bold instead of stars. */
function Bold({ text }: { text: string }) {
  const parts = text.split("**");
  if (parts.length < 3) return <>{text}</>;
  return <>{parts.map((p, i) => (i % 2 === 1 && i < parts.length - 1 ? <strong key={i} className="font-semibold text-fg-primary">{p}</strong> : <span key={i}>{i % 2 === 1 ? `**${p}` : p}</span>))}</>;
}

function countBySlice(readings: AgentReading[]) {
  const m = new Map<string, number>();
  for (const r of readings) m.set(r.slice, (m.get(r.slice) ?? 0) + 1);
  return [...m.entries()].map(([slice, n]) => ({ slice, n }));
}

/** The question appears as if typed (instantly with reduced motion). */
function TypedText({ text, reduce }: { text: string; reduce: boolean }) {
  const [n, setN] = useState(reduce ? text.length : 0);
  useEffect(() => {
    if (reduce) { setN(text.length); return; }
    setN(0);
    const step = Math.max(4, Math.ceil(text.length / 60)); // about 1.2 s whatever the length
    const t = setInterval(() => setN((c) => { if (c >= text.length) { clearInterval(t); return c; } return Math.min(text.length, c + step); }), 20);
    return () => clearInterval(t);
  }, [text, reduce]);
  return (
    <pre className="surface-2 p-2.5 text-[11.5px] leading-[17px] whitespace-pre-wrap font-mono text-fg-primary max-h-28 overflow-auto" data-testid="agent-story-question">
      {text.slice(0, n)}
      {n < text.length && <span className="inline-block w-1.5 h-3 align-middle bg-[var(--accent)] animate-pulse" />}
    </pre>
  );
}

/** Pages being scanned while the server searches. */
function Searching({ collection, seconds, reduce }: { collection?: string; seconds: string; reduce: boolean }) {
  return (
    <div className="space-y-2">
      <div className="flex items-end gap-2 h-12" aria-hidden>
        {[0, 1, 2, 3, 4].map((i) => (
          <motion.div
            key={i}
            className="relative w-8 h-10 rounded-[4px] border border-border-subtle bg-surface-2 overflow-hidden"
            animate={reduce ? undefined : { y: [0, -4, 0] }}
            transition={{ duration: 1.2, repeat: Infinity, delay: i * 0.15 }}
          >
            {[0, 1, 2, 3].map((l) => <span key={l} className="absolute left-1.5 right-1.5 h-px bg-border-subtle" style={{ top: 8 + l * 7 }} />)}
            {!reduce && (
              <motion.span
                className="absolute left-0 right-0 h-2 bg-[var(--accent)] opacity-30"
                animate={{ top: ["-10%", "100%"] }}
                transition={{ duration: 1.1, repeat: Infinity, delay: i * 0.2, ease: "linear" }}
              />
            )}
          </motion.div>
        ))}
      </div>
      <p className="inline-flex items-center gap-1.5">
        <Loader2 size={12} className="animate-spin" />
        Searching {collection ? <span className="font-mono">{collection}</span> : "the document library"} for passages that answer it… {seconds} s
      </p>
    </div>
  );
}

function ValueCard({ story, company, seconds, reduce }: { story: RunStoryState; company: string; seconds: string; reduce: boolean }) {
  const r = story.result!;
  const readings = story.working?.readings.length ?? 0;
  const points = [
      `Done in ${seconds} s: ${readings > 0 ? `${readings} reading${readings === 1 ? "" : "s"} from ${company}'s own data` : `a routine check of ${company}'s data`}, checked against your documents.`,
      "The answer cites your documents — nothing is guessed; with no document behind it, nothing would be stored.",
      r.approvalPending ? "Nothing changes on the floor until a manager approves." : "Low risk: stored for the team to read, with no extra work for anyone.",
      `It stays inside ${company}: other companies never see this data or finding.`
  ];
  return (
    <motion.div
      initial={reduce ? false : { opacity: 0, scale: 0.98 }}
      animate={{ opacity: 1, scale: 1 }}
      transition={{ duration: 0.4 }}
      className="rounded-[var(--radius-card)] border border-[var(--accent)] p-3.5 space-y-2"
      data-testid="agent-story-value"
    >
      <p className="text-body text-fg-primary">{VALUE[story.agent.id] ?? DEFAULT_VALUE}</p>
      <ul className="space-y-1">
        {points.map((p, i) => (
          <motion.li
            key={p}
            initial={reduce ? false : { opacity: 0, x: -6 }}
            animate={{ opacity: 1, x: 0 }}
            transition={{ delay: reduce ? 0 : 0.2 + i * 0.15 }}
            className="flex gap-2"
          >
            <Check size={13} className="mt-0.5 shrink-0 text-accent" aria-hidden /> <span>{p}</span>
          </motion.li>
        ))}
      </ul>
    </motion.div>
  );
}

function failureTitle(s: RunStoryState): string {
  if (s.error?.status === 422) return "No document covers this question, so nothing was stored.";
  if (s.error?.status === 503) return "The document service is not reachable right now. Nothing was stored.";
  return "The run did not finish. Nothing was stored.";
}

function FailureNote({ story }: { story: RunStoryState }) {
  const status = story.error?.status;
  return (
    <AnimatePresence>
      <motion.div initial={{ opacity: 0 }} animate={{ opacity: 1 }} className="surface-2 p-3 text-caption text-fg-secondary space-y-1" data-testid="agent-story-failure">
        <p className="font-medium text-fg-primary">What this means</p>
        {status === 422 ? (
          <p>The agent only answers from your own documents. None of them covers this situation, so it stays silent instead of guessing. Add the matching manual or SOP to the knowledge base and run it again.</p>
        ) : status === 503 ? (
          <p>The search service that reads your documents is offline or starting up. Try again in a minute.</p>
        ) : (
          <p>{story.error?.message}</p>
        )}
      </motion.div>
    </AnimatePresence>
  );
}
