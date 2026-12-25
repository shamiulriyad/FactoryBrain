"use client";

// Building blocks of the central monitoring pages: section tabs, the
// SIMULATED / REAL labels, status badges, the live-connection indicator, the
// event list and the alert action dialog. Times are shown in Dhaka time.

import Link from "next/link";
import { usePathname } from "next/navigation";
import { useState, type ReactNode } from "react";
import { AlertTriangle, Bell, Box, Cctv, CircleDot, Cpu, FlaskConical, HelpCircle, PersonStanding, Radio, ScanLine, Scissors, ShieldCheck, Signal, WifiOff } from "lucide-react";
import { Badge } from "@/components/ui/Badge";
import { Button } from "@/components/ui/Button";
import { Modal } from "@/components/ui/Modal";
import { Field, Select, TextArea } from "@/components/ui/Field";
import { Callout } from "@/components/ui/Callout";
import { useToast } from "@/components/ui/Toast";
import { useCan } from "@/lib/auth";
import { P } from "@/lib/access";
import { apiJson, errorMessage } from "@/lib/api";
import { cn } from "@/lib/cn";
import type { LiveState } from "@/lib/useMonitoringHub";
import { ActivityBadge } from "@/components/monitoring/activity";
import {
  ALERT_STATUS_LABEL, ALERT_STATUS_TONE, ALERT_TYPE_LABEL, CONNECTION_TONE, ESCALATION_TARGETS, EVENT_TYPE_LABEL, MON, RESOLUTION_LABEL,
  SEVERITY_TONE, ago, dhaka, dhakaTime, isActivityEvent, isGarmentEvent, payloadString,
  type MonitoringAlert, type MonitoringAlertDetail, type MonitoringEvent
} from "@/lib/monitoring";

// ─── Section tabs ─────────────────────────────────────────────────────────

const SECTIONS: { href: string; label: string; perms: string[]; exact?: boolean }[] = [
  { href: MON, label: "Monitoring room", perms: [P.MonitoringView, P.DevicesView], exact: true },
  { href: `${MON}/cameras`, label: "Cameras", perms: [P.MonitoringView, P.CamerasView] },
  { href: `${MON}/video-test`, label: "Video test", perms: [P.MonitoringView] },
  { href: `${MON}/activity`, label: "Activity", perms: [P.MonitoringView] },
  { href: `${MON}/identity`, label: "Identity", perms: [P.MonitoringView] },
  { href: `${MON}/machines`, label: "Machines", perms: [P.MonitoringView, P.DevicesView, P.ProductionView] },
  { href: `${MON}/events`, label: "Event timeline", perms: [P.MonitoringView, P.DevicesView] },
  { href: `${MON}/alerts`, label: "Alerts", perms: [P.MonitoringView, P.DevicesView] },
  { href: `${MON}/devices`, label: "Device health", perms: [P.DevicesView] },
  { href: `${MON}/simulator`, label: "Simulator", perms: [P.MonitoringSimulate] }
];

function SectionLink({ s, active }: { s: (typeof SECTIONS)[number]; active: boolean }) {
  const allowed = useCan(...s.perms);
  if (!allowed) return null;
  return (
    <Link href={s.href} aria-current={active ? "page" : undefined}
      className={cn("px-3 h-9 inline-flex items-center whitespace-nowrap text-caption border-b-2 -mb-px",
        active ? "border-[var(--accent)] text-fg-primary font-medium" : "border-transparent text-fg-secondary hover:text-fg-primary")}>
      {s.label}
    </Link>
  );
}

export function MonitoringTabs({ className }: { className?: string }) {
  const pathname = usePathname() ?? "";
  return (
    <nav aria-label="Monitoring sections" className={cn("flex items-center gap-1 border-b border-border-subtle overflow-x-auto", className)} data-testid="monitoring-tabs">
      {SECTIONS.map((s) => (
        <SectionLink key={s.href} s={s} active={s.exact ? pathname === s.href : pathname === s.href || pathname.startsWith(s.href + "/")} />
      ))}
    </nav>
  );
}

// ─── Labels ───────────────────────────────────────────────────────────────

