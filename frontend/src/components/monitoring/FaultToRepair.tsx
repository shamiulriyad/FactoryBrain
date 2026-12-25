"use client";

// One machine on one screen: what its sensor reads now, and the four things
// that follow a fault (alert, the agent's finding, a person's decision, the
// maintenance record). Everything shown is a stored record; when nothing is
// happening it shows the machine's last fault and says when that was.

import { useEffect, useRef, useState, type ReactNode } from "react";
import Link from "next/link";
import { useRouter, useSearchParams } from "next/navigation";
import { Bell, Check, ClipboardList, FileText, Loader2, UserCheck, Wrench } from "lucide-react";
import { PageHeader } from "@/components/ui/PageHeader";
import { Button } from "@/components/ui/Button";
import { Bold } from "@/components/ui/Bold";
import { FilterSelect } from "@/components/ui/Field";
import { EmptyState } from "@/components/ui/EmptyState";
import { ErrorState, SkeletonRows } from "@/components/ui/Status";
import { useToast } from "@/components/ui/Toast";
import { BLUE, LIME, TrendLines } from "@/components/charts/kit";
import { LiveIndicator, SourceBadge } from "@/components/monitoring/shared";
import { useResource } from "@/lib/useResource";
import { useMonitoringHub } from "@/lib/useMonitoringHub";
import { useCan } from "@/lib/auth";
import { P } from "@/lib/access";
import { cn } from "@/lib/cn";
import { MON, ago, dhaka, dhakaTime, type MonitoringAlert } from "@/lib/monitoring";
import { num, type Machine, type MachineDetail, type Telemetry } from "@/lib/iot";
import { LIVE_READING_MS, faultStory, took, vibrationMachines } from "@/lib/faultStory";
import { decideApproval, type ServerApproval } from "@/services/approvals.api";

type Items<T> = { items: T[] };
const LAST_READINGS = 20;

export function FaultToRepair() {
  const router = useRouter();
  const search = useSearchParams();
  const machines = useResource<Items<Machine>>("/api/iot/machines?pageSize=500", { pollMs: 60_000 });
  // The order is fixed when the list first arrives, so the page never jumps to another machine by itself.
  const [first, setFirst] = useState<string | null>(null);
  const list = vibrationMachines(machines.data?.items ?? [], Date.now());
  const top = list[0]?.id ?? null;
  useEffect(() => { if (top) setFirst((f) => f ?? top); }, [top]);
  const machine = list.find((m) => m.id === search?.get("machine")) ?? list.find((m) => m.id === first) ?? list[0] ?? null;

  if (machines.error && !machines.data) return <div className="page"><ErrorState title="Could not load the machines" body={machines.error.message} retryLabel="Try again" onRetry={() => void machines.reload()} /></div>;
  if (!machines.data) return <div className="page"><SkeletonRows rows={8} /></div>;
  if (!machine) {
    return (
      <div className="page">
        <PageHeader eyebrow="Monitoring" title="Fault to repair" />
        <EmptyState title="No machine measures vibration yet" body="Connect a vibration sensor to a machine and its readings appear here." />
      </div>
    );
  }
  return (
    <Story key={machine.id} machine={machine}
      picker={list.length > 1 ? (
        <FilterSelect label="Machine" value={machine.id} testId="fault-machine"
          onChange={(id) => router.replace(`/app/fault-to-repair?machine=${id}`, { scroll: false })}>
          {list.map((m) => <option key={m.id} value={m.id}>{m.code} · {m.isSimulated ? "simulated" : "real sensor"}</option>)}
        </FilterSelect>
      ) : null} />
  );
}

