"use client";

// Central monitoring room: equipment status, active alerts, the live event
// feed and the state of every production line in scope, updated in real time
// over SignalR. Filters live in the URL. Only data the signed-in user may see
// is ever sent by the API or the hub. No AI results: computer vision is not
// connected yet, so vision events here are SIMULATED or come from producers
// using the ingestion API. With the computer-vision service running, vision
// events are REAL (producer CV_SERVICE) and include predicted activity.

import Link from "next/link";
import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import { Bell, Cctv, Cpu, Activity, ArrowRight, Factory as FactoryIcon, Film, Filter, FlaskConical, Fingerprint, PersonStanding, X } from "lucide-react";
import { RequirePermission } from "@/components/auth/RequireRole";
import { PageHeader } from "@/components/ui/PageHeader";
import { Panel } from "@/components/ui/Panel";
import { Button } from "@/components/ui/Button";
import { Callout } from "@/components/ui/Callout";
import { FilterSelect } from "@/components/ui/Field";
import { Input } from "@/components/ui/Input";
import { ErrorState, SkeletonRows } from "@/components/ui/Status";
import { useFactoryOrg, useMyFactories } from "@/components/workers/shared";
import { useQueryState } from "@/components/attendance/shared";
import { AlertRow, EventList, LiveIndicator, MonitoringTabs, SeverityBadge, mergeEvents } from "@/components/monitoring/shared";
import { BLUE, ChartCard, Columns, LIME, PartsBar, RangeToggle, TrendLines, dhakaBucketLabels } from "@/components/charts/kit";
import type { IdentityOverview } from "@/lib/identity";
import type { MachineOverview } from "@/lib/iot";
import { useCan } from "@/lib/auth";
import { useResource } from "@/lib/useResource";
import { useMonitoringHub } from "@/lib/useMonitoringHub";
import { P } from "@/lib/access";
import { cn } from "@/lib/cn";
import {
  ACTIVITY_LABEL, AI_NOT_CONNECTED, ALERT_STATUS_LABEL, EVENT_TYPES, EVENT_TYPE_LABEL, LINE_STATUS_LABEL, MON, activityColor, dhaka, dhakaInputToIso, isActivityEvent, qs,
  type LineStatus, type MonitoringActivity, type MonitoringCamera, type MonitoringEvent, type MonitoringOverview
} from "@/lib/monitoring";

export default function MonitoringRoomPage() {
  return (
    <RequirePermission perms={[P.MonitoringView, P.DevicesView]} what="Central monitoring room">
      <Room />
    </RequirePermission>
  );
}

/** The chart's time ranges; 24 h is the API's default (no parameter). */
const RANGES = [
  { value: "6h", label: "6H", hours: 6 },
  { value: "24h", label: "24H", hours: 24 },
  { value: "3d", label: "3D", hours: 72 },
  { value: "7d", label: "7D", hours: 168 }
] as const;
type RangeKey = (typeof RANGES)[number]["value"];

