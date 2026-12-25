"use client";

// Draws the charts of the module analytics: the API says which type fits the
// data, this file draws it in plain SVG and HTML. One axis per chart, a legend
// for two or more series, a read-out on hover, touch and focus, and gaps where
// nothing was recorded. Targets are dashed, the comparison period is grey, so
// a plan or a past period never looks like a measurement.

import { useState, type ReactNode } from "react";
import { cn } from "@/lib/cn";
import { TRACK } from "@/components/charts/kit";
import { num, withUnit, type ModuleChart, type ModuleForecast, type ModulePoint, type ModuleSeries } from "@/lib/moduleAnalytics";

/** Brand lime (a deeper step of it on light), then hues that stay apart for colour-blind readers next to each other, the same on both themes. */
export const SERIES = ["var(--chart-1)", "#338ced", "#e76624", "#00a888", "#9887ef", "#e24d8b"];
const OTHER = "#7d7d79";
const LIME = SERIES[0];

type Drawn = ModuleSeries & { color: string };

/** At most six colours: what is left over becomes "Other" (the table still lists everything). */
function drawnSeries(chart: ModuleChart): { series: Drawn[]; value: (p: ModulePoint, key: string) => number | null } {
  const raw = (p: ModulePoint, key: string) => p.values[key] ?? null;
  const colour = (s: ModuleSeries, i: number) => s.role === "TARGET" ? "var(--fg-secondary)" : s.role === "PREVIOUS" ? "#8a8a86" : s.key === "__other" ? OTHER : SERIES[i];
  if (chart.type === "STACKED" && chart.series.length > SERIES.length) {
    const totals = chart.series.map((s) => ({ s, n: chart.points.reduce((a, p) => a + (raw(p, s.key) ?? 0), 0) })).sort((a, b) => b.n - a.n);
    const kept = totals.slice(0, SERIES.length - 1).map((x) => x.s.key);
    const shown = chart.series.filter((s) => kept.includes(s.key));
    const rest = chart.series.filter((s) => !kept.includes(s.key)).map((s) => s.key);
    return {
      series: [...shown.map((s, i) => ({ ...s, color: colour(s, i) })), { key: "__rest", label: "Other", role: "ACTUAL" as const, color: OTHER }],
      value: (p, key) => key === "__rest" ? rest.reduce((a, k) => a + (raw(p, k) ?? 0), 0) : raw(p, key)
    };
  }
  let n = 0;
  return { series: chart.series.map((s) => ({ ...s, color: s.role === "TARGET" || s.role === "PREVIOUS" ? colour(s, 0) : colour(s, n++) })), value: raw };
}

/** Axis ticks from 0 to just above the largest value. Things that are counted (<paramref name="whole"/>) never get a half. */
export function axisTicks(max: number, whole = false): number[] {
  if (!(max > 0)) return [0, 1];
  const raw = max / 3;
  const pow = 10 ** Math.floor(Math.log10(raw));
  const step = [1, 2, 2.5, 5, 10].map((m) => m * pow).filter((s) => !whole || Number.isInteger(s)).find((s) => s >= raw * 0.999) ?? (whole ? Math.ceil(raw) : raw);
  const out = [0];
  while (out[out.length - 1] < max * 0.999) out.push(+(out.length * step).toPrecision(12));
  return out;
}

/** True when every recorded value is a whole number. */
const whole = (chart: ModuleChart) => chart.points.every((p) => chart.series.every((s) => s.role === "AVERAGE" || Number.isInteger(p.values[s.key] ?? 0)));

function compact(n: number): string {
  const a = Math.abs(n);
  if (a >= 1_000_000) return `${+(n / 1_000_000).toFixed(1)}M`;
  if (a >= 10_000) return `${+(n / 1000).toFixed(0)}k`;
  if (a >= 1000) return `${+(n / 1000).toFixed(1)}k`;
  return String(+n.toFixed(2));
}

function Legend({ series, line }: { series: Drawn[]; line?: boolean }) {
  if (series.length < 2) return null;
  return (
    <ul className="mb-3 flex flex-wrap gap-x-4 gap-y-1 text-[12px] text-fg-secondary">
      {series.map((s) => (
        <li key={s.key} className="inline-flex items-center gap-1.5">
          {line
            ? <svg width="16" height="4" aria-hidden><line x1="0" x2="16" y1="2" y2="2" stroke={s.color} strokeWidth="2" strokeDasharray={s.role === "TARGET" ? "5 3" : undefined} /></svg>
            : <span className="inline-block size-2.5" style={{ background: s.color }} aria-hidden />}
          {s.label}
        </li>
      ))}
    </ul>
  );
}