/** SIMULATED (amber, flask) or REAL: a quiet label, always shown on events and alerts. */
export function SourceBadge({ source, className }: { source: string; className?: string }) {
  if (source === "SIMULATED")
    return (
      <span className={cn("inline-flex items-center gap-1 text-[10px] font-medium uppercase tracking-wide text-[var(--risk-medium)] opacity-80 light:opacity-100 shrink-0", className)}
        title="From the monitoring simulator or a video test: not a live camera or real equipment" data-testid="source-simulated">
        <FlaskConical size={10} aria-hidden /> Simulated
      </span>
    );
  return (
    <span className={cn("inline-flex items-center gap-1 text-[10px] font-medium uppercase tracking-wide text-fg-tertiary shrink-0", className)}
      title="From real equipment or a real producer" data-testid="source-real">
      <Radio size={10} aria-hidden /> Real
    </span>
  );
}

export function SeverityBadge({ severity }: { severity: string }) {
  return <Badge tone={SEVERITY_TONE[severity] ?? "neutral"} dot>{severity}</Badge>;
}

export function AlertStatusBadge({ status }: { status: string }) {
  return <Badge tone={ALERT_STATUS_TONE[status] ?? "neutral"} testId={`alert-status-${status}`}>{ALERT_STATUS_LABEL[status] ?? status}</Badge>;
}

export function ConnectionBadge({ status, label, simulated }: { status: string; label?: string; simulated?: boolean }) {
  const text = status === "ONLINE" ? "Online" : status === "OFFLINE" ? "Offline" : status === "INACTIVE" ? "Deactivated" : status === "MAINTENANCE" ? "Maintenance" : "Unknown";
  return (
    <span className="inline-flex items-center gap-1.5">
      <Badge tone={CONNECTION_TONE[status] ?? "neutral"} dot><span title={label}>{text}</span></Badge>
      {simulated && <SourceBadge source="SIMULATED" />}
    </span>
  );
}

const SEVERITY_DOT: Record<string, string> = {
  CRITICAL: "bg-[var(--risk-high)]",
  WARNING: "bg-[var(--risk-medium)]",
  INFO: "bg-[var(--fg-tertiary,#94a3b8)]"
};

function EventIcon({ type }: { type: string }) {
  const cls = "text-fg-tertiary shrink-0";
  switch (type) {
    case "CAMERA_STATUS_CHANGED": return <Cctv size={14} className={cls} aria-hidden />;
    case "DEVICE_STATUS_CHANGED": return <Cpu size={14} className={cls} aria-hidden />;
    case "MODEL_STATUS_CHANGED": return <Box size={14} className={cls} aria-hidden />;
    case "UNCERTAIN_DETECTION": return <AlertTriangle size={14} className="text-[var(--risk-medium)] shrink-0" aria-hidden />;
    case "ACTIVITY_CLASSIFIED":
    case "ACTIVITY_STATE_CHANGED": return <PersonStanding size={14} className={cls} aria-hidden />;
    case "ACTIVITY_UNCERTAIN":
    case "GARMENT_ACTIVITY_UNCERTAIN": return <HelpCircle size={14} className="text-fg-tertiary shrink-0" aria-hidden />;
    case "GARMENT_ACTIVITY_CLASSIFIED":
    case "GARMENT_ACTIVITY_CHANGED": return <Scissors size={14} className={cls} aria-hidden />;
    case "ZONE_ENTERED":
    case "ZONE_EXITED": return <ScanLine size={14} className={cls} aria-hidden />;
    default: return <CircleDot size={14} className={cls} aria-hidden />;
  }
}

// ─── Live indicator ───────────────────────────────────────────────────────

const LIVE_TEXT: Record<LiveState, string> = {
  connecting: "Connecting…",
  live: "Live",
  reconnecting: "Reconnecting…",
  offline: "Offline: retrying",
  denied: "Live updates not allowed",
  off: "Live updates off"
};