function Room() {
  const q = useQueryState(MON);
  const { factories } = useMyFactories();
  const factory = q.get("factory");
  const filters = {
    factoryId: factory, departmentId: q.get("department"), floorId: q.get("floor"), lineId: q.get("line"), cameraId: q.get("camera"),
    eventType: q.get("type"), alertStatus: q.get("alerts"), from: dhakaInputToIso(q.get("from")), to: dhakaInputToIso(q.get("to")),
    hours: q.get("from") ? null : RANGES.find((r) => r.value === q.get("range"))?.hours ?? null
  };
  const path = `/api/monitoring/overview${qs(filters)}`;
  const overview = useResource<MonitoringOverview>(path, { pollMs: 60_000 });
  const org = useFactoryOrg(factory || null);
  const cameras = useResource<MonitoringCamera[]>(factory ? `/api/monitoring/cameras?factoryId=${factory}` : null);
  const [showFilters, setShowFilters] = useState(false);
  const [feed, setFeed] = useState<MonitoringEvent[]>([]);
  const [fresh, setFresh] = useState<Set<string>>(new Set());
  const o = overview.data;

  useEffect(() => { if (o) setFeed(o.recentEvents); }, [o]);

  // Counts change with every alert and status message: refetch, but at most every 2 s.
  const pending = useRef<ReturnType<typeof setTimeout> | null>(null);
  const reloadSoon = useCallback(() => {
    if (pending.current) return;
    pending.current = setTimeout(() => { pending.current = null; void overview.reload(); }, 2000);
  }, [overview]);
  useEffect(() => () => { if (pending.current) clearTimeout(pending.current); }, []);

  const matches = useCallback((e: MonitoringEvent) =>
    (!filters.departmentId) && (!filters.floorId) // department / floor aren't on pushed events' summary: refetch instead
    && (!filters.lineId || e.line?.id === filters.lineId)
    && (!filters.cameraId || e.camera?.id === filters.cameraId)
    && (!filters.eventType || e.eventType === filters.eventType)
    && (!filters.to), [filters.departmentId, filters.floorId, filters.lineId, filters.cameraId, filters.eventType, filters.to]);

  const [activityKey, setActivityKey] = useState(0);
  const [machineKey, setMachineKey] = useState(0);
  const canTestVideo = useCan(P.MonitoringView);
  const canSeeMachines = useCan(P.MonitoringView, P.DevicesView, P.ProductionView);
  const hub = useMonitoringHub(factory || null, {
    onEvent: (e) => {
      if (isActivityEvent(e.eventType) || e.eventType === "PERSON_LOST" || e.eventType === "ZONE_ENTERED") setActivityKey((k) => k + 1);
      if (matches(e)) {
        setFeed((cur) => mergeEvents(cur, e, 40));
        setFresh((cur) => new Set(cur).add(e.id));
        setTimeout(() => setFresh((cur) => { const n = new Set(cur); n.delete(e.id); return n; }), 4000);
      } else if (filters.departmentId || filters.floorId) reloadSoon();
      if (e.category === "SYSTEM") reloadSoon();
    },
    onAlert: () => reloadSoon(),
    onIdentity: () => setActivityKey((k) => k + 1),
    onMachine: () => setMachineKey((k) => k + 1),
    onProduction: () => setMachineKey((k) => k + 1),
    onCameraStatus: () => reloadSoon(),
    onDeviceStatus: () => reloadSoon(),
    onResync: () => void overview.reload()
  });

  const activeFilters = Object.entries({ department: filters.departmentId, floor: filters.floorId, line: filters.lineId, camera: filters.cameraId,
    type: filters.eventType, alerts: q.get("alerts"), from: q.get("from"), to: q.get("to") }).filter(([, v]) => v).length;
  const range: RangeKey | null = q.get("from") || q.get("to") ? null : ((RANGES.find((r) => r.value === q.get("range"))?.value) ?? "24h");
  const rangeText = range ? `last ${RANGES.find((r) => r.value === range)!.label.toLowerCase().replace("h", " h").replace("d", " days")}` : "the chosen range";
  const allSimulated = !!o && o.events.inRange > 0 && o.events.realInRange === 0 && o.alerts.real === 0;

  return (
    <div className="page" data-testid="monitoring-room">
      <PageHeader
        eyebrow="Central monitoring"
        title="Monitoring room"
        description="Cameras, devices, alerts and events across the factories and lines you are responsible for, as they happen."
        meta={<LiveIndicator state={hub.state} lastMessageAt={hub.lastMessageAt} />}
        actions={
          <div className="flex flex-wrap items-center gap-2">
            {factories && factories.length > 1 && (
              <FilterSelect label="Factory" value={factory} onChange={(v) => q.set({ factory: v || null, department: null, floor: null, line: null, camera: null })} testId="room-factory">
                <option value="">All my factories</option>
                {factories.map((f) => <option key={f.id} value={f.id}>{f.code} · {f.name}</option>)}
              </FilterSelect>
            )}
            {canTestVideo && (
              <Link href={`${MON}/video-test`} className="inline-flex h-8 items-center gap-1.5 px-2 text-caption text-[var(--accent)]" data-testid="room-video-test">
                <Film size={13} aria-hidden /> Test with a video
              </Link>
            )}
            <Button size="sm" variant={showFilters || activeFilters ? "secondary" : "ghost"} iconLeft={<Filter size={13} />} onClick={() => setShowFilters((s) => !s)} data-testid="room-filters-toggle">
              Filters{activeFilters ? ` (${activeFilters})` : ""}
            </Button>
          </div>
        }
      />
      <MonitoringTabs className="mb-5" />

      {showFilters && (
        <Panel className="mb-4" testId="room-filters">
          <div className="p-4 grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
            <FilterSelect label="Department" value={q.get("department")} onChange={(v) => q.set({ department: v || null })}>
              <option value="">{factory ? "All" : "Choose a factory"}</option>
              {(org.departments.data ?? []).map((d) => <option key={d.id} value={d.id}>{d.name}</option>)}
            </FilterSelect>
            <FilterSelect label="Floor" value={q.get("floor")} onChange={(v) => q.set({ floor: v || null })}>
              <option value="">{factory ? "All" : "Choose a factory"}</option>
              {(org.floors.data ?? []).map((f) => <option key={f.id} value={f.id}>{f.name}</option>)}
            </FilterSelect>
            <FilterSelect label="Line" value={q.get("line")} onChange={(v) => q.set({ line: v || null })}>
              <option value="">All</option>
              {(org.lines.data ?? o?.lines.map((l) => ({ id: l.lineId, name: l.lineName })) ?? []).map((l) => <option key={l.id} value={l.id}>{l.name}</option>)}
            </FilterSelect>
            <FilterSelect label="Camera" value={q.get("camera")} onChange={(v) => q.set({ camera: v || null })}>
              <option value="">{factory ? "All" : "Choose a factory"}</option>
              {(cameras.data ?? []).map((c) => <option key={c.id} value={c.id}>{c.code} · {c.name}</option>)}
            </FilterSelect>
            <FilterSelect label="Event type" value={q.get("type")} onChange={(v) => q.set({ type: v || null })}>
              <option value="">All</option>
              {EVENT_TYPES.map((t) => <option key={t} value={t}>{EVENT_TYPE_LABEL[t]}</option>)}
            </FilterSelect>
            <FilterSelect label="Alerts" value={q.get("alerts")} onChange={(v) => q.set({ alerts: v || null })}>
              <option value="">Active</option>
              {["OPEN", "ACKNOWLEDGED", "ESCALATED", "RESOLVED", "DISMISSED"].map((s) => <option key={s} value={s}>{ALERT_STATUS_LABEL[s]}</option>)}
            </FilterSelect>
            <label className="flex items-center gap-2 text-caption text-fg-tertiary">From
              <Input type="datetime-local" value={q.get("from")} onChange={(e) => q.set({ from: e.target.value || null, range: null })} aria-label="From (Dhaka time)" />
            </label>
            <label className="flex items-center gap-2 text-caption text-fg-tertiary">To
              <Input type="datetime-local" value={q.get("to")} onChange={(e) => q.set({ to: e.target.value || null, range: null })} aria-label="To (Dhaka time)" />
            </label>
          </div>
          <div className="px-4 pb-3 flex items-center justify-between text-caption text-fg-tertiary">
            <span>Times are Dhaka time (UTC+6). Without a range, the chart&apos;s range (24 hours unless you pick another) is used.</span>
            {activeFilters > 0 && (
              <Button size="sm" variant="ghost" iconLeft={<X size={12} />} onClick={() => q.set({ department: null, floor: null, line: null, camera: null, type: null, alerts: null, from: null, to: null })}>
                Clear filters
              </Button>
            )}
          </div>
        </Panel>
      )}

      {overview.error && !o ? (
        <ErrorState retryLabel="Try again" title="Could not load the monitoring room" body={overview.error.message} onRetry={() => void overview.reload()} />
      ) : !o ? (
        <SkeletonRows rows={6} />
      ) : (
        <div className="space-y-4">
          {allSimulated && (
            <p className="flex items-center gap-2 border border-border-subtle bg-surface-1 px-4 py-2.5 text-caption text-fg-secondary" data-testid="room-simulated-note">
              <FlaskConical size={13} className="shrink-0 text-[var(--risk-medium)]" aria-hidden />
              Every event and alert here comes from the monitoring simulator or a video test (marked Simulated), not from real cameras or machines.
            </p>
          )}

          {/* Status strip */}
          <section aria-label="Status" className="grid grid-cols-2 border border-border-subtle bg-surface-1 lg:grid-cols-5" data-testid="room-status">
            <Stat icon={<Cctv size={14} />} label="Cameras online" testId="tile-cameras" href={`${MON}/cameras${factory ? `?factory=${factory}` : ""}`}
              value={<>{o.cameras.online}<span className="text-fg-tertiary"> / {o.cameras.total}</span></>}
              hint={o.cameras.offline ? `${o.cameras.offline} offline` : o.cameras.unknown ? `${o.cameras.unknown} not reporting` : "All reporting"}
              warn={o.cameras.offline > 0} />
            <Stat icon={<Cpu size={14} />} label="Devices online" testId="tile-devices" href={`${MON}/devices${factory ? `?factory=${factory}` : ""}`}
              value={<>{o.devices.online}<span className="text-fg-tertiary"> / {o.devices.total}</span></>}
              hint={o.devices.offline ? `${o.devices.offline} offline` : o.devices.unknown ? `${o.devices.unknown} not reporting` : "All reporting"}
              warn={o.devices.offline > 0} />
            <Stat icon={<Bell size={14} />} label="Active alerts" testId="tile-alerts" href={`${MON}/alerts?status=ACTIVE${factory ? `&factory=${factory}` : ""}`}
              value={o.alerts.active} hint={o.alerts.critical + o.alerts.high ? `${o.alerts.critical + o.alerts.high} high or critical` : "None high or critical"}
              warn={o.alerts.critical + o.alerts.high > 0} />
            <Stat icon={<Bell size={14} />} label="Not yet seen" testId="tile-unacknowledged" href={`${MON}/alerts?status=OPEN${factory ? `&factory=${factory}` : ""}`}
              value={o.alerts.unacknowledged} hint={o.alerts.escalated ? `${o.alerts.escalated} escalated` : "Waiting for someone to look"} warn={o.alerts.unacknowledged > 0} />
            <Stat icon={<Activity size={14} />} label="Events, last hour" testId="tile-events" href={`${MON}/events${factory ? `?factory=${factory}` : ""}`}
              value={o.events.lastHour.toLocaleString("en-US")} hint={`${o.events.inRange.toLocaleString("en-US")} in the ${rangeText}`} />
          </section>

          {!o.canSeeVision && (
            <Callout tone="info">You see camera, device and model status. People-tracking events need the monitoring permission.</Callout>
          )}

          {/* Charts */}
          <div className="grid gap-4 xl:grid-cols-3">
            <ChartCard className="xl:col-span-2" title="Events over time"
              hint={o.eventsOverTime ? `${o.eventsOverTime.bucket === "DAY" ? "Per day" : "Per hour"} · Dhaka time · ${o.events.inRange.toLocaleString("en-US")} in all` : "Per hour · Dhaka time"}
              right={<RangeToggle label="Chart range" options={RANGES.map((r) => ({ value: r.value, label: r.label }))} value={range}
                onChange={(v) => q.set({ range: v === "24h" ? null : v, from: null, to: null })} testId="room-range" />}
              testId="room-trend">
              {o.eventsOverTime && o.eventsOverTime.points.length > 0 ? (
                <TrendLines caption="Events per time bucket" height={190} testId="room-trend-chart" summary={`Hover for each ${o.eventsOverTime.bucket === "DAY" ? "day" : "hour"}`}
                  series={o.canSeeVision
                    ? [{ key: "vision", label: "People and activity", color: LIME }, { key: "system", label: "Equipment status", color: BLUE }]
                    : [{ key: "system", label: "Equipment status", color: LIME }]}
                  points={o.eventsOverTime.points.map((p) => {
                    const l = dhakaBucketLabels(p.start, o.eventsOverTime!.bucket);
                    return { key: p.start, label: l.label, tick: l.tick, values: { vision: p.vision, system: p.system } };
                  })} />
              ) : (
                <p className="py-12 text-center text-caption text-fg-tertiary">No events in this range yet.</p>
              )}
            </ChartCard>
            <ChartCard title="Events per line" hint="Last hour · pick a line to filter the room" testId="room-lines">
              {o.lines.length === 0 ? (
                <p className="py-12 text-center text-caption text-fg-tertiary">No production lines in your scope.</p>
              ) : (
                <Columns caption="Events in the last hour per production line" height={150} onPick={(id) => q.set({ line: id })}
                  rows={o.lines.slice(0, 8).map((l) => ({
                    key: l.lineId, label: l.lineName, value: l.eventsLastHour, muted: l.status === "NO_COVERAGE",
                    note: <LineNote l={l} />
                  }))} />
              )}
            </ChartCard>
          </div>

          {/* Feed and alerts */}
          <div className="grid gap-4 xl:grid-cols-5">
            <Panel className="xl:col-span-3" title="Live event feed" subtitle="Newest first · Dhaka time" icon={<Activity size={15} />}
              right={<Link href={`${MON}/events${factory ? `?factory=${factory}` : ""}`} className="text-caption text-[var(--accent)] inline-flex items-center gap-1">Timeline <ArrowRight size={12} /></Link>}
              flush testId="room-feed">
              <div className="max-h-[26rem] overflow-y-auto">
                <EventList rows={feed} highlight={fresh} testId="room-feed-list"
                  empty={<p className="px-4 py-8 text-center text-caption text-fg-tertiary">No events in this range. Start the monitoring simulator to see the room come alive, or wait for equipment status changes.</p>} />
              </div>
            </Panel>
            <Panel className="xl:col-span-2" title="Alerts" subtitle={q.get("alerts") ? ALERT_STATUS_LABEL[q.get("alerts")] : "Active, most severe first"} icon={<Bell size={15} />}
              right={<Link href={`${MON}/alerts${factory ? `?factory=${factory}` : ""}`} className="text-caption text-[var(--accent)] inline-flex items-center gap-1">All alerts <ArrowRight size={12} /></Link>}
              flush testId="room-alerts">
              {o.activeAlerts.length === 0 ? (
                <p className="px-4 py-8 text-center text-caption text-fg-tertiary">No alerts here. Quiet is good.</p>
              ) : (
                <ul className="divide-y divide-border-subtle max-h-[26rem] overflow-y-auto">
                  {o.activeAlerts.map((a) => <li key={a.id}><AlertRow a={a} compact /></li>)}
                </ul>
              )}
            </Panel>
          </div>

          {/* Machines, identity, activity at a glance */}
          <div className="grid gap-4 lg:grid-cols-3">
            {canSeeMachines && <MachinePanel factory={factory} reloadKey={machineKey} />}
            {o.canSeeVision && <IdentityPanel factory={factory} reloadKey={activityKey} />}
            {o.canSeeVision && <ActivityPanel factory={factory} reloadKey={activityKey} />}
          </div>

          {o.factories.length > 1 && (
            <Panel title="Factories" icon={<FactoryIcon size={15} />} flush testId="room-factories">
              <ul className="divide-y divide-border-subtle">
                {o.factories.map((f) => (
                  <li key={f.id} className="flex flex-wrap items-center gap-3 px-4 py-3">
                    <StatusDot status={f.status} />
                    <button type="button" className="font-medium text-fg-primary hover:underline" onClick={() => q.set({ factory: f.id })}>{f.code} · {f.name}</button>
                    <span className="text-caption text-fg-secondary">Cameras {f.camerasOnline}/{f.cameras} online{f.camerasOffline ? ` · ${f.camerasOffline} offline` : ""}</span>
                    <span className="text-caption text-fg-secondary">Devices {f.devices - f.devicesOffline}/{f.devices}</span>
                    <span className="text-caption text-fg-secondary">{f.activeAlerts} active alert(s)</span>
                    {f.highestSeverity && <SeverityBadge severity={f.highestSeverity} />}
                  </li>
                ))}
              </ul>
            </Panel>
          )}

          <p className="text-caption text-fg-tertiary" data-testid="room-ai-note">{AI_NOT_CONNECTED} Updated {dhaka(o.asOf)} (Dhaka).</p>
        </div>
      )}
    </div>
  );
}

