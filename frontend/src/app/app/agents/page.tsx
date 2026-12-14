"use client";

// The agents, per company. Every company gets its own copy of each agent: a
// run reads only that company's data and stores its finding under that
// company. A platform administrator (Super Admin) sees one section per
// company; everyone else sees only their own company's agents.

import { useMemo, useState } from "react";
import Link from "next/link";
import { ArrowUpRight, Bot, Building2, Database, FileSearch, RefreshCw, ShieldCheck } from "lucide-react";
import { PageHeader } from "@/components/ui/PageHeader";
import { Button } from "@/components/ui/Button";
import { Badge, RISK_TONE } from "@/components/ui/Badge";
import { Callout } from "@/components/ui/Callout";
import { EmptyState } from "@/components/ui/EmptyState";
import { SkeletonRows } from "@/components/ui/Status";
import { AgentAvatar } from "@/components/agents/AgentAvatar";
import { RunButton, RunResult, agentKey, useAgentRun } from "@/components/agents/AgentRun";
import { RunStory } from "@/components/agents/RunStory";
import { QcAgentCard, QcReplay } from "@/components/agents/QcAgent";
import { useResource } from "@/lib/useResource";
import { errorMessage } from "@/lib/api";
import { useCan } from "@/lib/auth";
import { P } from "@/lib/access";
import { useT } from "@/lib/useT";
import { ago, agentHref } from "@/lib/agents";
import { SLICE_LABEL, agentSlices } from "@/lib/agentSlices";
import { cn } from "@/lib/cn";
import type { AgentDefinition } from "@/services/contracts";

type CompanyGroup = { key: string; id: string | null; name: string; code: string | null; agents: AgentDefinition[] };

const STEPS = [
  { icon: <Database size={14} />, title: "1. Reads your company's data", body: "Floor agents: output vs plan, orders at risk, downtime, devices. Department agents: buyer orders, the plan, store stock, QC and attendance. Only this company's data." },
  { icon: <FileSearch size={14} />, title: "2. Asks the documents", body: "Sends its purpose and those readings to the RAG service, which answers only from your indexed PDFs and cites them." },
  { icon: <ShieldCheck size={14} />, title: "3. Approval if needed", body: "Low risk: the finding is just stored. Medium/high risk: an approval waits for a manager before anything is done." },
  { icon: <Bot size={14} />, title: "4. Alerts the floor", body: "A floor alert is raised and the insight appears under Insights — all inside the same company." }
];

