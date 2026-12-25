// One machine fault, from the sensor to the repair order, put together from the
// records the platform already keeps: the vibration alert, the maintenance
// agent's finding for that machine and the decision on it.

import type { MonitoringAlert } from "@/lib/monitoring";
import type { Machine } from "@/lib/iot";
import type { ServerApproval } from "@/services/approvals.api";

const MINUTE = 60_000;
/** A reading older than this is no longer "now" (a phone's readings arrive about every 10 seconds). */
export const LIVE_READING_MS = 45_000;
/** The agent answers within about a minute; after this long without an answer the page stops saying it is working. */
export const AGENT_WAIT_MS = 5 * MINUTE;
/** The agent looks at one machine at most every 30 minutes, so a fault this soon after an answer keeps that answer. */
export const SAME_FAULT_MS = 30 * MINUTE;

const time = (iso: string | null | undefined) => (iso ? new Date(iso).getTime() : 0);

/** Machine findings carry their machine and event in the id: ins-mc-{machine}-{event}, without dashes. */
export function machineOfFinding(insightId: string): string | null {
  return /^ins-mc-([0-9a-f]{32})-/.exec(insightId)?.[1] ?? null;
}

export type FaultStory = {
  alert: MonitoringAlert | null;
  answer: ServerApproval | null;
  /** From the alert to the finding, when the finding was written for this alert. */
  answeredInMs: number | null;
  /** waiting = the agent should be working on it now; none = it gave no finding for this alert. */
  agent: "idle" | "waiting" | "answered" | "none";
};

export function faultStory(machineId: string, alerts: MonitoringAlert[], approvals: ServerApproval[], now: number): FaultStory {
  const alert = alerts
    .filter((a) => a.alertType === "MACHINE_HIGH_VIBRATION" && a.machine?.id === machineId)
    .sort((a, b) => time(b.lastOccurredAt) - time(a.lastOccurredAt))[0] ?? null;
  if (!alert) return { alert: null, answer: null, answeredInMs: null, agent: "idle" };

  const machine = machineId.replace(/-/g, "").toLowerCase();
  const newest = approvals
    .filter((a) => machineOfFinding(a.insightId) === machine)
    .sort((a, b) => time(b.createdAt) - time(a.createdAt))[0] ?? null;
  const raised = time(alert.lastOccurredAt);
  const written = time(newest?.createdAt);
  // A finding from an earlier fault is not this one's answer, even when the alert was never closed in between.
  if (!newest || raised - written > SAME_FAULT_MS) {
    return { alert, answer: null, answeredInMs: null, agent: now - raised < AGENT_WAIT_MS ? "waiting" : "none" };
  }
  const start = written >= raised ? raised : time(alert.firstOccurredAt);
  const took = written - start;
  return { alert, answer: newest, answeredInMs: took >= 0 && took < AGENT_WAIT_MS * 2 ? took : null, agent: "answered" };
}

/** Machines that measure vibration: real sensors before simulated, then the ones sending now, then the latest. */
export function vibrationMachines(machines: Machine[], now: number): Machine[] {
  const live = (m: Machine) => (now - time(m.lastTelemetryAt) < LIVE_READING_MS * 2 ? 1 : 0);
  const real = (m: Machine) => (m.isSimulated ? 0 : 1);
  return machines
    .filter((m) => m.vibrationMmS != null)
    .sort((a, b) => real(b) - real(a) || live(b) - live(a) || time(b.lastTelemetryAt) - time(a.lastTelemetryAt));
}

/** "43 s", "1 min 12 s". */
export function took(ms: number): string {
  const s = Math.max(1, Math.round(ms / 1000));
  return s < 60 ? `${s} s` : `${Math.floor(s / 60)} min${s % 60 ? ` ${s % 60} s` : ""}`;
}