/** Waits for the reload key to settle (at most one reload every 3 s). */
function useReloadOn(reloadKey: number, reload: () => Promise<unknown>) {
  const last = useRef(0);
  useEffect(() => {
    if (reloadKey === 0) return;
    const wait = Math.max(0, 3000 - (Date.now() - last.current));
    const t = setTimeout(() => { last.current = Date.now(); void reload(); }, wait);
    return () => clearTimeout(t);
  }, [reloadKey, reload]);
}

function GlanceCard({ title, icon, href, linkLabel, testId, children }: {
  title: string; icon: React.ReactNode; href: string; linkLabel: string; testId: string; children: React.ReactNode;
}) {
  return (
    <section className="border border-border-subtle bg-surface-1 p-5" data-testid={testId}>
      <div className="mb-4 flex items-center justify-between gap-3">
        <h3 className="inline-flex items-center gap-2 text-[14px] font-medium text-fg-primary"><span className="text-fg-tertiary">{icon}</span>{title}</h3>
        <Link href={href} className="inline-flex items-center gap-1 text-caption text-[var(--accent)]">{linkLabel} <ArrowRight size={12} /></Link>
      </div>
      {children}
    </section>
  );
}

function Num({ label, value, warn }: { label: string; value: React.ReactNode; warn?: boolean }) {
  return (
    <div>
      <dt className="text-caption text-fg-tertiary">{label}</dt>
      <dd className={cn("text-[22px] font-light tabular-nums leading-tight", warn ? "text-[var(--risk-medium)]" : "text-fg-primary")}>{value}</dd>
    </div>
  );
}