function ReadOut({ label, left, flip, children }: { label: string; left: string; flip: boolean; children: ReactNode }) {
  return (
    <div className={cn("pointer-events-none absolute top-0 z-10 min-w-36 max-w-64 border border-border-subtle bg-surface-2 px-3 py-2 text-[12px] shadow-lg", flip ? "-translate-x-[calc(100%+10px)]" : "translate-x-[10px]")} style={{ left }}>
      <p className="mb-1 text-fg-tertiary">{label}</p>
      {children}
    </div>
  );
}

function ReadRow({ color, label, value }: { color?: string; label: string; value: string }) {
  return (
    <p className="flex items-center justify-between gap-4">
      <span className="inline-flex min-w-0 items-center gap-1.5 text-fg-secondary">{color && <span className="inline-block size-2 shrink-0" style={{ background: color }} aria-hidden />}<span className="truncate">{label}</span></span>
      <span className="shrink-0 tabular-nums text-fg-primary">{value}</span>
    </p>
  );
}

/** The plot area with its y-axis: ticks, hairlines, and the hovered position. */
function Plot({ ticks, height, count, hover, onHover, slots, label, children }: {
  ticks: number[]; height: number; count: number; hover: number | null; onHover: (i: number | null) => void;
  /** true: each point owns a slot (columns); false: points sit on the edges (lines). */
  slots: boolean; label: string; children: ReactNode;
}) {
  const top = ticks[ticks.length - 1];
  const pick = (x: number, el: HTMLElement) => {
    const r = el.getBoundingClientRect();
    const f = (x - r.left) / Math.max(1, r.width);
    onHover(Math.min(count - 1, Math.max(0, slots ? Math.floor(f * count) : Math.round(f * (count - 1)))));
  };
  return (
    <div className="flex gap-2">
      <div className="relative w-9 shrink-0 text-right text-[11px] tabular-nums text-fg-tertiary" style={{ height }} aria-hidden>
        {ticks.map((t) => <span key={t} className="absolute right-0 -translate-y-1/2" style={{ top: height - (t / top) * height }}>{compact(t)}</span>)}
      </div>
      <div className="relative min-w-0 flex-1 touch-pan-y outline-none focus-visible:ring-1 focus-visible:ring-[var(--accent)]" style={{ height }} tabIndex={0} role="group"
        aria-label={`${label}. Use the left and right arrow keys to read the values.`}
        onMouseMove={(e) => pick(e.clientX, e.currentTarget)} onMouseLeave={() => onHover(null)} onBlur={() => onHover(null)}
        onTouchStart={(e) => pick(e.touches[0].clientX, e.currentTarget)} onTouchMove={(e) => pick(e.touches[0].clientX, e.currentTarget)}
        onKeyDown={(e) => {
          if (e.key !== "ArrowLeft" && e.key !== "ArrowRight") return;
          e.preventDefault();
          onHover(Math.min(count - 1, Math.max(0, (hover ?? (e.key === "ArrowRight" ? -1 : count)) + (e.key === "ArrowRight" ? 1 : -1))));
        }}>
        {ticks.map((t) => <div key={t} className="absolute inset-x-0 border-t border-border-subtle" style={{ top: height - (t / top) * height }} aria-hidden />)}
        {children}
      </div>
    </div>
  );
}

/** Labels under a time axis: about six of them, never on top of each other. */
function TimeAxis({ labels, slots }: { labels: string[]; slots: boolean }) {
  const n = labels.length;
  const every = Math.max(1, Math.ceil(n / 6));
  const at = (i: number) => slots ? ((i + 0.5) / n) * 100 : n <= 1 ? 50 : (i / (n - 1)) * 100;
  return (
    <div className="mt-1.5 flex gap-2 text-[11px] text-fg-tertiary" aria-hidden>
      <span className="w-9 shrink-0" />
      <div className="relative h-4 min-w-0 flex-1 tabular-nums">
        {labels.map((l, i) => i % every !== 0 || (n > 6 && n - 1 - i < every / 2) ? null : (
          <span key={i} className={cn("absolute whitespace-nowrap", !slots && i === 0 && n > 1 ? "" : at(i) > 92 ? "-translate-x-full" : "-translate-x-1/2")} style={{ left: `${at(i)}%` }}>{l}</span>
        ))}
      </div>
    </div>
  );
}