export function LiveIndicator({ state, lastMessageAt, className }: { state: LiveState; lastMessageAt?: Date | null; className?: string }) {
  const tone = state === "live" ? "text-[var(--risk-low,#16a34a)]" : state === "reconnecting" || state === "connecting" ? "text-[var(--risk-medium)]" : "text-fg-tertiary";
  return (
    <span className={cn("inline-flex items-center gap-1.5 text-caption", tone, className)} role="status" aria-live="polite" data-testid="live-indicator" data-state={state}>
      {state === "live" ? (
        <span className="relative flex h-2.5 w-2.5" aria-hidden>
          <span className="absolute inline-flex h-full w-full rounded-full bg-current opacity-50 motion-safe:animate-ping" />
          <span className="relative inline-flex h-2.5 w-2.5 rounded-full bg-current" />
        </span>
      ) : state === "offline" || state === "denied" ? <WifiOff size={13} aria-hidden /> : <Signal size={13} aria-hidden />}
      {LIVE_TEXT[state]}
      {state === "live" && lastMessageAt && <span className="text-fg-tertiary">· last update {dhakaTime(lastMessageAt.toISOString())}</span>}
    </span>
  );
}

// ─── Events ───────────────────────────────────────────────────────────────

export function eventWhere(e: MonitoringEvent): string {
  return [e.factoryCode, e.line?.name, e.camera?.code ?? e.device?.code, e.zone ? `zone ${e.zone.name}` : null].filter(Boolean).join(" · ");
}

/** A compact, scannable list of events (newest first). */
export function EventList({ rows, onOpen, highlight, empty, testId, dense, activityByTrack }: {
  rows: MonitoringEvent[];
  onOpen?: (e: MonitoringEvent) => void;
  highlight?: Set<string>;
  empty?: ReactNode;
  testId?: string;
  dense?: boolean;
  /** Latest predicted activity per temporary track id, shown beside the track on its other events. */
  activityByTrack?: Map<string, { activity: string; confidence?: number | null }>;
}) {
  if (rows.length === 0) return <>{empty ?? <p className="px-4 py-6 text-caption text-fg-tertiary">No events yet.</p>}</>;
  return (
    <ul className="divide-y divide-border-subtle" data-testid={testId}>
      {rows.map((e) => {
        const status = payloadString(e, "toStatus");
        const body = (
          <>
            <span className={cn("mt-1.5 h-2 w-2 rounded-full shrink-0", SEVERITY_DOT[e.severity])} aria-hidden />
            <div className="min-w-0 flex-1">
              <div className="flex flex-wrap items-center gap-x-2 gap-y-1">
                <EventIcon type={e.eventType} />
                <span className="text-body font-medium text-fg-primary">{EVENT_TYPE_LABEL[e.eventType] ?? e.eventType}</span>
                {status && <Badge tone={status === "OFFLINE" || status === "ERROR" ? "danger" : status === "ONLINE" || status === "READY" ? "success" : "neutral"}>{status}</Badge>}
                {isActivityEvent(e.eventType) && payloadString(e, "activity") && (
                  <ActivityBadge activity={payloadString(e, "activity")!} previous={payloadString(e, "previousActivity")} reason={payloadString(e, "reason")}
                    garment={isGarmentEvent(e.eventType)} />
                )}
                <SourceBadge source={e.sourceType} />
                {e.trackId && <span className="font-mono text-caption text-fg-secondary" title="Temporary camera-local track number: not a worker identity">track {e.trackId}</span>}
                {e.trackId && !isActivityEvent(e.eventType) && activityByTrack?.get(e.trackId) && (
                  <ActivityBadge activity={activityByTrack.get(e.trackId)!.activity} confidence={activityByTrack.get(e.trackId)!.confidence} />
                )}
                {e.verifiedWorker && <Badge tone="accent" title="Identity verified by RFID card">{e.verifiedWorker.code}</Badge>}
                {e.confidence != null && <span className="text-caption text-fg-tertiary">conf {e.confidence.toFixed(2)}</span>}
              </div>
              {!dense && <p className="text-caption text-fg-secondary truncate">{eventWhere(e)}</p>}
            </div>
            <time className="text-caption text-fg-tertiary tabular-nums whitespace-nowrap" dateTime={e.occurredAt} title={dhaka(e.occurredAt) + " (Dhaka)"}>{dhakaTime(e.occurredAt)}</time>
          </>
        );
        const cls = cn("flex items-start gap-3 px-4 py-2.5 w-full text-left", highlight?.has(e.id) && "bg-[var(--accent-soft)] transition-colors duration-1000");
        return (
          <li key={e.id} data-testid="event-row" data-source={e.sourceType}>
            {onOpen ? <button type="button" className={cn(cls, "hover:bg-surface-2")} onClick={() => onOpen(e)}>{body}</button> : <div className={cls}>{body}</div>}
          </li>
        );
      })}
    </ul>
  );
}