/** Machines at a glance: states in one bar, pieces today, machine alerts. Real machines only. */
function MachinePanel({ factory, reloadKey }: { factory: string; reloadKey: number }) {
  const data = useResource<MachineOverview>(`/api/iot/overview${qs({ factoryId: factory, source: "REAL" })}`, { pollMs: 60_000 });
  useReloadOn(reloadKey, data.reload);
  const d = data.data;
  if (d && d.counts.total === 0) return null;
  const c = d?.counts;
  const reporting = c ? c.running + c.idle + c.stopped + c.offline + c.error + c.maintenance : 0;
  return (
    <GlanceCard title="Machines" icon={<Cpu size={15} />} href={`${MON}/machines${factory ? `?factory=${factory}` : ""}`} linkLabel="Machines" testId="room-machines">
      {data.error && !d ? <p className="text-caption text-fg-tertiary">Machines could not be loaded: {data.error.message}</p>
        : !d || !c ? <SkeletonRows rows={2} />
        : (
          <div className="space-y-4">
            {reporting === 0 ? (
              <p className="text-caption text-fg-secondary">{c.total} machine(s) set up; none is sending sensor data yet.</p>
            ) : (
              <PartsBar label="Machine states" parts={[
                { label: "Running", value: c.running, color: "var(--risk-low)" },
                { label: "Idle", value: c.idle, color: "var(--fg-tertiary)" },
                { label: "Stopped", value: c.stopped, color: "var(--risk-medium)" },
                { label: "Offline", value: c.offline + c.error, color: "var(--risk-high)" }
              ]} />
            )}
            <dl className="grid grid-cols-2 gap-3">
              <Num label="Pieces today" value={d.canSeeProduction ? d.piecesToday.toLocaleString("en-US") : "—"} />
              <Num label="Machine alerts" value={d.alerts.length} warn={d.alerts.length > 0} />
            </dl>
          </div>
        )}
    </GlanceCard>
  );
}