/** Lines over time. Days without records are gaps; a day alone between gaps is a dot. */
function Lines({ chart, area }: { chart: ModuleChart; area?: boolean }) {
  const [hover, setHover] = useState<number | null>(null);
  const { series, value } = drawnSeries(chart);
  const pts = chart.points;
  const H = 210;
  const ticks = axisTicks(Math.max(0, ...pts.flatMap((p) => series.map((s) => value(p, s.key) ?? 0))), whole(chart));
  const top = ticks[ticks.length - 1];
  const x = (i: number) => pts.length <= 1 ? 500 : (i / (pts.length - 1)) * 1000;
  const y = (v: number) => H - (v / top) * H;
  const runs = (key: string) => {
    const out: number[][] = [];
    pts.forEach((p, i) => {
      if (value(p, key) == null) return;
      const last = out[out.length - 1];
      if (last && last[last.length - 1] === i - 1) last.push(i); else out.push([i]);
    });
    return out;
  };
  const path = (run: number[], key: string) => run.map((i, j) => `${j ? "L" : "M"}${x(i).toFixed(1)} ${y(value(pts[i], key)!).toFixed(1)}`).join(" ");
  const shown = hover != null ? pts[hover] : null;
  return (
    <div>
      <Legend series={series} line />
      <Plot ticks={ticks} height={H} count={pts.length} hover={hover} onHover={setHover} slots={false} label={chart.title}>
        <svg viewBox={`0 0 1000 ${H}`} preserveAspectRatio="none" className="absolute inset-0 h-full w-full overflow-visible" aria-hidden>
          {[...series].reverse().map((s) => runs(s.key).filter((r) => r.length > 1).map((r) => (
            <g key={`${s.key}${r[0]}`}>
              {area && s.role === "ACTUAL" && <path d={`${path(r, s.key)} L${x(r[r.length - 1])} ${H} L${x(r[0])} ${H} Z`} fill={s.color} fillOpacity={0.12} />}
              <path d={path(r, s.key)} fill="none" stroke={s.color} strokeWidth={s.role === "TARGET" ? 1.5 : 2} strokeDasharray={s.role === "TARGET" ? "6 4" : undefined}
                strokeLinejoin="round" strokeLinecap="round" vectorEffect="non-scaling-stroke" />
            </g>
          )))}
        </svg>
        {series.map((s) => runs(s.key).filter((r) => r.length === 1).map(([i]) => (
          <span key={`${s.key}${i}`} className="pointer-events-none absolute size-1.5 -translate-x-1/2 -translate-y-1/2 rounded-full" style={{ left: `${x(i) / 10}%`, top: y(value(pts[i], s.key)!), background: s.color }} aria-hidden />
        )))}
        {shown && hover != null && (
          <>
            <div className="pointer-events-none absolute inset-y-0 w-px bg-border-strong" style={{ left: `${x(hover) / 10}%` }} aria-hidden />
            {series.map((s) => value(shown, s.key) != null && (
              <span key={s.key} className="pointer-events-none absolute size-2.5 -translate-x-1/2 -translate-y-1/2 rounded-full ring-2 ring-[var(--bg-surface)]" style={{ left: `${x(hover) / 10}%`, top: y(value(shown, s.key)!), background: s.color }} aria-hidden />
            ))}
            <ReadOut label={shown.label} left={`${x(hover) / 10}%`} flip={hover > (pts.length - 1) / 2}>
              {series.map((s) => <ReadRow key={s.key} color={s.color} label={s.label} value={value(shown, s.key) == null ? "No record" : withUnit(value(shown, s.key), chart.unit)} />)}
            </ReadOut>
          </>
        )}
      </Plot>
      <TimeAxis labels={pts.map((p) => p.label)} slots={false} />
    </div>
  );
}