// ─── Alerts ───────────────────────────────────────────────────────────────

export function alertWhere(a: MonitoringAlert): string {
  return [a.factoryCode, a.line?.name, a.camera?.code ?? a.device?.code, a.zone ? `zone ${a.zone.name}` : null].filter(Boolean).join(" · ");
}

export function AlertRow({ a, compact }: { a: MonitoringAlert; compact?: boolean }) {
  const hot = a.severity === "CRITICAL" || a.severity === "HIGH";
  // Simulated alert titles start with "SIMULATED · "; the quiet label below says so already.
  const title = a.sourceType === "SIMULATED" ? a.title.replace(/^SIMULATED\s*·\s*/i, "") : a.title;
  return (
    <Link href={`${MON}/alerts/${a.id}`} className="flex items-start gap-3 px-4 py-3 hover:bg-surface-2" data-testid="alert-row" data-status={a.status}>
      <Bell size={15} className={cn("mt-0.5 shrink-0", hot ? "text-[var(--risk-high)]" : "text-fg-tertiary")} aria-hidden />
      <div className="min-w-0 flex-1">
        <p className="text-body text-fg-primary">{title}</p>
        <div className="mt-1 flex flex-wrap items-center gap-x-2 gap-y-1">
          <SeverityBadge severity={a.severity} />
          <AlertStatusBadge status={a.status} />
          <span className="font-mono text-[11px] text-fg-tertiary">{a.code}</span>
          {a.occurrenceCount > 1 && <span className="text-[11px] tabular-nums text-fg-tertiary" title={`Happened ${a.occurrenceCount} times`}>×{a.occurrenceCount}</span>}
          <SourceBadge source={a.sourceType} />
        </div>
        {!compact && <p className="mt-0.5 text-caption text-fg-secondary">{ALERT_TYPE_LABEL[a.alertType] ?? a.alertType} · {alertWhere(a)}</p>}
      </div>
      <span className="text-caption text-fg-tertiary whitespace-nowrap" title={dhaka(a.lastOccurredAt) + " (Dhaka)"}>{ago(a.lastOccurredAt)}</span>
    </Link>
  );
}

export type AlertAction = "acknowledge" | "escalate" | "resolve" | "dismiss";

const ACTION_TITLE: Record<AlertAction, string> = {
  acknowledge: "Acknowledge alert",
  escalate: "Escalate alert",
  resolve: "Resolve alert",
  dismiss: "Dismiss alert"
};

/**
 * The confirmation dialog for one alert action. The server checks the state,
 * the permission and (via expectedVersion) that nobody changed it meanwhile.
 */