export default function AgentsPage() {
  const { t } = useT();
  const operator = useCan(P.AgentsRun);
  const roster = useResource<AgentDefinition[]>("/api/agents");
  const { run, runningId, runs, story, closeStory } = useAgentRun();
  // The QC Defect Agent (the garment camera's AI) is shown to people who can see quality inspections.
  const qcViewer = useCan(P.QcView);
  const [replay, setReplay] = useState<{ id: string; factoryName: string } | null>(null);

  const groups = useMemo<CompanyGroup[]>(() => {
    const map = new Map<string, CompanyGroup>();
    for (const a of roster.data ?? []) {
      const key = a.factoryId ?? "platform";
      const g = map.get(key) ?? { key, id: a.factoryId ?? null, name: a.factoryName ?? "Platform", code: a.factoryCode ?? null, agents: [] };
      g.agents.push(a);
      map.set(key, g);
    }
    return [...map.values()];
  }, [roster.data]);

  return (
    <div className="page" data-tour="agents">
      <PageHeader
        eyebrow="Intelligence"
        title={t("agents.title")}
        description={
          groups.length > 1
            ? `Agents of ${groups.length} companies. Each company's agents read and store only that company's data.`
            : "Your company's agents. They read only your company's data, and their findings stay inside your company."
        }
        actions={
          <Button variant="secondary" size="sm" onClick={() => void roster.reload()} disabled={roster.refreshing} aria-label="Refresh agents">
            <RefreshCw size={13} className={cn(roster.refreshing && "animate-spin")} /> Refresh
          </Button>
        }
      />

      <section className="mt-5 surface p-4 md:p-5" aria-label="How an agent works" data-testid="agents-how">
        <p className="eyebrow mb-3">How an agent works</p>
        <ol className="grid grid-cols-1 sm:grid-cols-2 xl:grid-cols-4 gap-3">
          {STEPS.map((s) => (
            <li key={s.title} className="surface-2 p-3">
              <p className="flex items-center gap-2 text-caption font-semibold text-fg-primary">
                <span className="text-accent">{s.icon}</span>{s.title}
              </p>
              <p className="mt-1 text-caption text-fg-secondary">{s.body}</p>
            </li>
          ))}
        </ol>
        <p className="mt-3 text-caption text-fg-tertiary">
          Press <span className="font-medium">Run now</span> to watch every step live, and <span className="font-medium">Replay latest check</span> on the QC Defect Agent to see the latest camera check step by step.
          Open an agent&apos;s <span className="font-medium">How it works</span> page to see the exact readings and question it would send right now, and every past run.
          {!operator && " Running an agent needs the Operator or Admin role."}
        </p>
      </section>

      {roster.error && !roster.data && (
        <Callout tone="danger" className="mt-4" title="Could not load the agents" action={<Button size="sm" onClick={() => void roster.reload()}>Retry</Button>}>
          {errorMessage(roster.error)}
        </Callout>
      )}

      {roster.loading ? (
        <div className="mt-5"><SkeletonRows rows={3} rowHeight="h-40" /></div>
      ) : groups.length === 0 && !roster.error ? (
        <div className="mt-5 surface"><EmptyState icon={<Bot size={22} />} title="No company is assigned to you, so there are no agents to show." /></div>
      ) : (
        <div className="mt-6 space-y-8" data-testid="agent-roster">
          {groups.map((g) => (
            <section key={g.key} aria-label={g.name} data-testid="agent-company" data-factory-id={g.id ?? ""}>
              <header className="flex flex-wrap items-center gap-2 mb-3">
                <Building2 size={16} className="text-fg-secondary" aria-hidden />
                <h2 className="text-[16px] leading-[24px] font-semibold text-fg-primary">{g.name}</h2>
                {g.code && <Badge tone="neutral">{g.code}</Badge>}
                <span className="text-caption text-fg-tertiary">
                  {g.agents.length + (qcViewer && g.id ? 1 : 0)} agents · {g.agents.reduce((n, a) => n + a.recentCount, 0)} findings stored
                </span>
              </header>
              <ul className="grid grid-cols-1 lg:grid-cols-2 xl:grid-cols-3 gap-4">
                {g.agents.map((a) => {
                  const key = agentKey(a);
                  return (
                    <li key={key} className="surface p-4 md:p-5 flex flex-col gap-4" data-testid="agent-card" data-agent-id={a.id}>
                      <div className="flex items-start gap-3">
                        <AgentAvatar agentId={a.id} size={40} />
                        <div className="min-w-0 flex-1">
                          <div className="flex flex-wrap items-center gap-2">
                            <h3 className="text-[15px] leading-[22px] font-semibold text-fg-primary">{a.name}</h3>
                            <Badge tone={a.status === "ready" ? "success" : "neutral"} dot>{a.status}</Badge>
                          </div>
                          <p className="mt-1 text-body text-fg-secondary">{a.purpose}</p>
                        </div>
                      </div>
                      <dl className="grid grid-cols-3 gap-2 text-caption">
                        <div className="surface-2 px-2.5 py-2"><dt className="text-fg-tertiary">Risk</dt><dd className="mt-0.5"><Badge tone={RISK_TONE[a.risk] ?? "neutral"}>{a.risk}</Badge></dd></div>
                        <div className="surface-2 px-2.5 py-2"><dt className="text-fg-tertiary">Findings</dt><dd className="mt-0.5 text-fg-primary font-medium tabular-nums">{a.tasksToday} today · {a.recentCount}</dd></div>
                        <div className="surface-2 px-2.5 py-2"><dt className="text-fg-tertiary">Last run</dt><dd className="mt-0.5 text-fg-primary font-medium">{ago(a.lastRunAt)}</dd></div>
                      </dl>
                      {a.contextSlices.length > 0 && (
                        <div>
                          <p className="eyebrow mb-1.5">Reads</p>
                          <div className="flex flex-wrap gap-1.5">
                            {agentSlices(a.contextSlices).map((s) => <span key={s} className="badge">{SLICE_LABEL[s] ?? s}</span>)}
                          </div>
                        </div>
                      )}
                      <div className="mt-auto flex items-center justify-between gap-2 pt-3 border-t border-border-subtle">
                        <Link href={agentHref(a)} className="text-caption text-accent hover:underline inline-flex items-center gap-1" data-testid="agent-how-link">
                          How it works <ArrowUpRight size={12} />
                        </Link>
                        {operator ? (
                          <RunButton agent={a} running={runningId === key} disabled={runningId !== null} onRun={() => void run(a)} />
                        ) : (
                          <span className="text-caption text-fg-tertiary" data-testid="agent-run-blocked">{t("auth.forbidden")}</span>
                        )}
                      </div>
                      {(runs[key]?.length ?? 0) > 0 && <RunResult record={runs[key][0]} />}
                    </li>
                  );
                })}
                {qcViewer && g.id && <QcAgentCard factoryId={g.id} factoryName={g.name} onReplay={(id) => setReplay({ id, factoryName: g.name })} />}
              </ul>
            </section>
          ))}
        </div>
      )}
      <RunStory story={story} onClose={closeStory} />
      <QcReplay inspectionId={replay?.id ?? null} factoryName={replay?.factoryName ?? ""} onClose={() => setReplay(null)} />
    </div>
  );
}