/** One column per period; the comparison period stands beside it, categories stack. */
function Columns({ chart, stacked }: { chart: ModuleChart; stacked?: boolean }) {
  const [hover, setHover] = useState<number | null>(null);
  const { series, value } = drawnSeries(chart);
  const pts = chart.points;
  const H = 210;
  const sum = (p: ModulePoint) => series.reduce((a, s) => a + (value(p, s.key) ?? 0), 0);
  const ticks = axisTicks(Math.max(0, ...pts.map((p) => stacked ? sum(p) : Math.max(0, ...series.map((s) => value(p, s.key) ?? 0)))), whole(chart));
  const top = ticks[ticks.length - 1];
  const shown = hover != null ? pts[hover] : null;
  const few = pts.length <= 8;
  return (
    <div>
      <Legend series={series} />
      <Plot ticks={ticks} height={H} count={pts.length} hover={hover} onHover={setHover} slots label={chart.title}>
        <div className="absolute inset-0 flex" aria-hidden>
          {pts.map((p, i) => (
            <div key={p.key} className={cn("flex h-full min-w-0 flex-1 items-end justify-center gap-[2px] transition-opacity", pts.length > 60 ? "px-0" : "px-[1px] sm:px-[2px]", hover != null && hover !== i && "opacity-45")}>
              {stacked
                ? (
                  <div className="flex h-full w-full max-w-6 flex-col-reverse gap-[2px]">
                    {series.map((s) => (value(p, s.key) ?? 0) > 0 && <span key={s.key} className="block w-full" style={{ height: `${(value(p, s.key)! / top) * 100}%`, minHeight: 1, background: s.color }} />)}
                  </div>
                )
                : series.map((s) => <span key={s.key} className="block w-full max-w-6 rounded-t-[3px]" style={{ height: `${((value(p, s.key) ?? 0) / top) * 100}%`, minHeight: (value(p, s.key) ?? 0) > 0 ? 2 : 0, background: s.color }} />)}
            </div>
          ))}
        </div>
        {shown && hover != null && (
          <ReadOut label={shown.label} left={`${((hover + 0.5) / pts.length) * 100}%`} flip={hover >= pts.length / 2}>
            {series.filter((s) => !stacked || (value(shown, s.key) ?? 0) > 0).map((s) => <ReadRow key={s.key} color={s.color} label={s.label} value={withUnit(value(shown, s.key), chart.unit)} />)}
            {stacked && series.length > 1 && <ReadRow label="Total" value={withUnit(sum(shown), chart.unit)} />}
          </ReadOut>
        )}
      </Plot>
      {few
        ? <div className="mt-1.5 flex gap-2 text-[11px] text-fg-tertiary" aria-hidden><span className="w-9 shrink-0" /><div className="flex min-w-0 flex-1">{pts.map((p) => <span key={p.key} className="min-w-0 flex-1 break-words px-0.5 text-center leading-tight">{p.label}</span>)}</div></div>
        : <TimeAxis labels={pts.map((p) => p.label)} slots />}
    </div>
  );
}

/** One row of a horizontal chart: a button when it opens something, plain otherwise. */
function Row({ onPick, title, children }: { onPick?: () => void; title: string; children: ReactNode }) {
  return onPick
    ? <button type="button" onClick={onPick} title={title} className="block w-full px-1 py-1 text-left hover:bg-surface-2 focus-visible:bg-surface-2">{children}</button>
    : <div className="px-1 py-1">{children}</div>;
}

const FIRST = 8;

/** A list of rows; a long one shows its first eight and opens on demand. */
function Rows({ points, children }: { points: ModulePoint[]; children: (p: ModulePoint) => ReactNode }) {
  const [all, setAll] = useState(false);
  const long = points.length > FIRST + 2;
  return (
    <>
      <ul className="space-y-1.5">{(long && !all ? points.slice(0, FIRST) : points).map((p) => <li key={p.key}>{children(p)}</li>)}</ul>
      {long && <button type="button" onClick={() => setAll((v) => !v)} aria-expanded={all} className="mt-2 px-1 py-1 text-caption text-[var(--accent)] hover:underline">{all ? `Show the first ${FIRST}` : `Show all ${points.length}`}</button>}
    </>
  );
}

type Pick = (p: ModulePoint) => (() => void) | undefined;

