"use client";

// One agent for one company, and everything about how it works: the readings
// it takes from that company's data right now, the exact question it would
// send to the RAG service, what happens to the answer (approval, floor
// alert), the service it answers from, and every past run for that company.
// GET /api/agents/{id}/working?factoryId= runs nothing.

import Link from "next/link";
import { useParams, useSearchParams } from "next/navigation";
import { ArrowLeft, Bell, Building2, Database, FileSearch, MessageSquareText, RefreshCw, ShieldCheck } from "lucide-react";
import { useT } from "@/lib/useT";
import { PageHeader } from "@/components/ui/PageHeader";
import { Panel } from "@/components/ui/Panel";
import { Button } from "@/components/ui/Button";
import { Badge, RISK_TONE, type BadgeTone } from "@/components/ui/Badge";
import { Callout } from "@/components/ui/Callout";
import { SkeletonRows } from "@/components/ui/Status";
import { AgentAvatar } from "@/components/agents/AgentAvatar";
import { RunButton, RunResult, agentKey, useAgentRun } from "@/components/agents/AgentRun";
import { RunStory } from "@/components/agents/RunStory";
import { useResource } from "@/lib/useResource";
import { errorMessage } from "@/lib/api";
import { useCan } from "@/lib/auth";
import { P } from "@/lib/access";
import { ago } from "@/lib/agents";
import { cn } from "@/lib/cn";
import type { AgentReading, AgentWorkingView } from "@/services/contracts";

const SLICE_LABEL: Record<string, string> = {
  lines: "Lines",
  targets: "Targets",
  orders: "Orders",
  machines: "Machines & devices"
};

const STAGE_TONE: Record<string, BadgeTone> = {
  pending_approval: "warning",
  approved: "success",
  done: "success",
  executing: "info",
  rejected: "danger",
  failed: "danger"
};

function Step({ n, icon, title, children, testId }: { n: number; icon: React.ReactNode; title: string; children: React.ReactNode; testId?: string }) {
  return (
    <li className="relative pl-11" data-testid={testId}>
      <span className="absolute left-0 top-0 size-8 rounded-full bg-surface-2 border border-border-subtle inline-flex items-center justify-center text-accent" aria-hidden>
        {icon}
      </span>
      <p className="text-body font-semibold text-fg-primary">
        <span className="text-fg-tertiary mr-1.5">Step {n}.</span>{title}
      </p>
      <div className="mt-1.5 text-caption text-fg-secondary space-y-2">{children}</div>
    </li>
  );
}