function Story({ machine, picker }: { machine: Machine; picker: ReactNode }) {
  const toast = useToast();
  const seesApprovals = useCan(P.ApprovalsView);
  const mayDecide = useCan(P.ApprovalsDecide);
  const detail = useResource<MachineDetail>(`/api/iot/machines/${machine.id}`);
  const telemetry = useResource<Items<Telemetry>>(`/api/iot/machines/${machine.id}/telemetry?pageSize=${LAST_READINGS}`, { pollMs: 4_000 });
  const alerts = useResource<Items<MonitoringAlert>>(`/api/monitoring/alerts?machineId=${machine.id}&alertType=MACHINE_HIGH_VIBRATION&pageSize=5`, { pollMs: 6_000 });
  const approvals = useResource<Items<ServerApproval>>(seesApprovals ? "/api/approvals?status=all&agentId=maintenance-agent&limit=30" : null, { pollMs: 8_000 });
  const hub = useMonitoringHub(machine.factoryId, {
    onMachine: (_, m) => { if (m.id === machine.id) void telemetry.reload(); },
    onAlert: (_, a) => { if (a.machine?.id === machine.id) void alerts.reload(); },
    onResync: () => { void alerts.reload(); void telemetry.reload(); }
  });
  const [now, setNow] = useState(() => Date.now());
  useEffect(() => {
    const t = setInterval(() => setNow(Date.now()), 1000);
    return () => clearInterval(t);
  }, []);
  const [all, setAll] = useState(false);
  const [busy, setBusy] = useState(false);
  const deciding = useRef(false);

  const limit = detail.data?.profile.maxVibrationMmS ?? null;
  const readings = (telemetry.data?.items ?? []).filter((t) => t.vibrationMmS != null)
    .sort((a, b) => a.occurredAt.localeCompare(b.occurredAt));
  const last = readings.at(-1) ?? null;
  const value = last?.vibrationMmS ?? machine.vibrationMmS ?? null;
  const lastAt = last?.occurredAt ?? machine.lastTelemetryAt ?? null;
  const live = !!lastAt && now - new Date(lastAt).getTime() < LIVE_READING_MS;
  const over = live && limit != null && value != null && value > limit;
  const simulated = (last?.sourceType ?? machine.sourceType) === "SIMULATED";

  const story = faultStory(machine.id, alerts.data?.items ?? [], approvals.data?.items ?? [], now);
  const { alert, answer } = story;
  const since = alert ? now - new Date(alert.lastOccurredAt).getTime() : null;
  const recent = since != null && since < 15 * 60_000;
  const finding = answer?.insight ?? null;
  const sources = finding?.evidence.flatMap((e) => e.previewIds) ?? [];
  const decided = !!answer && answer.status !== "pending_approval";

  async function approve(a: ServerApproval) {
    if (deciding.current) return;
    deciding.current = true;
    setBusy(true);
    const r = await decideApproval(a.id, "approve");
    await approvals.reload();
    deciding.current = false;
    setBusy(false);
    if (r.ok) toast.push({ tone: "success", title: "Approved", description: "The draft maintenance record is ready for the technician." });
    else toast.push({ tone: "error", title: r.status === 409 ? "Already decided" : "Decision not saved", description: r.message });
  }

  return (
    <div className="page" data-testid="fault-to-repair">
      <PageHeader eyebrow={`${machine.code} · ${machine.line?.name ?? "no line"}`} title="Fault to repair"
        description="One machine, from its sensor to the repair record."
        meta={<LiveIndicator state={hub.state} lastMessageAt={hub.lastMessageAt} />} actions={picker} />

      <div className="mt-5 grid items-start gap-4 lg:grid-cols-[minmax(0,0.85fr)_minmax(0,1.15fr)]">
        <section className={cn("surface min-w-0 p-5 md:p-6", over && "!border-[var(--risk-high)]")} aria-label="Sensor reading" data-testid="fault-reading" data-over={over}>
          <div className="flex flex-wrap items-center justify-between gap-2">
            <h2 className="text-[17px] font-semibold text-fg-primary">Vibration{live ? " now" : ""}</h2>
            <SourceBadge source={simulated ? "SIMULATED" : "REAL"} className="!text-[12px]" />
          </div>
          <p className={cn("mt-3 flex items-baseline gap-2 tabular-nums", over ? "text-[var(--risk-high)]" : live ? "text-fg-primary" : "text-fg-tertiary")}>
            <span className="text-[72px] font-light leading-none tracking-[-0.03em] sm:text-[92px]" data-testid="fault-value">{num(value, 1)}</span>
            <span className="text-[20px]">mm/s</span>
          </p>
          <p className="mt-3 text-[15px] text-fg-secondary" data-testid="fault-reading-note">
            {over ? `Above the limit of ${num(limit, 0)}.` : live ? (limit != null ? `Normal. The limit is ${num(limit, 0)}.` : detail.data ? "No limit is set for this machine." : "Receiving readings.")
              : lastAt ? `The sensor is not sending now. Last reading ${ago(lastAt, now)}.` : "No reading yet."}
          </p>
          {readings.length > 1 && (
            <div className="mt-6">
              <TrendLines testId="fault-chart" height={170} unit="mm/s" caption={`Last ${readings.length} vibration readings of ${machine.code}`}
                series={[{ key: "v", label: "Vibration", color: LIME }, ...(limit != null ? [{ key: "limit", label: `Limit ${num(limit, 0)}`, color: BLUE }] : [])]}
                points={readings.map((t) => ({ key: String(t.id), label: dhaka(t.occurredAt), tick: dhakaTime(t.occurredAt).slice(0, 5), values: { v: t.vibrationMmS ?? null, limit } }))} />
            </div>
          )}
          <Link href={`${MON}/machines/${machine.id}`} className="mt-5 inline-flex min-h-10 items-center text-caption text-accent underline-offset-4 hover:underline">All data of this machine</Link>
        </section>

        <section className="surface min-w-0 p-5 md:p-6" aria-label="What happened">
          <h2 className="text-[17px] font-semibold text-fg-primary" data-testid="fault-when">
            {!alerts.data ? (alerts.error ? "Faults" : "Loading the last fault…") : !alert ? "No fault recorded on this machine" : recent ? `Fault ${ago(alert.lastOccurredAt, now)}` : `Last fault: ${dhaka(alert.lastOccurredAt)}`}
          </h2>
          {alerts.error && !alerts.data && <p className="mt-2 text-caption text-[var(--risk-high)]">Unable to load alerts. {alerts.error.message}</p>}
          {approvals.error && !approvals.data && <p className="mt-2 text-caption text-[var(--risk-high)]">Unable to load the agent&apos;s findings. {approvals.error.message}</p>}
          <ol className="mt-4" aria-live="polite">
            <Step icon={<Bell size={18} />} title="Alert" testId="alert" state={alert ? "done" : "todo"}>
              {alert ? <>{firstSentence(alert.description)} A fixed rule raised this, not AI.</>
                : <>Raised when the vibration goes above {limit != null ? `${num(limit, 0)} mm/s` : "the limit"}.</>}
            </Step>

            <Step icon={<FileText size={18} />} title="The agent reads the repair manual" testId="agent"
              state={story.agent === "answered" ? "done" : story.agent === "waiting" && seesApprovals ? "working" : "todo"}>
              {!seesApprovals ? "Your role can't see the agent's findings."
                : story.agent === "idle" ? "It starts by itself when an alert comes in."
                : story.agent === "waiting" ? `Working on it, ${took(since ?? 0)} so far. Nobody started it.`
                : story.agent === "none" ? "It gave no finding for this alert."
                : (
                  <>
                    <p>{story.answeredInMs != null ? `Answered in ${took(story.answeredInMs)}. Nobody started it.` : `Answered ${dhaka(answer?.createdAt)}.`}</p>
                    {finding && (
                      <>
                        <p id="fault-finding" className={cn("mt-2 whitespace-pre-line border-l-2 border-[var(--accent)] pl-4 leading-normal text-fg-primary", !all && "line-clamp-4")} data-testid="fault-finding"><Bold text={finding.finding} /></p>
                        <button type="button" onClick={() => setAll((v) => !v)} aria-expanded={all} aria-controls="fault-finding" className="mt-1 inline-flex min-h-9 items-center pl-4 text-caption text-accent underline-offset-4 hover:underline">
                          {all ? "Show less" : "Show the full answer"}
                        </button>
                      </>
                    )}
                    {sources.length > 0 && <p className="mt-1 text-caption" data-testid="fault-sources">Source: {sources.join(", ")}</p>}
                  </>
                )}
            </Step>

            <Step icon={<UserCheck size={18} />} title="A person decides" testId="decision" state={decided ? "done" : answer ? "working" : "todo"}>
              {!answer ? "The agent never approves its own finding."
                : answer.status === "approved" ? `Approved ${dhaka(answer.decidedAt)}.`
                : answer.status === "rejected" ? `Rejected ${dhaka(answer.decidedAt)}.`
                : (
                  <>
                    <p>{finding?.recommendation.action || "Waiting for a decision."}</p>
                    <div className="mt-3 flex flex-wrap items-center gap-x-4 gap-y-2">
                      {mayDecide && answer.riskTier !== "high" && (
                        <Button variant="primary" size="lg" onClick={() => void approve(answer)} disabled={busy} iconLeft={<Check size={16} />} data-testid="fault-approve">
                          {busy ? "Approving…" : "Approve"}
                        </Button>
                      )}
                      <Link href={`/app/approvals?focus=${encodeURIComponent(answer.insightId)}`} className="inline-flex min-h-10 items-center text-accent underline-offset-4 hover:underline">Open in Approvals</Link>
                    </div>
                  </>
                )}
            </Step>

            <Step icon={<Wrench size={18} />} title="Maintenance record" testId="record" last state={answer?.workOrder?.documentId ? "done" : "todo"}>
              {answer?.workOrder?.documentId ? (
                <Link href={`/app/documents/${answer.workOrder.documentId}`} className="inline-flex min-h-10 items-center gap-2 text-accent underline-offset-4 hover:underline" data-testid="fault-record">
                  <ClipboardList size={16} aria-hidden />Open draft {answer.workOrder.reference}
                </Link>
              ) : answer?.workOrder?.error ? <span className="text-[var(--risk-high)]">{answer.workOrder.error}</span>
                : answer?.status === "rejected" ? "Not created, because the finding was rejected."
                : "Approving creates a draft. The technician completes it."}
            </Step>
          </ol>
        </section>
      </div>
    </div>
  );
}

