"use client";

// One brain (GET /api/brain/map): every module of the company drawn as a
// region of one brain, like a human one. Senses feed the core, the core
// thinks with the AI models, decisions go out through approvals and alerts,
// and the guard checks and logs everything. Numbers are live; a region the
// viewer can't open is shown locked, without numbers.

import Link from "next/link";
import { useEffect, useMemo, useState, type ReactNode } from "react";
import { ArrowRight, Brain, Cpu, ExternalLink, Lock, Pause, Play, RefreshCw, Users } from "lucide-react";
import { useResource } from "@/lib/useResource";
import { errorMessage } from "@/lib/api";
import { useMyFactories } from "@/components/workers/shared";
import { FilterSelect } from "@/components/ui/Field";
import { ErrorState, SkeletonRows } from "@/components/ui/Status";
import { Tooltip } from "@/components/ui/Tooltip";
import { cn } from "@/lib/cn";
import { markColor } from "@/lib/markColor";
import { ago } from "@/lib/agents";
import { useReducedMotion } from "@/lib/useReducedMotion";

// ── Types (mirror Application/Dtos/Brain/BrainMap.cs) ──────────────────────

type Lobe = "sense" | "memory" | "think" | "act" | "guard";
type RegionStatus = "live" | "idle" | "off" | "locked";

export type BrainRegion = {
  id: string;
  name: string;
  lobe: Lobe;
  organ: string;
  what: string;
  ai: string[];
  reads: string[];
  produces: string[];
  permission: string;
  roles: string[];
  href: string;
  status: RegionStatus;
  week?: number | null;
  total?: number | null;
  unit: string;
  lastAt?: string | null;
  private: boolean;
};

type BrainFlow = { from: string; to: string; label: string; week?: number | null };
type BrainSignal = { at: string; regionId: string; text: string };
type BrainModel = { name: string; kind: string; usedFor: string; status: "on" | "off" };
type BrainRoleView = { roleId: string; name: string; reach: "full" | "department" | "own" | "none"; regions: string[] };

export type BrainMapResponse = {
  factoryId: string;
  factoryCode: string;
  factoryName: string;
  generatedAt: string;
  window: string;
  core: { name: string; models: BrainModel[]; regionCount: number; liveRegions: number; signalsInWindow: number };
  regions: BrainRegion[];
  flows: BrainFlow[];
  feed: BrainSignal[];
  roles: BrainRoleView[];
};

// ── Look ───────────────────────────────────────────────────────────────────

export const LOBES: Record<Lobe, { label: string; color: string; blurb: string }> = {
  sense: { label: "Senses", color: markColor("#6FA8E6"), blurb: "Eyes, ears and touch: cameras, machines, card readers, output, documents" },
  memory: { label: "Memory", color: markColor("#C498F0"), blurb: "What the factory knows: manuals, SOPs and store stock" },
  think: { label: "Thinking", color: markColor("#3FC8A4"), blurb: "Where the AI works: assistant, agents, Excel AI, analysis, planning" },
  act: { label: "Actions", color: markColor("#E4B14A"), blurb: "What comes out: approvals, alerts, care at the clinic" },
  guard: { label: "Guard", color: markColor("#E26B6B"), blurb: "Immune system: who may see what, and a log of every decision" }
};

const W = 1200;
const H = 800;
const CX = 600;
const CY = 400;
const CORE = { rx: 196, ry: 150 };
const NODE = { w: 204, h: 62 };

type Pt = { x: number; y: number };

/**
 * Where each lobe sits: senses down the left (what comes in), thinking and
 * actions down the right (what comes out), memory above the brain and the
 * guard below it, like a brain stem.
 */
function slots(lobe: Lobe, n: number): Pt[] {
  const column = (x: number, top: number, bottom: number) =>
    Array.from({ length: n }, (_, i) => ({ x, y: n === 1 ? (top + bottom) / 2 : top + ((bottom - top) * i) / (n - 1) }));
  const row = (y: number, left: number, right: number) =>
    Array.from({ length: n }, (_, i) => ({ x: n === 1 ? (left + right) / 2 : left + ((right - left) * i) / (n - 1), y }));
  switch (lobe) {
    case "sense": return column(118, 70, 730);
    case "memory": return row(92, 400, 800);
    case "guard": return row(738, 600, 600);
    case "think": return column(1082, 70, 70 + (660 * Math.max(0, n - 1)) / 7);
    case "act": return column(1082, 730 - (660 * Math.max(0, n - 1)) / 7, 730);
  }
}