export function AlertActionDialog({ alert, action, onClose, onDone }: {
  alert: MonitoringAlert | null;
  action: AlertAction | null;
  onClose: () => void;
  onDone: (d: MonitoringAlertDetail) => void;
}) {
  const toast = useToast();
  const [note, setNote] = useState("");
  const [role, setRole] = useState("FactoryManager");
  const [code, setCode] = useState("ISSUE_FIXED");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const open = !!alert && !!action;

  function close() {
    setNote("");
    setError(null);
    onClose();
  }

  async function submit() {
    if (!alert || !action) return;
    setBusy(true);
    setError(null);
    const body =
      action === "acknowledge" ? { note: note || null, expectedVersion: alert.version }
      : action === "escalate" ? { toRole: role, reason: note, expectedVersion: alert.version }
      : action === "resolve" ? { resolutionCode: code, note, expectedVersion: alert.version }
      : { reason: note, expectedVersion: alert.version };
    try {
      const d = await apiJson<MonitoringAlertDetail>(`/api/monitoring/alerts/${alert.id}/${action}`, { method: "POST", body });
      toast.push({ tone: "success", title: `${alert.code}: ${ALERT_STATUS_LABEL[d.alert.status] ?? d.alert.status}` });
      setNote("");
      onDone(d);
    } catch (e) {
      setError(errorMessage(e));
    } finally {
      setBusy(false);
    }
  }

  const needsNote = action === "escalate" || action === "resolve" || action === "dismiss";
  const noteOk = !needsNote || (action === "dismiss" ? note.trim().length >= 5 : note.trim().length > 0);
  return (
    <Modal open={open} onClose={close} locked={busy} title={action ? ACTION_TITLE[action] : ""}
      description={alert ? `${alert.code} · ${alert.title}` : undefined} testId="alert-action-dialog"
      footer={
        <>
          <Button variant="ghost" onClick={close} disabled={busy}>Cancel</Button>
          <Button variant={action === "dismiss" ? "danger" : "primary"} onClick={() => void submit()} disabled={busy || !noteOk} data-testid="alert-action-confirm">
            {busy ? "Saving…" : action ? ACTION_TITLE[action].replace(" alert", "") : ""}
          </Button>
        </>
      }>
      <div className="space-y-4">
        {alert?.isSimulated && <Callout tone="warning">This alert comes from SIMULATED data. Acting on it is recorded like any other action.</Callout>}
        {action === "escalate" && (
          <Field label="Escalate to">
            {(ids) => (
              <Select id={ids.id} value={role} onChange={(e) => setRole(e.target.value)} data-testid="escalate-role">
                {ESCALATION_TARGETS.map((t) => <option key={t.id} value={t.id}>{t.label}</option>)}
              </Select>
            )}
          </Field>
        )}
        {action === "resolve" && (
          <Field label="Resolution">
            {(ids) => (
              <Select id={ids.id} value={code} onChange={(e) => setCode(e.target.value)} data-testid="resolve-code">
                {Object.entries(RESOLUTION_LABEL).map(([k, v]) => <option key={k} value={k}>{v}</option>)}
              </Select>
            )}
          </Field>
        )}
        <Field label={action === "acknowledge" ? "Note (optional)" : action === "escalate" ? "Why escalate?" : action === "resolve" ? "What was found and done?" : "Why dismiss it? (at least 5 characters)"}>
          {(ids) => <TextArea id={ids.id} rows={3} maxLength={1000} value={note} onChange={(e) => setNote(e.target.value)} data-testid="alert-action-note" />}
        </Field>
        {action === "dismiss" && <p className="text-caption text-fg-tertiary">Dismissing closes the alert without action. The reason is kept in its history and the audit log.</p>}
        <p className="text-caption text-fg-tertiary flex items-center gap-1.5"><ShieldCheck size={12} aria-hidden /> Alerts never change pay, attendance or discipline by themselves.</p>
        {error && <Callout tone="danger">{error}</Callout>}
      </div>
    </Modal>
  );
}

/** The action buttons an alert currently allows this user. */
export function AlertActionButtons({ a, onAction, size = "sm" }: { a: MonitoringAlert; onAction: (action: AlertAction) => void; size?: "sm" | "md" }) {
  const any = a.can.acknowledge || a.can.escalate || a.can.resolve || a.can.dismiss;
  if (!any) return null;
  return (
    <div className="flex flex-wrap gap-2" data-testid="alert-actions">
      {a.can.acknowledge && <Button size={size} variant="primary" onClick={() => onAction("acknowledge")} data-testid="alert-acknowledge">Acknowledge</Button>}
      {a.can.resolve && <Button size={size} variant="primary" onClick={() => onAction("resolve")} data-testid="alert-resolve">Resolve</Button>}
      {a.can.escalate && <Button size={size} variant="secondary" onClick={() => onAction("escalate")} data-testid="alert-escalate">Escalate</Button>}
      {a.can.dismiss && <Button size={size} variant="ghost" onClick={() => onAction("dismiss")} data-testid="alert-dismiss">Dismiss</Button>}
    </div>
  );
}

/** Merge pushed events into a list: newest first, no duplicates, capped. */
export function mergeEvents(list: MonitoringEvent[], incoming: MonitoringEvent, cap = 100): MonitoringEvent[] {
  if (list.some((e) => e.id === incoming.id)) return list;
  return [incoming, ...list].sort((a, b) => b.occurredAt.localeCompare(a.occurredAt)).slice(0, cap);
}