function ReadingsTable({ readings }: { readings: AgentReading[] }) {
  return (
    <div className="overflow-x-auto surface-2">
      <table className="w-full text-caption">
        <thead>
          <tr className="text-left text-fg-tertiary">
            <th className="px-3 py-2 font-medium">Area</th>
            <th className="px-3 py-2 font-medium">What</th>
            <th className="px-3 py-2 font-medium">Reading</th>
            <th className="px-3 py-2 font-medium">Taken from</th>
          </tr>
        </thead>
        <tbody>
          {readings.map((r, i) => (
            <tr key={`${r.label}-${i}`} className="border-t border-border-subtle align-top">
              <td className="px-3 py-2 whitespace-nowrap"><span className="badge">{SLICE_LABEL[r.slice] ?? r.slice}</span></td>
              <td className="px-3 py-2 font-medium text-fg-primary">{r.label}</td>
              <td className="px-3 py-2 text-fg-secondary">{r.value}</td>
              <td className="px-3 py-2 text-fg-tertiary whitespace-nowrap">{r.source}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

export default function AgentDetailPage() {
  const { id } = useParams<{ id: string }>();
  const search = useSearchParams();
  const factoryId = search.get("factoryId");
  const { t } = useT();
  const operator = useCan(P.AgentsRun);
  const path = `/api/agents/${encodeURIComponent(id)}/working${factoryId ? `?factoryId=${encodeURIComponent(factoryId)}` : ""}`;
  const working = useResource<AgentWorkingView>(path);
  const { run, runningId, runs, story, closeStory } = useAgentRun();
  const view = working.data;
  const agent = view?.agent ?? null;
  const key = agent ? agentKey(agent) : "";
  const slices = agent ? (agent.contextSlices.includes("*") ? ["lines", "targets", "orders", "machines"] : agent.contextSlices) : [];

  async function runNow() {
    if (!agent) return;
    await run(agent);
    void working.reload();
  }

  return (
    <div className="page page-narrow">
      <Link href="/app/agents" className="inline-flex items-center gap-1 text-caption text-fg-secondary hover:text-fg-primary mb-4">
        <ArrowLeft size={12} /> All agents
      </Link>
      {working.loading ? (
        <SkeletonRows rows={3} rowHeight="h-32" />
      ) : working.error && !view ? (
        <Callout tone="danger" title="Could not load this agent">
          {errorMessage(working.error)}
          {!factoryId && <> Open the agent from the <Link className="text-accent hover:underline" href="/app/agents">agents list</Link> to choose its company.</>}
        </Callout>
      ) : !view || !agent ? (
        <Callout tone="warning" title="Agent not found">No agent with id <span className="font-mono">{id}</span> is registered on the server.</Callout>
      ) : (
        <>
          <PageHeader
            eyebrow="Agent"
            title={
              <span className="inline-flex items-center gap-3">
                <AgentAvatar agentId={agent.id} size={36} />
                {agent.name}
              </span>
            }
            description={agent.purpose}
            actions={
              <div className="flex items-center gap-2">
                <Button variant="secondary" size="sm" onClick={() => void working.reload()} disabled={working.refreshing} aria-label="Refresh">
                  <RefreshCw size={13} className={cn(working.refreshing && "animate-spin")} />
                </Button>
                {operator ? (
                  <RunButton agent={agent} running={runningId === key} disabled={runningId !== null} onRun={() => void runNow()} />
                ) : (
                  <span className="text-caption text-fg-tertiary">{t("auth.forbidden")}</span>
                )}
              </div>
            }
          />

          <div className="mt-3 flex flex-wrap items-center gap-2 text-caption" data-testid="agent-company-badge">
            <Building2 size={14} className="text-fg-secondary" aria-hidden />
            <span className="font-semibold text-fg-primary">{agent.factoryName}</span>
            {agent.factoryCode && <Badge tone="neutral">{agent.factoryCode}</Badge>}
            <span className="text-fg-tertiary">· works only on this company&apos;s data · last run {ago(agent.lastRunAt)}</span>
          </div>

          {(runs[key]?.length ?? 0) > 0 && (
            <Panel className="mt-5" title="Runs in this session">
              <div className="space-y-3">
                {runs[key].map((r) => <RunResult key={r.at} record={r} />)}
              </div>
            </Panel>
          )}

          <Panel className="mt-5" title="How this agent works" subtitle={`What a run would do right now for ${agent.factoryName ?? "this company"} — live, nothing is run when you open this page.`} testId="agent-working">
            <ol className="space-y-6">
              <Step n={1} icon={<Database size={15} />} title={`Reads ${agent.factoryName ?? "the company"}'s data (${view.readingWindow})`} testId="agent-step-read">
                <p>
                  It looks at: {slices.map((s) => SLICE_LABEL[s] ?? s).join(", ")}. Only items that need attention are kept — lines behind plan or with downtime/rejects,
                  orders at medium/high risk of missing their due date, line stoppages and devices that are offline or under maintenance.
                </p>
                {view.readings.length === 0 ? (
                  <Callout tone="success" title="Nothing needs attention right now">
                    No line, order or machine of this company is behind plan or flagged, so the agent would ask the documents for routine checks.
                  </Callout>
                ) : (
                  <ReadingsTable readings={view.readings} />
                )}
              </Step>

              <Step n={2} icon={<MessageSquareText size={15} />} title="Builds one question from its purpose and those readings" testId="agent-step-question">
                <p>This is the exact text that would be sent:</p>
                <pre className="surface-2 p-3 text-[12px] leading-[18px] whitespace-pre-wrap font-mono text-fg-primary max-h-80 overflow-auto" data-testid="agent-question">{view.question}</pre>
              </Step>

              <Step n={3} icon={<FileSearch size={15} />} title="Asks the documents (RAG) and keeps only cited answers" testId="agent-step-rag">
                <p>
                  The RAG service searches the indexed PDFs (manuals, SOPs, policies) and writes an answer that cites them.
                  If no document is cited, <span className="font-medium text-fg-primary">nothing is stored</span>. Confidence is the match score of the best cited passage.
                </p>
                <dl className="grid grid-cols-[auto_1fr] gap-x-6 gap-y-1.5 surface-2 p-3">
                  <dt className="text-fg-tertiary">Service</dt>
                  <dd>
                    {view.rag.reachable && view.rag.ready && view.rag.qdrant === "healthy"
                      ? <Badge tone="success" dot>ready</Badge>
                      : <Badge tone="danger" dot>{view.rag.reachable ? "not ready" : "unreachable"}</Badge>}
                    {view.rag.error && <span className="ml-2 text-fg-tertiary">{view.rag.error}</span>}
                  </dd>
                  <dt className="text-fg-tertiary">Answer model</dt><dd className="font-mono">{[view.rag.llmProvider, view.rag.llmModel].filter(Boolean).join(" · ") || "—"}</dd>
                  <dt className="text-fg-tertiary">Search model</dt><dd className="font-mono">{view.rag.embeddingModel}</dd>
                  <dt className="text-fg-tertiary">Document collection</dt><dd className="font-mono">{view.rag.collection}</dd>
                </dl>
              </Step>

              <Step n={4} icon={<ShieldCheck size={15} />} title="Stores the finding — and asks for approval if the risk is not low" testId="agent-step-approval">
                <p>
                  Risk tier <Badge tone={RISK_TONE[agent.risk] ?? "neutral"}>{agent.risk}</Badge>.{" "}
                  {view.approvalRequired
                    ? <>Every run queues an approval on the <Link className="text-accent hover:underline" href="/app/approvals">Approvals</Link> page of this company ({view.approvalReason}). Nothing happens until a manager approves.</>
                    : <>Low risk, so the finding is stored as an insight with no approval step.</>}
                </p>
                <p>The finding is saved under <Link className="text-accent hover:underline" href="/app/insights">Insights</Link> for {agent.factoryName ?? "this company"} only.</p>
              </Step>

              <Step n={5} icon={<Bell size={15} />} title="Alerts the floor" testId="agent-step-alert">
                <p>
                  A floor alert with severity <Badge tone={view.alertSeverity === "critical" ? "danger" : view.alertSeverity === "warn" ? "warning" : "info"}>{view.alertSeverity}</Badge>{" "}
                  is raised for this company and shown under <Link className="text-accent hover:underline" href="/app/activity">Activity</Link>.
                </p>
              </Step>
            </ol>
          </Panel>

          <Panel className="mt-4" title="Run history" subtitle={`${agent.tasksToday} today · ${agent.recentCount} in total for ${agent.factoryName ?? "this company"} (latest 10 shown)`} testId="agent-history">
            {view.history.length === 0 ? (
              <p className="text-caption text-fg-tertiary">This agent has not run for this company yet.{operator ? " Press Run now to start the first run." : ""}</p>
            ) : (
              <ul className="space-y-3">
                {view.history.map((h) => (
                  <li key={h.insightId} className="surface-2 p-3.5 space-y-2" data-testid="agent-history-item">
                    <div className="flex flex-wrap items-center gap-2">
                      <Badge tone={STAGE_TONE[h.stage] ?? "neutral"}>{h.stage.replace(/_/g, " ")}</Badge>
                      {h.approvalStage && <Badge tone={STAGE_TONE[h.approvalStage] ?? "neutral"} dot>approval: {h.approvalStage.replace(/_/g, " ")}</Badge>}
                      <span className="text-caption text-fg-tertiary">{new Date(h.createdAt).toLocaleString("en-GB")}</span>
                      <span className="text-caption text-fg-tertiary">· source match {Math.round(h.confidence * 100)}%</span>
                    </div>
                    <p className="text-body font-medium text-fg-primary">{h.title}</p>
                    <details className="text-caption">
                      <summary className="cursor-pointer text-accent">What it read, found and cited</summary>
                      <div className="mt-2 space-y-2">
                        {h.factors.length > 0 ? (
                          <ul className="list-disc pl-5 text-fg-secondary">
                            {h.factors.map((f, i) => <li key={i}><span className="font-medium text-fg-primary">{f.label}:</span> {f.value}</li>)}
                          </ul>
                        ) : (
                          <p className="text-fg-tertiary">No reading was flagged at that time (routine check).</p>
                        )}
                        <p className="whitespace-pre-wrap text-fg-secondary">{h.finding}</p>
                        {h.sources.length > 0 && (
                          <p className="text-fg-tertiary">Cited: {h.sources.join(" · ")}</p>
                        )}
                      </div>
                    </details>
                    <div className="flex flex-wrap gap-3 text-caption">
                      <Link className="text-accent hover:underline" href={`/app/insights?focus=${encodeURIComponent(h.insightId)}`}>Open the insight</Link>
                      {h.approvalId && <Link className="text-accent hover:underline" href={`/app/approvals?focus=${encodeURIComponent(h.insightId)}`}>Open the approval</Link>}
                    </div>
                  </li>
                ))}
              </ul>
            )}
          </Panel>
        </>
      )}
      <RunStory story={story} onClose={closeStory} />
    </div>
  );
}