function layout(regions: BrainRegion[]): Map<string, Pt> {
  const at = new Map<string, Pt>();
  const think = regions.filter((r) => r.lobe === "think").length;
  const act = regions.filter((r) => r.lobe === "act").length;
  (Object.keys(LOBES) as Lobe[]).forEach((lobe) => {
    const list = regions.filter((r) => r.lobe === lobe);
    // Thinking and actions share the right column; past 8 they split it evenly.
    let pts = slots(lobe, list.length);
    if ((lobe === "think" || lobe === "act") && think + act > 8) {
      const all = Array.from({ length: think + act }, (_, i) => ({ x: 1082, y: 70 + (660 * i) / (think + act - 1) }));
      pts = lobe === "think" ? all.slice(0, think) : all.slice(think);
    }
    list.forEach((r, i) => at.set(r.id, pts[i]));
  });
  return at;
}

/** The point on the core's edge toward p. */
function coreEdge(p: Pt): Pt {
  const dx = p.x - CX;
  const dy = p.y - CY;
  const k = 1 / Math.sqrt((dx * dx) / (CORE.rx * CORE.rx) + (dy * dy) / (CORE.ry * CORE.ry));
  return { x: CX + dx * k, y: CY + dy * k };
}

function flowPath(a: Pt, b: Pt, viaCore: boolean): string {
  if (viaCore) return `M${a.x.toFixed(1)},${a.y.toFixed(1)} L${b.x.toFixed(1)},${b.y.toFixed(1)}`;
  // Region to region: bend toward the middle, so the line passes near the brain.
  const mx = (a.x + b.x) / 2;
  const my = (a.y + b.y) / 2;
  const cx = mx + (CX - mx) * 0.55;
  const cy = my + (CY - my) * 0.55;
  return `M${a.x.toFixed(1)},${a.y.toFixed(1)} Q${cx.toFixed(1)},${cy.toFixed(1)} ${b.x.toFixed(1)},${b.y.toFixed(1)}`;
}

export function count(r: Pick<BrainRegion, "status" | "week" | "private" | "unit">): string {
  if (r.status === "locked") return "locked for your role";
  if (r.status === "off") return "not switched on";
  const n = r.week ?? 0;
  if (r.private && n > 0 && n < 3) return `fewer than 3 ${r.unit}`;
  return `${n.toLocaleString("en-GB")} ${r.unit}`;
}

/** One example of a signal crossing the brain, step by step (for judges and new users). */
const STORY: { region: string; text: string }[] = [
  { region: "qc-camera", text: "The QC camera (eyes) photographs a shirt; vision AI names it and boxes an open seam." },
  { region: "knowledge", text: "The core looks up the factory's own QC SOP in the knowledge base (memory) to judge the severity." },
  { region: "agents", text: "The Quality agent (decision-making) reads the defect rate of the line and proposes an action." },
  { region: "alerts", text: "The QC officer and that line's supervisor get an alert at once (voice)." },
  { region: "approvals", text: "Anything risky waits in Approvals until a person decides (conscience). No AI acts alone." },
  { region: "guard", text: "Every step is checked against the person's role and written to the audit log (immune system)." }
];

// ── Component ──────────────────────────────────────────────────────────────