/** "Vibration 97.8 mm/s above the limit 12.0 mm/s." from the alert's longer description. */
function firstSentence(text: string): string {
  const end = text.search(/\.\s/);
  return end < 0 ? text : text.slice(0, end + 1);
}

function Step({ icon, title, state, last, testId, children }: {
  icon: ReactNode; title: string; state: "todo" | "working" | "done"; last?: boolean; testId: string; children: ReactNode;
}) {
  return (
    <li className={cn("relative pl-14", !last && "pb-5")} data-testid={`fault-step-${testId}`} data-state={state}>
      {!last && <span aria-hidden className={cn("absolute bottom-0 left-[19px] top-11 w-px", state === "done" ? "bg-[var(--accent)]" : "bg-border-subtle")} />}
      <span aria-hidden className={cn("absolute left-0 top-0 inline-flex size-10 items-center justify-center rounded-full border",
        state === "done" ? "border-transparent bg-accent text-[var(--accent-fg-on-bg)]" : state === "working" ? "border-[var(--accent)] text-accent" : "border-border-subtle text-fg-tertiary")}>
        {state === "done" ? <Check size={18} /> : state === "working" && testId === "agent" ? <Loader2 size={18} className="motion-safe:animate-spin" /> : icon}
      </span>
      <h3 className={cn("pt-1.5 text-[17px] font-semibold", state === "todo" ? "text-fg-secondary" : "text-fg-primary")}>{title}</h3>
      <div className="mt-1 text-[15px] text-fg-secondary">{children}</div>
    </li>
  );
}