/** Named things, longest bar first; a cause chart adds the running share in words instead of a second axis. */
function Bars({ chart, pick }: { chart: ModuleChart; pick: Pick }) {
  const pareto = chart.type === "PARETO";
  const max = Math.max(1e-9, ...chart.points.map((p) => p.values.value ?? 0));
  return (
    <Rows points={chart.points}>
      {(p) => (
          <Row onPick={pick(p)} title={`Show only ${p.label}`}>
            <span className="flex items-baseline justify-between gap-3 text-caption">
              <span className="truncate text-fg-primary" title={p.label}>{p.label}</span>
              <span className="shrink-0 tabular-nums text-fg-primary">{withUnit(p.values.value, chart.unit === "%" ? "%" : "")}
                {pareto && <span className="text-fg-tertiary"> · {num(p.values.cumulative)}% so far</span>}
              </span>
            </span>
            <span className="mt-1 block h-2" style={{ background: TRACK }}><span className="block h-full rounded-r-[3px]" style={{ width: `${((p.values.value ?? 0) / max) * 100}%`, background: LIME }} /></span>
          </Row>
      )}
    </Rows>
  );
}

/** Actual against its target: the track is the target, the fill what was reached. */
function Progress({ chart, pick }: { chart: ModuleChart; pick: Pick }) {
  return (
    <Rows points={chart.points}>
      {(p) => {
        const [a, t] = [p.values.actual ?? 0, p.values.target ?? 0];
        const share = t > 0 ? (a / t) * 100 : 0;
        return (
            <Row onPick={pick(p)} title={`Show only ${p.label}`}>
              <span className="flex items-baseline justify-between gap-3 text-caption">
                <span className="truncate text-fg-primary" title={p.label}>{p.label}</span>
                <span className="shrink-0 tabular-nums text-fg-primary">{Math.round(share)}% <span className="text-fg-tertiary">· {num(a)} of {num(t)}</span></span>
              </span>
              <span className="mt-1 block h-2" style={{ background: TRACK }}><span className="block h-full rounded-r-[3px]" style={{ width: `${Math.min(100, share)}%`, background: LIME }} /></span>
            </Row>
        );
      }}
    </Rows>
  );
}

/** Categories stacked per named thing (not over time). */
function StackedRows({ chart, pick }: { chart: ModuleChart; pick: Pick }) {
  const { series, value } = drawnSeries(chart);
  const sum = (p: ModulePoint) => series.reduce((a, s) => a + (value(p, s.key) ?? 0), 0);
  const max = Math.max(1e-9, ...chart.points.map(sum));
  return (
    <div>
      <Legend series={series} />
      <Rows points={chart.points}>
        {(p) => {
          const parts = series.filter((s) => (value(p, s.key) ?? 0) > 0);
          const text = parts.map((s) => `${s.label} ${num(value(p, s.key))}`).join(" · ");
          return (
              <Row onPick={pick(p)} title={`Show only ${p.label}`}>
                <span className="flex items-baseline justify-between gap-3 text-caption"><span className="truncate text-fg-primary" title={p.label}>{p.label}</span><span className="shrink-0 tabular-nums text-fg-primary">{num(sum(p))}</span></span>
                <span className="mt-1 flex h-2.5 gap-[2px]" title={text}>{parts.map((s) => <span key={s.key} className="block h-full min-w-[2px]" style={{ width: `${(value(p, s.key)! / max) * 100}%`, background: s.color }} />)}</span>
                <span className="mt-1 block truncate text-[11px] text-fg-tertiary" title={text}>{text || "None"}</span>
              </Row>
          );
        }}
      </Rows>
    </div>
  );
}