export function OneBrain() {
  const reduceMotion = useReducedMotion();
  const { factories } = useMyFactories();
  const [factoryId, setFactoryId] = useState("");
  const res = useResource<BrainMapResponse>(`/api/brain/map${factoryId ? `?factoryId=${factoryId}` : ""}`, { pollMs: 60_000 });
  const map = res.data;

  const [selected, setSelected] = useState<string | null>(null);
  const [hovered, setHovered] = useState<string | null>(null);
  const [roleId, setRoleId] = useState("");
  const [step, setStep] = useState(-1);
  const [playing, setPlaying] = useState(false);

  // Walk through the story, one step every 2.2 s.
  useEffect(() => {
    if (!playing) return;
    const id = window.setInterval(() => {
      setStep((s) => {
        if (s + 1 >= STORY.length) {
          setPlaying(false);
          return s;
        }
        return s + 1;
      });
    }, 2200);
    return () => window.clearInterval(id);
  }, [playing]);

  const regions = useMemo(() => map?.regions ?? [], [map]);
  const byId = useMemo(() => new Map(regions.map((r) => [r.id, r])), [regions]);
  const pos = useMemo(() => layout(regions), [regions]);
  const role = map?.roles.find((r) => r.roleId === roleId) ?? null;
  const roleNames = useMemo(() => new Map((map?.roles ?? []).map((r) => [r.roleId, r.name])), [map]);
  const storyRegion = step >= 0 ? STORY[step].region : null;
  const focus = storyRegion ?? hovered ?? selected;

  /** Regions the chosen role reaches (null: no role chosen, everything is lit). */
  const reach = role ? new Set(role.regions) : null;
  const lit = (id: string) => (id === "core" ? true : reach ? reach.has(id) : true);

  const maxWeek = Math.max(1, ...regions.map((r) => (r.status === "locked" ? 0 : r.week ?? 0)));
  const current = selected ? byId.get(selected) ?? null : null;

  if (res.error && !map) return <div className="p-6"><ErrorState title="Couldn't load the brain" body={errorMessage(res.error)} retryLabel="Try again" onRetry={() => void res.reload()} /></div>;

  return (
    <div className="px-4 md:px-8 py-5 space-y-5" data-testid="one-brain">
      <div className="flex items-start justify-between gap-4 flex-wrap">
        <div className="max-w-3xl">
          <h1 className="text-display font-semibold tracking-tight flex items-center gap-2">
            <Brain size={26} className="text-accent" aria-hidden /> One brain
          </h1>
          <p className="mt-1 text-body text-fg-secondary">
            BunonBrain works like a human brain. Every part of the software is a region of one brain: the{" "}
            <b style={{ color: LOBES.sense.color }}>senses</b> feed it, the <b style={{ color: LOBES.memory.color }}>memory</b> holds what the factory knows,
            several AI models <b style={{ color: LOBES.think.color }}>think</b> in the middle, and decisions leave through{" "}
            <b style={{ color: LOBES.act.color }}>actions</b> only after a person approves them. The <b style={{ color: LOBES.guard.color }}>guard</b> checks every request.
          </p>
        </div>
        <div className="flex items-center gap-2 flex-wrap">
          {(factories?.length ?? 0) > 1 && (
            <FilterSelect label="Factory" value={factoryId || map?.factoryId || ""} onChange={(v) => { setFactoryId(v); setSelected(null); }}>
              {factories!.map((f) => <option key={f.id} value={f.id}>{f.code} · {f.name}</option>)}
            </FilterSelect>
          )}
          {map && (
            <FilterSelect label="See as role" value={roleId} onChange={(v) => setRoleId(v)} testId="brain-role">
              <option value="">Everyone (whole brain)</option>
              {map.roles.map((r) => <option key={r.roleId} value={r.roleId}>{r.name}</option>)}
            </FilterSelect>
          )}
          <Tooltip content="Refresh">
            <button type="button" onClick={() => void res.reload()} aria-label="Refresh"
              className="size-9 rounded-md border border-border-subtle bg-surface-2 text-fg-secondary hover:text-fg-primary inline-flex items-center justify-center">
              <RefreshCw size={14} className={cn(res.refreshing && "animate-spin")} />
            </button>
          </Tooltip>
        </div>
      </div>

      {!map ? (
        <SkeletonRows rows={8} />
      ) : (
        <>
          {/* Headline numbers */}
          <div className="grid grid-cols-2 md:grid-cols-4 gap-3" data-testid="brain-stats">
            <Stat label="Company" value={map.factoryCode} hint={map.factoryName} />
            <Stat label="Brain regions" value={`${map.core.liveRegions} of ${map.core.regionCount} live`} hint={`activity in the ${map.window}`} />
            <Stat label="Signals" value={map.core.signalsInWindow.toLocaleString("en-GB")} hint={`records that reached the brain, ${map.window}`} />
            <Stat label="AI models and engines" value={String(map.core.models.length)} hint="all connected through the same core" />
          </div>

          <div className="grid grid-cols-1 xl:grid-cols-[minmax(0,1fr)_340px] gap-5">
            {/* The brain */}
            <div className="rounded-xl border border-border-subtle bg-surface overflow-hidden">
              <div className="flex items-center gap-3 flex-wrap px-4 py-2.5 border-b border-border-subtle text-caption text-fg-tertiary">
                {(Object.keys(LOBES) as Lobe[]).map((l) => (
                  <span key={l} className="inline-flex items-center gap-1.5" title={LOBES[l].blurb}>
                    <span className="size-2.5 rounded-full" style={{ backgroundColor: LOBES[l].color }} />
                    {LOBES[l].label}
                  </span>
                ))}
                <span className="ml-auto">{role ? `${role.name}: ${role.regions.length} of ${regions.length} regions` : "Click a region to see what it does"}</span>
              </div>
              <svg viewBox={`0 0 ${W} ${H}`} className="w-full h-auto block select-none" role="img" aria-label="The factory brain: every module connected to one core" data-testid="brain-svg">
                <style>{`
                  @keyframes bb-flow { to { stroke-dashoffset: -48; } }
                  .bb-pulse { stroke-dasharray: 3 13; animation: bb-flow linear infinite; }
                  @keyframes bb-breathe { 0%,100% { opacity: .55 } 50% { opacity: .95 } }
                  .bb-breathe { animation: bb-breathe 4s ease-in-out infinite; }
                `}</style>
                <defs>
                  <radialGradient id="bb-core" cx="50%" cy="45%" r="60%">
                    <stop offset="0%" stopColor="rgb(var(--accent-rgb))" stopOpacity="0.32" />
                    <stop offset="100%" stopColor="rgb(var(--accent-rgb))" stopOpacity="0.04" />
                  </radialGradient>
                </defs>

                {/* Wiring */}
                {map.flows.map((f, i) => {
                  const viaCore = f.from === "core" || f.to === "core";
                  const fromRegion = f.from === "core" ? null : byId.get(f.from);
                  const toRegion = f.to === "core" ? null : byId.get(f.to);
                  const a0 = f.from === "core" ? null : pos.get(f.from);
                  const b0 = f.to === "core" ? null : pos.get(f.to);
                  if ((f.from !== "core" && !a0) || (f.to !== "core" && !b0)) return null;
                  const a = a0 ?? coreEdge(b0!);
                  const b = b0 ?? coreEdge(a0!);
                  const locked = fromRegion?.status === "locked" || toRegion?.status === "locked";
                  const on = lit(f.from) && lit(f.to);
                  const touched = focus !== null && (f.from === focus || f.to === focus);
                  const lobe = (fromRegion ?? toRegion)!.lobe;
                  const color = LOBES[lobe].color;
                  const w = f.week ?? 0;
                  const width = locked ? 1 : 1.2 + 3 * Math.sqrt(w / maxWeek);
                  const d = flowPath(a, b, viaCore);
                  const dim = (focus !== null && !touched) || !on;
                  return (
                    <g key={`${f.from}-${f.to}-${i}`} opacity={dim ? 0.12 : 1}>
                      <path d={d} fill="none" stroke={locked ? "var(--border-strong)" : color} strokeOpacity={0.28} strokeWidth={width}
                        strokeDasharray={locked ? "4 6" : undefined} />
                      {!locked && !reduceMotion && w > 0 && (
                        <path d={d} fill="none" stroke={color} strokeWidth={width + 1.2} strokeLinecap="round" className="bb-pulse"
                          style={{ animationDuration: `${(2.6 - 1.8 * Math.sqrt(w / maxWeek)).toFixed(2)}s` }} />
                      )}
                      {touched && (
                        <text x={(a.x + b.x) / 2} y={(a.y + b.y) / 2 - 6} textAnchor="middle" fontSize={15} fontWeight={600} fill="var(--fg-primary)"
                          style={{ paintOrder: "stroke", stroke: "var(--bg-surface)", strokeWidth: 5 }}>
                          {f.label}
                        </text>
                      )}
                    </g>
                  );
                })}

                {/* The core */}
                <g>
                  <ellipse cx={CX} cy={CY} rx={CORE.rx + 26} ry={CORE.ry + 22} fill="url(#bb-core)" className={reduceMotion ? undefined : "bb-breathe"} />
                  <BrainShape />
                  <rect x={CX - 128} y={CY - 52} width={256} height={96} rx={18} fill="var(--bg-surface)" fillOpacity={0.88}
                    stroke="rgb(var(--accent-rgb))" strokeOpacity={0.35} />
                  <text x={CX} y={CY - 18} textAnchor="middle" fontSize={26} fontWeight={700} fill="var(--fg-primary)">BunonBrain</text>
                  <text x={CX} y={CY + 8} textAnchor="middle" fontSize={14} fill="var(--fg-secondary)">one core · {map.core.models.length} AI engines</text>
                  <text x={CX} y={CY + 30} textAnchor="middle" fontSize={13} fill="var(--fg-tertiary)">
                    {map.core.liveRegions} of {map.core.regionCount} regions live
                  </text>
                </g>

                {/* Regions */}
                {regions.map((r) => {
                  const p = pos.get(r.id);
                  if (!p) return null;
                  const color = LOBES[r.lobe].color;
                  const locked = r.status === "locked";
                  const on = lit(r.id);
                  const isFocus = focus === r.id;
                  const dim = !on || (focus !== null && !isFocus && !map.flows.some((f) => (f.from === focus && f.to === r.id) || (f.to === focus && f.from === r.id)));
                  return (
                    <g key={r.id} transform={`translate(${p.x.toFixed(1)},${p.y.toFixed(1)})`} opacity={dim ? 0.3 : 1}
                      role="button" tabIndex={0} aria-label={`${r.name} (${r.organ}): ${count(r)}`} data-testid={`brain-region-${r.id}`}
                      className="cursor-pointer outline-none"
                      onClick={() => { setSelected(r.id); setStep(-1); setPlaying(false); }}
                      onKeyDown={(e) => { if (e.key === "Enter" || e.key === " ") { e.preventDefault(); setSelected(r.id); } }}
                      onMouseEnter={() => setHovered(r.id)} onMouseLeave={() => setHovered(null)}
                      onFocus={() => setHovered(r.id)} onBlur={() => setHovered(null)}>
                      <rect x={-NODE.w / 2} y={-NODE.h / 2} width={NODE.w} height={NODE.h} rx={12}
                        fill="var(--bg-surface-2)" stroke={isFocus || selected === r.id ? color : "var(--border-strong)"} strokeWidth={isFocus || selected === r.id ? 2.5 : 1} />
                      <rect x={-NODE.w / 2} y={-NODE.h / 2} width={6} height={NODE.h} rx={3} fill={color} />
                      <circle cx={NODE.w / 2 - 13} cy={-NODE.h / 2 + 13} r={5}
                        fill={r.status === "live" ? "#22C55E" : r.status === "idle" ? "#A4ACBD" : r.status === "off" ? "#E4B14A" : "#6B7280"}>
                        {r.status === "live" && !reduceMotion && <animate attributeName="opacity" values="1;0.35;1" dur="1.8s" repeatCount="indefinite" />}
                      </circle>
                      <text x={-NODE.w / 2 + 16} y={-6} fontSize={16} fontWeight={600} fill="var(--fg-primary)">
                        {r.name.length > 21 ? `${r.name.slice(0, 20)}…` : r.name}
                      </text>
                      <text x={-NODE.w / 2 + 16} y={17} fontSize={13.5} fill="var(--fg-secondary)">
                        <tspan fill={locked ? "var(--fg-tertiary)" : color} fontWeight={600}>{locked ? "🔒 " : ""}{r.organ}</tspan>
                        {locked ? "" : ` · ${short(r)}`}
                      </text>
                    </g>
                  );
                })}
              </svg>

              {/* How one signal travels */}
              <div className="border-t border-border-subtle p-4" data-testid="brain-story">
                <div className="flex items-center gap-2 mb-3">
                  <h2 className="text-body font-semibold">How one signal travels through the brain</h2>
                  <button type="button" data-testid="brain-story-play"
                    onClick={() => { if (playing) setPlaying(false); else { setSelected(null); setStep(0); setPlaying(true); } }}
                    className="ml-auto inline-flex items-center gap-1.5 h-8 px-3 rounded-md border border-[var(--accent-border)] bg-[var(--accent-soft)] text-accent text-caption font-medium">
                    {playing ? <Pause size={13} /> : <Play size={13} />} {playing ? "Pause" : "Play the example"}
                  </button>
                </div>
                <ol className="grid grid-cols-1 md:grid-cols-3 xl:grid-cols-6 gap-2">
                  {STORY.map((s, i) => {
                    const r = byId.get(s.region);
                    const color = r ? LOBES[r.lobe].color : "var(--accent)";
                    return (
                      <li key={s.region}>
                        <button type="button" onClick={() => { setPlaying(false); setStep(i); }}
                          className={cn("w-full h-full text-left rounded-lg border p-2.5 transition-colors",
                            step === i ? "bg-surface-2" : "border-border-subtle hover:bg-surface-2")}
                          style={step === i ? { borderColor: color } : undefined}>
                          <div className="flex items-center gap-1.5 text-caption font-semibold" style={{ color }}>
                            <span className="size-5 rounded-full inline-flex items-center justify-center text-[11px] text-white" style={{ backgroundColor: color }}>{i + 1}</span>
                            {r?.organ ?? s.region}
                          </div>
                          <p className="mt-1 text-caption text-fg-secondary leading-snug">{s.text}</p>
                        </button>
                      </li>
                    );
                  })}
                </ol>
              </div>
            </div>

            {/* Side: region detail, AI engines, live feed */}
            <div className="space-y-4">
              {current ? (
                <RegionPanel region={current} roleNames={roleNames} flows={map.flows} byId={byId} onClose={() => setSelected(null)} />
              ) : (
                <div className="rounded-xl border border-border-subtle bg-surface p-4" data-testid="brain-models">
                  <h2 className="text-body font-semibold flex items-center gap-2"><Cpu size={15} className="text-accent" /> AI engines in the core</h2>
                  <p className="mt-1 text-caption text-fg-tertiary">Several AIs, one brain: they all read from and write back to the same core.</p>
                  <ul className="mt-3 space-y-2">
                    {map.core.models.map((m) => (
                      <li key={`${m.kind}-${m.name}`} className="rounded-lg bg-surface-2 px-3 py-2">
                        <div className="flex items-center gap-2">
                          <span className={cn("size-2 rounded-full", m.status === "on" ? "bg-emerald-500" : "bg-amber-500")} />
                          <span className="text-caption font-semibold text-fg-primary truncate">{m.name}</span>
                          <span className="ml-auto text-[11px] text-fg-tertiary">{m.kind}</span>
                        </div>
                        <p className="mt-0.5 text-caption text-fg-secondary">{m.usedFor}{m.status === "off" ? " (not switched on)" : ""}</p>
                      </li>
                    ))}
                  </ul>
                </div>
              )}

              <div className="rounded-xl border border-border-subtle bg-surface p-4" data-testid="brain-feed">
                <h2 className="text-body font-semibold">Live signals</h2>
                <p className="mt-1 text-caption text-fg-tertiary">The latest things the brain noticed ({map.window}), only from regions you can open.</p>
                {map.feed.length === 0 ? (
                  <p className="mt-3 text-caption text-fg-tertiary">Nothing in this window yet.</p>
                ) : (
                  <ul className="mt-3 space-y-1.5 max-h-[360px] overflow-y-auto pr-1">
                    {map.feed.map((s, i) => {
                      const r = byId.get(s.regionId);
                      return (
                        <li key={`${s.at}-${i}`}>
                          <button type="button" onClick={() => setSelected(s.regionId)}
                            className="w-full text-left flex gap-2 rounded-md px-2 py-1.5 hover:bg-surface-2">
                            <span className="mt-1.5 size-2 rounded-full shrink-0" style={{ backgroundColor: r ? LOBES[r.lobe].color : "var(--accent)" }} />
                            <span className="min-w-0">
                              <span className="block text-caption text-fg-primary leading-snug line-clamp-2">{s.text}</span>
                              <span className="block text-[11px] text-fg-tertiary">{r?.organ ?? s.regionId} · {ago(s.at)}</span>
                            </span>
                          </button>
                        </li>
                      );
                    })}
                  </ul>
                )}
              </div>
            </div>
          </div>

          <RoleTable map={map} roleId={roleId} onPick={setRoleId} />
        </>
      )}
    </div>
  );
}

