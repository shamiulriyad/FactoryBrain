"use client";

// Running an agent: POST /api/agents/{agentId}/run?factoryId= (Operator). Each
// agent works per company: the API reads only that company's data, asks
// the Python RAG service about those readings, stores the
// answer as an insight, queues an approval when the risk tier isn't low and
// raises a floor alert. 422 = no document covered the question (nothing
// stored); 503 = the RAG service is down.

import { useRef, useState } from "react";
import Link from "next/link";
import { Play } from "lucide-react";
import { Bold } from "@/components/ui/Bold";
import { Button } from "@/components/ui/Button";
import { Badge, RISK_TONE } from "@/components/ui/Badge";
import { Callout } from "@/components/ui/Callout";
import { useToast } from "@/components/ui/Toast";
import { apiJson, errorMessage, isApiError } from "@/lib/api";
import { announceDataChanged } from "@/lib/useResource";
import { refreshPendingApprovals } from "@/services/approvals.api";
import { refreshUnreadAlerts } from "@/services/floorAlerts.api";
import { useT } from "@/lib/useT";
import type { AgentDefinition, AgentRunResponse, AgentWorkingView } from "@/services/contracts";
import type { RunStoryState } from "@/components/agents/RunStory";

export type RunRecord = { at: string; result: AgentRunResponse };

/** An agent works separately for each company; runs are kept per agent and company. */
export function agentKey(agent: Pick<AgentDefinition, "id" | "factoryId">): string {
  return `${agent.factoryId ?? "platform"}:${agent.id}`;
}

export function useAgentRun() {
  const toast = useToast();
  const [runningId, setRunningId] = useState<string | null>(null);
  const [runs, setRuns] = useState<Record<string, RunRecord[]>>({});
  // The step-by-step view of the latest run (see RunStory). Closing it doesn't stop the run.
  const [story, setStory] = useState<RunStoryState | null>(null);
  const storyId = useRef(0);
  const patch = (id: number, change: Partial<RunStoryState>) => setStory((s) => (s && s.id === id ? { ...s, ...change } : s));

  async function run(agent: AgentDefinition) {
    if (runningId) return;
    const key = agentKey(agent);
    setRunningId(key);
    const id = ++storyId.current;
    setStory({ id, agent, startedAt: Date.now() });
    const company = agent.factoryId ? `?factoryId=${encodeURIComponent(agent.factoryId)}` : "";
    const workingPath = `/api/agents/${encodeURIComponent(agent.id)}/working${company}`;
    // Read-only: the readings and the exact question this run is about to send.
    apiJson<AgentWorkingView>(workingPath).then((working) => patch(id, { working }), () => patch(id, { workingFailed: true }));
    try {
      const result = await apiJson<AgentRunResponse>(`/api/agents/${encodeURIComponent(agent.id)}/run${company}`, { method: "POST", body: {} });
      patch(id, { result, finishedAt: Date.now() });
      setRuns((cur) => ({ ...cur, [key]: [{ at: new Date().toISOString(), result }, ...(cur[key] ?? [])].slice(0, 5) }));
      if (storyId.current !== id || !storyOpen.current) {
        toast.push({
          title: `${agent.name} finished${agent.factoryName ? ` for ${agent.factoryName}` : ""}`,
          description: result.approvalPending ? "An approval is waiting in the queue." : "Insight stored; no approval needed."
        });
      }
      announceDataChanged();
      void refreshPendingApprovals();
      void refreshUnreadAlerts();
      // The documents the stored answer cited are in the run history.
      apiJson<AgentWorkingView>(workingPath).then(
        (after) => patch(id, { sources: after.history.find((h) => h.insightId === result.insight.id)?.sources ?? [] }),
        () => patch(id, { sources: null })
      );
    } catch (e) {
      patch(id, { error: { status: isApiError(e) ? e.status : undefined, message: errorMessage(e) }, finishedAt: Date.now() });
      if (!storyOpen.current) {
        const noSource = isApiError(e) && e.status === 422;
        toast.push({
          tone: "error",
          title: noSource ? `${agent.name}: no document covers this` : `${agent.name} did not run`,
          description: noSource ? `Nothing was stored. RAG service: ${errorMessage(e)}` : errorMessage(e)
        });
      }
    } finally {
      setRunningId(null);
    }
  }

  const storyOpen = useRef(false);
  storyOpen.current = story !== null;
  const closeStory = () => setStory(null);

  return { run, runningId, runs, story, closeStory };
}

export function RunButton({ agent, running, disabled, onRun }: { agent: AgentDefinition; running: boolean; disabled: boolean; onRun: () => void }) {
  return (
    <Button variant="primary" size="sm" onClick={onRun} disabled={disabled || running} data-testid={`agent-run-${agent.id}`}>
      <Play size={13} /> {running ? "Running…" : "Run now"}
    </Button>
  );
}

export function RunResult({ record }: { record: RunRecord }) {
  const { t, locale } = useT();
  const r = record.result;
  const ins = r.insight;
  return (
    <div className="surface-2 p-3.5 space-y-2.5" data-testid="agent-run-result">
      <div className="flex flex-wrap items-center gap-2">
        <Badge tone="info" title="Answered by the Python RAG service from the indexed PDFs">{r.source === "rag" ? "RAG answer" : r.source}</Badge>
        <Badge tone={RISK_TONE[ins.riskTier]}>{t(`risk.${ins.riskTier}`)}</Badge>
        {r.approvalPending ? <Badge tone="warning" dot>Approval pending</Badge> : <Badge tone="success" dot>No approval needed</Badge>}
        <span className="text-caption text-fg-tertiary">{new Date(record.at).toLocaleTimeString("en-GB")}</span>
      </div>
      <div>
        <p className="text-body font-medium text-fg-primary">{ins.title}</p>
        <p className="mt-0.5 text-caption text-fg-secondary whitespace-pre-wrap"><Bold text={ins.finding} /></p>
        {ins.recommendationAction && <p className="mt-1 text-caption text-fg-primary">→ {ins.recommendationAction}</p>}
        <p className="mt-1 text-[11px] text-fg-tertiary">Best source match {Math.round(ins.confidence * 100)}%</p>
      </div>
      {r.warning && <Callout tone="warning">{r.warning}</Callout>}
      <div className="flex flex-wrap gap-3 text-caption">
        {r.approvalPending && <Link className="text-accent hover:underline" href={`/app/approvals?focus=${encodeURIComponent(ins.id)}`}>Open the approval</Link>}
        {r.floorAlertId && <Link className="text-accent hover:underline" href="/app/activity">See the floor alert</Link>}
      </div>
    </div>
  );
}