/** Worker identity at a glance: verified, unverified and ambiguous tracks, review queue, readers. */
function IdentityPanel({ factory, reloadKey }: { factory: string; reloadKey: number }) {
  const data = useResource<IdentityOverview>(`/api/identity/overview${qs({ factoryId: factory })}`, { pollMs: 60_000 });
  useReloadOn(reloadKey, data.reload);
  const d = data.data;
  return (
    <GlanceCard title="Worker identity" icon={<Fingerprint size={15} />} href={`${MON}/identity${factory ? `?factory=${factory}` : ""}`} linkLabel="Identity" testId="room-identity">
      {data.error && !d ? <p className="text-caption text-fg-tertiary">Identity could not be loaded: {data.error.message}</p>
        : !d ? <SkeletonRows rows={2} />
        : (
          <div className="space-y-3">
            <dl className="grid grid-cols-3 gap-3">
              <Num label="Verified now" value={d.counts.verifiedNow} />
              <Num label="Unverified" value={d.counts.unverifiedTracks} />
              <Num label="To review" value={d.counts.pendingReview + d.counts.ambiguousTracks} warn={d.counts.ambiguousTracks > 0} />
            </dl>
            <p className="text-caption text-fg-tertiary">
              RFID readers online {d.counts.readersOnline} of {d.counts.readers}. Identity comes from cards, readers and assignments, never from appearance.
            </p>
          </div>
        )}
    </GlanceCard>
  );
}