/** Shares of a whole, each named with its value and share beside the ring. */
function Donut({ chart, pick }: { chart: ModuleChart; pick: Pick }) {
  const [hover, setHover] = useState<number | null>(null);
  const positive = chart.points.filter((p) => (p.values.value ?? 0) > 0);
  const kept = positive.length > SERIES.length ? positive.slice(0, SERIES.length - 1) : positive;
  const rest = positive.slice(kept.length).reduce((a, p) => a + (p.values.value ?? 0), 0);
  const parts = [...kept.map((p, i) => ({ p: p as ModulePoint | null, label: p.label, v: p.values.value!, color: p.key === "__other" ? OTHER : SERIES[i] })), ...(rest > 0 ? [{ p: null, label: "Other", v: rest, color: OTHER }] : [])];
  const total = parts.reduce((a, x) => a + x.v, 0);
  const R = 54;
  const C = 2 * Math.PI * R;
  let run = 0;
  const share = (v: number) => `${+((v / total) * 100).toFixed(1)}%`;
  const centre = hover != null ? parts[hover] : null;
  return (
    <div className="flex flex-wrap items-center gap-x-6 gap-y-4">
      <div className="relative size-36 shrink-0" onMouseLeave={() => setHover(null)}>
        <svg viewBox="0 0 140 140" className="size-full -rotate-90" aria-hidden>
          {parts.map((x, i) => {
            const len = (x.v / total) * C;
            const at = run;
            run += len;
            return <circle key={i} cx="70" cy="70" r={R} fill="none" stroke={x.color} strokeWidth={hover === i ? 20 : 16} strokeDasharray={`${Math.max(0.5, len - (parts.length > 1 ? 2 : 0))} ${C}`} strokeDashoffset={-at} onMouseEnter={() => setHover(i)} />;
          })}
        </svg>
        <div className="pointer-events-none absolute inset-0 grid place-content-center px-7 text-center">
          <span className="text-[20px] font-light leading-none tabular-nums text-fg-primary">{centre ? share(centre.v) : compact(total)}</span>
          <span className="mt-1 line-clamp-2 text-[11px] leading-tight text-fg-tertiary">{centre ? centre.label : chart.unit}</span>
        </div>
      </div>
      <ul className="min-w-44 flex-1">
        {parts.map((x, i) => (
          <li key={i} onMouseEnter={() => setHover(i)} onMouseLeave={() => setHover(null)}>
            <Row onPick={x.p ? pick(x.p) : undefined} title={`Show only ${x.label}`}>
              <span className="flex items-center gap-2 text-caption"><span className="size-2.5 shrink-0" style={{ background: x.color }} aria-hidden /><span className="min-w-0 flex-1 truncate text-fg-secondary" title={x.label}>{x.label}</span>
                <span className="shrink-0 tabular-nums text-fg-primary">{num(x.v)} <span className="text-fg-tertiary">· {share(x.v)}</span></span></span>
            </Row>
          </li>
        ))}
      </ul>
    </div>
  );
}