function short(r: BrainRegion): string {
  if (r.status === "off") return "off";
  const n = r.week ?? 0;
  if (r.private && n > 0 && n < 3) return "<3 / 7 days";
  return `${n.toLocaleString("en-GB")} / 7 days`;
}

function Stat({ label, value, hint }: { label: string; value: string; hint: string }) {
  return (
    <div className="rounded-xl border border-border-subtle bg-surface px-4 py-3">
      <div className="text-caption text-fg-tertiary">{label}</div>
      <div className="mt-0.5 text-title font-semibold text-fg-primary truncate">{value}</div>
      <div className="text-[11px] text-fg-tertiary truncate">{hint}</div>
    </div>
  );
}

/** A stylised brain: two hemispheres with folds. */
function BrainShape() {
  const left = "M600,262 C540,232 468,246 446,290 C402,298 384,350 400,388 C378,422 390,472 432,492 C446,530 500,550 548,532 C568,548 592,544 600,530 Z";
  const right = "M600,262 C660,232 732,246 754,290 C798,298 816,350 800,388 C822,422 810,472 768,492 C754,530 700,550 652,532 C632,548 608,544 600,530 Z";
  const folds = [
    "M468,318 C496,300 520,332 548,312",
    "M424,372 C452,356 478,386 506,368",
    "M430,432 C462,414 488,446 520,428 C540,416 560,432 578,422",
    "M470,486 C498,470 526,498 556,482",
    "M528,276 C520,302 546,322 534,350",
    "M566,350 C552,372 580,392 566,414"
  ];
  const mirror = (d: string) => d.replace(/(\d+(?:\.\d+)?),/g, (_m, x) => `${1200 - Number(x)},`);
  return (
    <g>
      <path d={left} fill="var(--bg-surface-2)" stroke="rgb(var(--accent-rgb))" strokeOpacity={0.7} strokeWidth={2} />
      <path d={right} fill="var(--bg-surface-2)" stroke="rgb(var(--accent-rgb))" strokeOpacity={0.7} strokeWidth={2} />
      {folds.map((d) => (
        <g key={d}>
          <path d={d} fill="none" stroke="rgb(var(--accent-rgb))" strokeOpacity={0.35} strokeWidth={2} strokeLinecap="round" />
          <path d={mirror(d)} fill="none" stroke="rgb(var(--accent-rgb))" strokeOpacity={0.35} strokeWidth={2} strokeLinecap="round" />
        </g>
      ))}
      <path d="M600,266 L600,528" stroke="rgb(var(--accent-rgb))" strokeOpacity={0.4} strokeWidth={1.5} strokeDasharray="3 5" />
    </g>
  );
}