/** Current predicted activity of tracks in scope, in one bar; refreshed (at most every 3 s) when activity events arrive. */
function ActivityPanel({ factory, reloadKey }: { factory: string; reloadKey: number }) {
  const activity = useResource<MonitoringActivity>(`/api/monitoring/activity${qs({ factoryId: factory })}`, { pollMs: 60_000 });
  useReloadOn(reloadKey, activity.reload);
  const a = activity.data;
  return (
    <GlanceCard title="Predicted activity" icon={<PersonStanding size={15} />} href={`${MON}/activity${factory ? `?factory=${factory}` : ""}`} linkLabel="Activity" testId="room-activity">
      {activity.error && !a ? <p className="text-caption text-fg-tertiary">Activity could not be loaded: {activity.error.message}</p>
        : !a ? <SkeletonRows rows={2} />
        : (
          <div className="space-y-3" data-testid="activity-summary">
            {a.counts.currentTracks === 0 ? (
              <p className="text-caption text-fg-secondary">No tracks in view in the last {Math.round(a.activeSeconds / 60)} min.</p>
            ) : (
              <PartsBar label="Tracks in view by predicted activity"
                parts={a.activities.map((x) => ({ label: ACTIVITY_LABEL[x] ?? x, value: a.counts.current.find((c) => c.activity === x)?.tracks ?? 0, color: activityColor(x) }))
                  .filter((p) => p.value > 0)} />
            )}
            <p className="text-caption text-fg-tertiary">
              {a.counts.currentTracks} track(s) in view · posture and movement predictions, not identities or productivity
              {a.counts.uncertainRate != null && <> · {Math.round(a.counts.uncertainRate * 100)}% uncertain in the last hour</>}
            </p>
          </div>
        )}
    </GlanceCard>
  );
}