/** Rows × columns in one hue, stronger = more; cells without records are outlined, not coloured. */
function Heatmap({ chart }: { chart: ModuleChart }) {
  const cols = chart.series;
  const max = Math.max(1e-9, ...chart.points.flatMap((p) => cols.map((c) => p.values[c.key] ?? 0)));
  const numbers = cols.length <= 12;
  return (
    <div>
      <div className="overflow-x-auto">
        <table className="w-full border-separate text-[11px]" style={{ borderSpacing: 2, minWidth: 90 + cols.length * (numbers ? 40 : 26) }}>
          <thead><tr><th className="w-24"><span className="sr-only">Row</span></th>{cols.map((c) => <th key={c.key} scope="col" className="px-0.5 pb-1 text-center font-normal tabular-nums text-fg-tertiary">{numbers ? c.label : c.label.replace(":00", "")}</th>)}</tr></thead>
          <tbody>
            {chart.points.map((p) => (
              <tr key={p.key}>
                <th scope="row" className="max-w-36 truncate pr-2 text-left font-normal text-fg-secondary" title={p.label}>{p.label}</th>
                {cols.map((c) => {
                  const v = p.values[c.key];
                  const f = v == null ? 0 : v / max;
                  return (
                    <td key={c.key} title={`${p.label}, ${c.label}: ${v == null ? "no records" : withUnit(v, chart.unit)}`} className={cn("h-7 text-center tabular-nums", v == null && "border border-dashed border-border-subtle")}
                      style={v == null ? undefined : { background: v === 0 ? TRACK : `rgb(var(--chart-1-rgb) / ${(0.14 + 0.86 * f).toFixed(2)})`, color: f > 0.5 ? "#0C0C0C" : "var(--fg-primary)" }}>
                      {numbers && v != null ? compact(v) : <span className="sr-only">{v == null ? "no records" : num(v)}</span>}
                    </td>
                  );
                })}
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      <p className="mt-2 flex items-center gap-2 text-[11px] text-fg-tertiary" aria-hidden>0 <span className="h-2 w-24" style={{ background: "linear-gradient(90deg, rgb(var(--chart-1-rgb) / .14), rgb(var(--chart-1-rgb)))" }} /> {withUnit(max, chart.unit)}</p>
    </div>
  );
}

/** Two measures of the same day; both axes start near their smallest value and say so in their ticks. */
function Scatter({ chart }: { chart: ModuleChart }) {
  const [hover, setHover] = useState<number | null>(null);
  const [sx, sy] = chart.series;
  const pts = chart.points.filter((p) => p.values.x != null && p.values.y != null);
  const span = (k: "x" | "y") => {
    const v = pts.map((p) => p.values[k]!);
    const [lo, hi] = [Math.min(...v), Math.max(...v)];
    const pad = (hi - lo || Math.abs(hi) || 1) * 0.08;
    return { lo: Math.max(0, lo - pad), hi: hi + pad };
  };
  const [ax, ay] = [span("x"), span("y")];
  const px = (v: number) => ((v - ax.lo) / (ax.hi - ax.lo)) * 100;
  const py = (v: number) => 100 - ((v - ay.lo) / (ay.hi - ay.lo)) * 100;
  const at = (a: { lo: number; hi: number }) => [0, 0.5, 1].map((f) => a.lo + (a.hi - a.lo) * f);
  const shown = hover != null ? pts[hover] : null;
  return (
    <div>
      <p className="mb-2 text-[11px] text-fg-tertiary">↑ {sy.label}</p>
      <div className="flex gap-2">
        <div className="relative w-9 shrink-0 text-right text-[11px] tabular-nums text-fg-tertiary" style={{ height: 210 }} aria-hidden>
          {at(ay).map((v) => <span key={v} className="absolute right-0 -translate-y-1/2" style={{ top: `${py(v)}%` }}>{compact(+v.toPrecision(3))}</span>)}
        </div>
        <div className="relative min-w-0 flex-1 border-b border-l border-border-subtle" style={{ height: 210 }}>
          {at(ay).slice(1).map((v) => <div key={v} className="absolute inset-x-0 border-t border-border-subtle" style={{ top: `${py(v)}%` }} aria-hidden />)}
          {pts.map((p, i) => (
            <button key={p.key} type="button" aria-label={`${p.label}: ${sx.label} ${num(p.values.x)}, ${sy.label} ${num(p.values.y)}`} onMouseEnter={() => setHover(i)} onMouseLeave={() => setHover(null)} onFocus={() => setHover(i)} onBlur={() => setHover(null)}
              className="absolute grid size-6 -translate-x-1/2 -translate-y-1/2 place-content-center outline-none" style={{ left: `${px(p.values.x!)}%`, top: `${py(p.values.y!)}%` }}>
              <span className={cn("block size-2.5 rounded-full ring-2 ring-[var(--bg-surface)] transition-transform", hover === i && "scale-150")} style={{ background: LIME, opacity: hover == null || hover === i ? 1 : 0.5 }} />
            </button>
          ))}
          {shown && (
            <ReadOut label={shown.label} left={`${px(shown.values.x!)}%`} flip={px(shown.values.x!) > 50}>
              <ReadRow label={sx.label} value={num(shown.values.x)} /><ReadRow label={sy.label} value={num(shown.values.y)} />
            </ReadOut>
          )}
        </div>
      </div>
      <div className="mt-1.5 flex gap-2 text-[11px] text-fg-tertiary"><span className="w-9 shrink-0" />
        <div className="flex min-w-0 flex-1 justify-between tabular-nums" aria-hidden>{at(ax).map((v) => <span key={v}>{compact(+v.toPrecision(3))}</span>)}</div></div>
      <p className="mt-1 text-right text-[11px] text-fg-tertiary">{sx.label} →</p>
    </div>
  );
}

const OVER_TIME = /^\d{4}-\d{2}-\d{2}$/;

/** Draws a chart of the module analytics. <paramref name="onDrill"/> gets the value of the chart's drill filter. */
export function ModuleChartView({ chart, onDrill }: { chart: ModuleChart; onDrill?: (filter: string, value: string) => void }) {
  if (!chart.hasData) return <p className="py-10 text-center text-caption text-fg-tertiary">Nothing recorded in this period.</p>;
  const pick: Pick = (p) => onDrill && chart.drillFilter && p.drill ? () => onDrill(chart.drillFilter!, p.drill!) : undefined;
  switch (chart.type) {
    case "LINE": return <Lines chart={chart} />;
    case "AREA": return <Lines chart={chart} area />;
    case "COLUMN": return <Columns chart={chart} />;
    case "STACKED": return chart.points.every((p) => OVER_TIME.test(p.key)) ? <Columns chart={chart} stacked /> : <StackedRows chart={chart} pick={pick} />;
    case "DONUT": return <Donut chart={chart} pick={pick} />;
    case "HEATMAP": return <Heatmap chart={chart} />;
    case "PROGRESS": return <Progress chart={chart} pick={pick} />;
    case "SCATTER": return <Scatter chart={chart} />;
    default: return <Bars chart={chart} pick={pick} />;
  }
}

/** Recorded days as a solid line, the estimate dashed with its likely range as a band, split by a line named "Today". */
export function ForecastView({ f, day }: { f: ModuleForecast; day: (d: string) => string }) {
  const [hover, setHover] = useState<number | null>(null);
  const past = f.history.slice(-30);
  const all = [...past.map((h) => ({ date: h.date, value: h.value as number | null, e: null as (typeof f.points)[number] | null })), ...f.points.map((e) => ({ date: e.date, value: null as number | null, e }))];
  const H = 210;
  const ticks = axisTicks(Math.max(0, ...past.map((h) => h.value), ...f.points.map((p) => p.high)));
  const top = ticks[ticks.length - 1];
  const x = (i: number) => (all.length <= 1 ? 0.5 : i / (all.length - 1)) * 1000;
  const y = (v: number) => H - (v / top) * H;
  const n = past.length;
  const line = (v: number[], from: number) => v.map((q, i) => `${i ? "L" : "M"}${x(from + i).toFixed(1)} ${y(q).toFixed(1)}`).join(" ");
  const band = `${line(f.points.map((p) => p.high), n)} ${f.points.map((p, i) => ({ p, i })).reverse().map(({ p, i }) => `L${x(n + i).toFixed(1)} ${y(p.low).toFixed(1)}`).join(" ")} Z`;
  const shown = hover != null ? all[hover] : null;
  const split = (x(n - 1) + x(n)) / 20;
  return (
    <div>
      <ul className="mb-3 flex flex-wrap gap-x-4 gap-y-1 text-[12px] text-fg-secondary">
        <li className="inline-flex items-center gap-1.5"><span className="inline-block h-0.5 w-4" style={{ background: LIME }} aria-hidden />Recorded</li>
        <li className="inline-flex items-center gap-1.5"><svg width="16" height="4" aria-hidden><line x1="0" x2="16" y1="2" y2="2" stroke={SERIES[1]} strokeWidth="2" strokeDasharray="4 3" /></svg>Estimate</li>
        <li className="inline-flex items-center gap-1.5"><span className="inline-block h-2.5 w-4" style={{ background: SERIES[1], opacity: 0.25 }} aria-hidden />Likely range</li>
      </ul>
      <Plot ticks={ticks} height={H} count={all.length} hover={hover} onHover={setHover} slots={false} label={f.title}>
        <svg viewBox={`0 0 1000 ${H}`} preserveAspectRatio="none" className="absolute inset-0 h-full w-full overflow-visible" aria-hidden>
          <path d={band} fill={SERIES[1]} fillOpacity={0.22} />
          <path d={line(past.map((h) => h.value), 0)} fill="none" stroke={LIME} strokeWidth={2} strokeLinejoin="round" vectorEffect="non-scaling-stroke" />
          <path d={line(f.points.map((p) => p.estimate), n)} fill="none" stroke={SERIES[1]} strokeWidth={2} strokeDasharray="6 4" vectorEffect="non-scaling-stroke" />
        </svg>
        <div className="pointer-events-none absolute inset-y-0 border-l border-dashed border-border-strong" style={{ left: `${split}%` }} aria-hidden><span className="absolute bottom-1 left-1.5 whitespace-nowrap text-[11px] text-fg-tertiary">Estimate</span></div>
        {shown && hover != null && (
          <>
            <div className="pointer-events-none absolute inset-y-0 w-px bg-border-strong" style={{ left: `${x(hover) / 10}%` }} aria-hidden />
            <ReadOut label={day(shown.date)} left={`${x(hover) / 10}%`} flip={hover > (all.length - 1) / 2}>
              {shown.e
                ? <><ReadRow color={SERIES[1]} label="Estimate" value={withUnit(shown.e.estimate, f.unit)} /><ReadRow label="Likely range" value={`${num(shown.e.low)} – ${num(shown.e.high)}`} /></>
                : <ReadRow color={LIME} label="Recorded" value={withUnit(shown.value, f.unit)} />}
            </ReadOut>
          </>
        )}
      </Plot>
      <TimeAxis labels={all.map((a) => day(a.date))} slots={false} />
    </div>
  );
}