function RegionPanel({ region: r, roleNames, flows, byId, onClose }: {
  region: BrainRegion;
  roleNames: Map<string, string>;
  flows: BrainFlow[];
  byId: Map<string, BrainRegion>;
  onClose: () => void;
}) {
  const color = LOBES[r.lobe].color;
  const name = (id: string) => (id === "core" ? "the core" : byId.get(id)?.name ?? id);
  const inbound = flows.filter((f) => f.to === r.id);
  const outbound = flows.filter((f) => f.from === r.id);
  return (
    <div className="rounded-xl border bg-surface p-4" style={{ borderColor: color }} data-testid="brain-region-panel">
      <div className="flex items-start gap-2">
        <div className="min-w-0">
          <div className="text-[11px] uppercase tracking-wide font-semibold" style={{ color }}>{LOBES[r.lobe].label} · {r.organ}</div>
          <h2 className="text-title font-semibold text-fg-primary">{r.name}</h2>
        </div>
        <button type="button" onClick={onClose} className="ml-auto text-caption text-fg-tertiary hover:text-fg-primary">Close</button>
      </div>
      <p className="mt-2 text-caption text-fg-secondary">{r.what}</p>

      <div className="mt-3 rounded-lg bg-surface-2 px-3 py-2 text-caption">
        {r.status === "locked" ? (
          <span className="inline-flex items-center gap-1.5 text-fg-tertiary"><Lock size={12} /> Your role can&apos;t open this region, so its numbers are hidden.</span>
        ) : (
          <>
            <div className="text-fg-primary font-semibold">{count(r)} <span className="text-fg-tertiary font-normal">in the last 7 days</span></div>
            {typeof r.total === "number" && <div className="text-fg-tertiary">{r.total.toLocaleString("en-GB")} in total{r.lastAt ? ` · last ${ago(r.lastAt)}` : ""}</div>}
            {r.private && <div className="text-fg-tertiary">Private: only anonymised counts reach the brain.</div>}
          </>
        )}
      </div>

      <Section title="AI and rules used">{r.ai.join(" · ")}</Section>
      <Section title="Takes in">{r.reads.join(" · ")}</Section>
      <Section title="Gives out">{r.produces.join(" · ")}</Section>
      {(inbound.length > 0 || outbound.length > 0) && (
        <Section title="Connected to">
          <ul className="space-y-0.5">
            {inbound.map((f) => <li key={`in-${f.from}`}>{name(f.from)} <ArrowRight size={11} className="inline" /> here: {f.label}</li>)}
            {outbound.map((f) => <li key={`out-${f.to}`}>here <ArrowRight size={11} className="inline" /> {name(f.to)}: {f.label}</li>)}
          </ul>
        </Section>
      )}
      <Section title={<span className="inline-flex items-center gap-1"><Users size={11} /> Roles that can open it</span>}>
        {r.roles.length === 0 ? "No role" : r.roles.map((id) => roleNames.get(id) ?? id).join(", ")}
      </Section>
      {r.status !== "locked" && (
        <Link href={r.href} className="mt-3 inline-flex items-center gap-1.5 text-caption font-medium text-accent hover:underline" data-testid="brain-region-open">
          Open {r.name} <ExternalLink size={12} />
        </Link>
      )}
    </div>
  );
}