function Stat({ icon, label, value, hint, warn, href, testId }: { icon: React.ReactNode; label: string; value: React.ReactNode; hint: string; warn?: boolean; href: string; testId: string }) {
  return (
    <Link href={href} data-testid={testId}
      className="group border-b border-r border-border-subtle px-5 py-4 transition-colors hover:bg-surface-2 lg:border-b-0 [&:last-child]:border-r-0">
      <span className="flex items-center gap-1.5 text-caption text-fg-secondary"><span className="text-fg-tertiary">{icon}</span>{label}</span>
      <span className="mt-1.5 block text-[28px] font-light tabular-nums leading-none text-fg-primary">{value}</span>
      <span className={cn("mt-2 flex items-center gap-1.5 truncate text-caption", warn ? "text-fg-secondary" : "text-fg-tertiary")} title={hint}>
        {warn && <span className="h-1.5 w-1.5 shrink-0 rounded-full bg-[var(--risk-medium)]" aria-hidden />}{hint}
      </span>
    </Link>
  );
}

function StatusDot({ status }: { status: string }) {
  const color = status === "ALERT" ? "bg-[var(--risk-high)]" : status === "ATTENTION" ? "bg-[var(--risk-medium)]" : status === "NORMAL" ? "bg-[var(--risk-low,#16a34a)]" : "bg-border-strong";
  return <span className={cn("h-2 w-2 rounded-full shrink-0", color)} title={LINE_STATUS_LABEL[status] ?? status} aria-hidden />;
}

/** Under each line's column: its state and alerts, as a dot and a few words. */
function LineNote({ l }: { l: LineStatus }) {
  return (
    <span className="inline-flex items-center justify-center gap-1" data-testid="line-tile" data-status={l.status}>
      <StatusDot status={l.status} />
      {l.status === "NO_COVERAGE" ? "No camera" : l.activeAlerts ? `${l.activeAlerts} alert${l.activeAlerts === 1 ? "" : "s"}` : LINE_STATUS_LABEL[l.status]}
    </span>
  );
}