function Section({ title, children }: { title: ReactNode; children: ReactNode }) {
  return (
    <div className="mt-3">
      <div className="text-[11px] uppercase tracking-wide text-fg-tertiary font-semibold">{title}</div>
      <div className="mt-0.5 text-caption text-fg-secondary">{children}</div>
    </div>
  );
}

const REACH: Record<BrainRoleView["reach"], string> = {
  full: "Whole brain",
  department: "Its department",
  own: "One region",
  none: "No region"
};

/** Which role sees which part of the brain. Clicking a row lights up that role's regions. */
function RoleTable({ map, roleId, onPick }: { map: BrainMapResponse; roleId: string; onPick: (id: string) => void }) {
  const lobes = Object.keys(LOBES) as Lobe[];
  const byLobe = (r: BrainRoleView, l: Lobe) => {
    const all = map.regions.filter((x) => x.lobe === l);
    return { have: all.filter((x) => r.regions.includes(x.id)).length, of: all.length };
  };
  return (
    <div className="rounded-xl border border-border-subtle bg-surface overflow-hidden" data-testid="brain-roles">
      <div className="px-4 py-3 border-b border-border-subtle">
        <h2 className="text-body font-semibold">Which role reaches which part of the brain</h2>
        <p className="mt-0.5 text-caption text-fg-tertiary">Every role connects to the same brain, but each sees only its own part. Click a role to light up its regions.</p>
      </div>
      <div className="overflow-x-auto">
        <table className="w-full text-caption">
          <thead>
            <tr className="text-left text-fg-tertiary">
              <th className="px-4 py-2 font-medium">Role</th>
              <th className="px-2 py-2 font-medium">Reach</th>
              {lobes.map((l) => <th key={l} className="px-2 py-2 font-medium" style={{ color: LOBES[l].color }}>{LOBES[l].label}</th>)}
            </tr>
          </thead>
          <tbody>
            {map.roles.map((r) => (
              <tr key={r.roleId} onClick={() => onPick(r.roleId === roleId ? "" : r.roleId)}
                className={cn("border-t border-border-subtle cursor-pointer hover:bg-surface-2", r.roleId === roleId && "bg-surface-2")}>
                <td className="px-4 py-1.5 text-fg-primary font-medium whitespace-nowrap">{r.name}</td>
                <td className="px-2 py-1.5 text-fg-secondary whitespace-nowrap">{REACH[r.reach]} ({r.regions.length})</td>
                {lobes.map((l) => {
                  const { have, of } = byLobe(r, l);
                  return (
                    <td key={l} className="px-2 py-1.5">
                      <span className="inline-flex gap-0.5" aria-label={`${have} of ${of}`}>
                        {Array.from({ length: of }).map((_, i) => (
                          <span key={i} className="size-2 rounded-sm" style={{ backgroundColor: i < have ? LOBES[l].color : "var(--border-subtle)" }} />
                        ))}
                      </span>
                    </td>
                  );
                })}
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </div>
  );
}
