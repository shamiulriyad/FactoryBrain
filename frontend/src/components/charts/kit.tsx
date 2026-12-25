"use client";

// The chart kit for the signed-in app: a chart card with room for a range
// toggle, several series over time (lines with a crosshair read-out), and
// columns per category with an optional target line. Plain SVG and HTML, no
// chart library. Brand lime is the first series; every chart has a legend or
// direct labels, a hover read-out and a text table for screen readers, so
// nothing depends on colour alone.

import { useState, type ReactNode } from "react";
import { cn } from "@/lib/cn";

/** First series: lime, a deeper step of it on the light theme. */
export const LIME = "var(--chart-1)";
/** Second series, the same on both themes (checked against the first for colour-blind separation). */
export const BLUE = "#338ced";
export const TRACK = "var(--bg-surface-3)";

export const fmt = (n: number) => n.toLocaleString("en-US");

/** A chart card: title and a one-line note on the left, controls (a range toggle) on the right. */
export function ChartCard({ title, hint, right, children, className, testId }: {
  title: string; hint?: ReactNode; right?: ReactNode; children: ReactNode; className?: string; testId?: string;
}) {
  return (
    <section className={cn("min-w-0 border border-border-subtle bg-surface-1 p-5", className)} data-testid={testId}>
      <div className="mb-4 flex flex-wrap items-start justify-between gap-3">
        <div className="min-w-0">
          <h3 className="text-[14px] font-medium text-fg-primary">{title}</h3>
          {hint && <p className="text-caption text-fg-tertiary">{hint}</p>}
        </div>
        {right}
      </div>
      {children}
    </section>
  );
}

/** A small segmented control for time ranges (6H · 24H · 3D · 7D). */
export function RangeToggle<T extends string>({ options, value, onChange, label, testId }: {
  options: { value: T; label: string }[]; value: T | null; onChange: (v: T) => void; label: string; testId?: string;
}) {
  return (
    <div role="group" aria-label={label} className="inline-flex shrink-0 border border-border-subtle" data-testid={testId}>
      {options.map((o) => (
        <button key={o.value} type="button" aria-pressed={value === o.value} onClick={() => onChange(o.value)}
          className={cn("h-7 min-w-9 px-2 font-[family-name:var(--font-plex-mono)] text-[11px] tracking-wide transition-colors",
            value === o.value ? "bg-accent text-[var(--accent-fg-on-bg)]" : "text-fg-secondary hover:bg-surface-2 hover:text-fg-primary")}>
          {o.label}
        </button>
      ))}
    </div>
  );
}

export type ChartSeries = { key: string; label: string; color: string };
export type ChartPoint = { key: string; /** full label for the read-out */ label: string; /** short axis label */ tick: string; values: Record<string, number | null> };

/**
 * Several series over time, one line each (the first also lightly filled), with
 * a crosshair read-out of every series on hover or touch. One y-axis only:
 * every series must share the unit.
 */
export function TrendLines({ points, series, unit = "", height = 200, caption, summary, testId }: {
  points: ChartPoint[]; series: ChartSeries[]; unit?: string; height?: number; caption: string;
  /** Shown top right when nothing is hovered (defaults to the first and last tick). */
  summary?: ReactNode; testId?: string;
}) {
  const [hover, setHover] = useState<number | null>(null);
  const W = 1000;
  const H = height;
  const max = Math.max(1, ...points.flatMap((p) => series.map((s) => p.values[s.key] ?? 0)));
  const ticks = niceTicks(max);
  const top = ticks[ticks.length - 1];
  const x = (i: number) => (points.length <= 1 ? W / 2 : (i / (points.length - 1)) * W);
  const y = (v: number) => H - (v / top) * H;
  const pct = (i: number) => `${(x(i) / W) * 100}%`;
  const pathOf = (key: string) => {
    let d = "";
    let pen = false;
    points.forEach((p, i) => {
      const v = p.values[key];
      if (v == null) { pen = false; return; }
      d += `${pen ? "L" : "M"}${x(i).toFixed(1)} ${y(v).toFixed(1)} `;
      pen = true;
    });
    return d.trim();
  };
  const first = series[0];
  const area = first && points.length > 1 && points.every((p) => p.values[first.key] != null) ? `${pathOf(first.key)} L${W} ${H} L0 ${H} Z` : null;
  const gradId = `g-${(testId ?? caption).replace(/[^a-z0-9]/gi, "")}`;
  const tickEvery = Math.max(1, Math.ceil(points.length / 7));
  const shown = hover != null ? points[hover] : null;
  const pick = (clientX: number, el: HTMLElement) => {
    const r = el.getBoundingClientRect();
    const i = Math.round(((clientX - r.left) / Math.max(1, r.width)) * (points.length - 1));
    setHover(Math.min(points.length - 1, Math.max(0, i)));
  };
  return (
    <figure data-testid={testId}>
      <div className="mb-3 flex flex-wrap items-center justify-between gap-x-4 gap-y-1 text-[12px]">
        <ul className="flex flex-wrap gap-x-4 gap-y-1 text-fg-secondary">
          {series.map((s) => (
            <li key={s.key} className="inline-flex items-center gap-1.5">
              <span className="inline-block h-0.5 w-3.5" style={{ background: s.color }} aria-hidden />{s.label}
            </li>
          ))}
        </ul>
        <span className="tabular-nums text-fg-tertiary">{shown ? shown.label : summary ?? (points.length ? `${points[0].tick} – ${points[points.length - 1].tick}` : "")}</span>
      </div>
      <div className="flex gap-2">
        <div className="relative w-9 shrink-0 text-right text-[11px] tabular-nums text-fg-tertiary" style={{ height: H }} aria-hidden>
          {ticks.map((t) => <span key={t} className="absolute right-0 -translate-y-1/2" style={{ top: y(t) }}>{compact(t)}</span>)}
        </div>
        <div className="relative flex-1 touch-pan-y" style={{ height: H }}
          onMouseMove={(e) => pick(e.clientX, e.currentTarget)} onMouseLeave={() => setHover(null)}
          onTouchStart={(e) => pick(e.touches[0].clientX, e.currentTarget)} onTouchMove={(e) => pick(e.touches[0].clientX, e.currentTarget)}
          onTouchEnd={() => setHover(null)}>
          {ticks.map((t) => <div key={t} className="absolute inset-x-0 border-t border-border-subtle" style={{ top: y(t) }} aria-hidden />)}
          <svg viewBox={`0 0 ${W} ${H}`} preserveAspectRatio="none" className="absolute inset-0 h-full w-full overflow-visible" aria-hidden>
            {area && first && (
              <>
                <defs>
                  <linearGradient id={gradId} x1="0" x2="0" y1="0" y2="1">
                    <stop offset="0%" stopColor={first.color} stopOpacity="0.22" />
                    <stop offset="100%" stopColor={first.color} stopOpacity="0" />
                  </linearGradient>
                </defs>
                <path d={area} fill={`url(#${gradId})`} />
              </>
            )}
            {[...series].reverse().map((s) => (
              <path key={s.key} d={pathOf(s.key)} fill="none" stroke={s.color} strokeWidth={2} strokeLinejoin="round" strokeLinecap="round" vectorEffect="non-scaling-stroke" />
            ))}
          </svg>
          {shown && hover != null && (
            <>
              <div className="pointer-events-none absolute inset-y-0 w-px bg-border-strong" style={{ left: pct(hover) }} aria-hidden />
              {series.map((s) => shown.values[s.key] != null && (
                <span key={s.key} className="pointer-events-none absolute size-2.5 -translate-x-1/2 -translate-y-1/2 rounded-full ring-2 ring-[var(--bg-surface)]"
                  style={{ left: pct(hover), top: y(shown.values[s.key]!), background: s.color }} aria-hidden />
              ))}
              <div className={cn("pointer-events-none absolute top-0 z-10 min-w-40 border border-border-subtle bg-surface-2 px-3 py-2 text-[12px] shadow-lg",
                  hover > (points.length - 1) / 2 ? "-translate-x-[calc(100%+10px)]" : "translate-x-[10px]")}
                style={{ left: pct(hover) }}>
                <p className="mb-1 text-fg-tertiary">{shown.label}</p>
                {series.map((s) => (
                  <p key={s.key} className="flex items-center justify-between gap-4">
                    <span className="inline-flex items-center gap-1.5 text-fg-secondary"><span className="inline-block size-2" style={{ background: s.color }} aria-hidden />{s.label}</span>
                    <span className="tabular-nums text-fg-primary">{shown.values[s.key] == null ? "—" : `${fmt(shown.values[s.key]!)}${unit}`}</span>
                  </p>
                ))}
              </div>
            </>
          )}
        </div>
      </div>
      <div className="mt-1.5 flex gap-2 text-[11px] text-fg-tertiary" aria-hidden>
        <span className="w-9 shrink-0" />
        <div className="relative h-4 flex-1 tabular-nums">
          {points.map((p, i) => {
            const last = i === points.length - 1;
            if (!(i % tickEvery === 0 || last)) return null;
            if (!last && i !== 0 && points.length - 1 - i < tickEvery) return null; // too close to the last tick
            return (
              <span key={p.key} className={cn("absolute whitespace-nowrap", i === 0 ? "" : last ? "-translate-x-full" : "-translate-x-1/2")} style={{ left: pct(i) }}>
                {p.tick}
              </span>
            );
          })}
        </div>
      </div>
      <table className="sr-only">
        <caption>{caption}</caption>
        <thead><tr><th>Time</th>{series.map((s) => <th key={s.key}>{s.label}</th>)}</tr></thead>
        <tbody>{points.map((p) => <tr key={p.key}><td>{p.label}</td>{series.map((s) => <td key={s.key}>{p.values[s.key] ?? "—"}</td>)}</tr>)}</tbody>
      </table>
    </figure>
  );
}

export type ColumnRow = { key: string; label: string; value: number; note?: ReactNode; href?: string; muted?: boolean };

/**
 * One column per category with its value above it, and an optional limit line
 * (a target or a ceiling) drawn across. Hover or focus a column to bring it forward.
 */
export function Columns({ rows, limit, unit = "", height = 170, caption, color = LIME, onPick, testId }: {
  rows: ColumnRow[]; limit?: { value: number; label: string } | null; unit?: string; height?: number; caption: string; color?: string;
  onPick?: (key: string) => void; testId?: string;
}) {
  const [hover, setHover] = useState<number | null>(null);
  const H = height;
  const max = Math.max(1, limit?.value ?? 0, ...rows.map((r) => r.value));
  const ticks = niceTicks(max);
  const top = ticks[ticks.length - 1];
  const y = (v: number) => H - (v / top) * H;
  const labelAll = rows.length <= 10;
  // Many columns: name every n-th one (all of them on hover and in the table).
  const labelEvery = rows.length > 8 ? Math.ceil(rows.length / 7) : 1;
  return (
    <figure data-testid={testId}>
      <div className="flex gap-2">
        <div className="relative w-9 shrink-0 text-right text-[11px] tabular-nums text-fg-tertiary" style={{ height: H }} aria-hidden>
          {ticks.map((t) => <span key={t} className="absolute right-0 -translate-y-1/2" style={{ top: y(t) }}>{compact(t)}</span>)}
        </div>
        <div className="relative flex-1" style={{ height: H }} onMouseLeave={() => setHover(null)}>
          {ticks.map((t) => <div key={t} className="absolute inset-x-0 border-t border-border-subtle" style={{ top: y(t) }} aria-hidden />)}
          <div className="absolute inset-0 flex items-end justify-around gap-3 px-1">
            {rows.map((r, i) => (
              <button key={r.key} type="button" className="relative flex h-full flex-1 flex-col items-center justify-end focus-visible:outline-none"
                onMouseEnter={() => setHover(i)} onFocus={() => setHover(i)} onBlur={() => setHover(null)}
                onClick={onPick ? () => onPick(r.key) : undefined} tabIndex={onPick ? 0 : -1}
                aria-label={`${r.label}: ${fmt(r.value)}${unit}`}>
                {(labelAll || hover === i) && <span className="mb-1 text-[11px] tabular-nums text-fg-primary">{fmt(r.value)}{unit}</span>}
                <span className={cn("block w-full max-w-12 transition-opacity", hover != null && hover !== i && "opacity-40")}
                  style={{ height: `${(r.value / top) * 100}%`, minHeight: r.value > 0 ? 2 : 0, background: r.muted ? TRACK : color, borderRadius: "4px 4px 0 0" }} />
              </button>
            ))}
          </div>
          {limit && limit.value > 0 && (
            <div className="pointer-events-none absolute inset-x-0 border-t border-dashed border-fg-secondary" style={{ top: y(limit.value) }} aria-hidden>
              <span className="absolute -top-5 right-0 bg-surface-1 px-1 text-[11px] text-fg-secondary">{limit.label}</span>
            </div>
          )}
        </div>
      </div>
      <div className="mt-2 flex gap-2" aria-hidden>
        <span className="w-9 shrink-0" />
        <div className="flex flex-1 justify-around gap-3 px-1 text-center text-[11px]">
          {rows.map((r, i) => (
            <div key={r.key} className={cn("min-w-0 flex-1", hover === i ? "text-fg-primary" : "text-fg-tertiary")}>
              <p className={labelEvery > 1 ? "whitespace-nowrap" : "truncate"} title={r.label}>{i % labelEvery === 0 || hover === i ? r.label : "\u00a0"}</p>
              {r.note && <div className="mt-0.5 truncate">{r.note}</div>}
            </div>
          ))}
        </div>
      </div>
      <table className="sr-only">
        <caption>{caption}</caption>
        <thead><tr><th>Category</th><th>Value</th></tr></thead>
        <tbody>{rows.map((r) => <tr key={r.key}><td>{r.label}</td><td>{r.value}{unit}</td></tr>)}</tbody>
      </table>
    </figure>
  );
}

/** Parts of a whole in one thin bar (e.g. machine states), each named with its count below. */
export function PartsBar({ parts, label }: { parts: { label: string; value: number; color: string }[]; label: string }) {
  const total = parts.reduce((s, p) => s + p.value, 0);
  const shown = parts.filter((p) => p.value > 0);
  return (
    <div>
      <div className="flex h-2.5 w-full gap-[2px]" style={{ background: total ? undefined : TRACK }} role="img"
        aria-label={`${label}: ${shown.map((p) => `${p.value} ${p.label}`).join(", ") || "none"}`}>
        {shown.map((p) => <div key={p.label} style={{ width: `${(p.value / total) * 100}%`, background: p.color }} />)}
      </div>
      <ul className="mt-3 flex flex-wrap gap-x-4 gap-y-1 text-[12px] text-fg-secondary">
        {parts.map((p) => (
          <li key={p.label} className="inline-flex items-center gap-1.5">
            <span className="inline-block size-2.5" style={{ background: p.color }} aria-hidden />
            {p.label} <span className="tabular-nums text-fg-primary">{fmt(p.value)}</span>
          </li>
        ))}
      </ul>
    </div>
  );
}

/** Whole-number axis ticks from 0 to just above `max` (about four of them). */
export function niceTicks(max: number): number[] {
  const raw = max / 3;
  const pow = 10 ** Math.floor(Math.log10(raw));
  const step = Math.max(1, [1, 2, 2.5, 5, 10].map((m) => m * pow).find((s) => s >= raw) ?? raw);
  const out: number[] = [];
  for (let t = 0; t <= max + step * 0.001 || out.length < 2; t += step) out.push(Math.round(t));
  if (out[out.length - 1] < max) out.push(Math.round(out[out.length - 1] + step));
  return out;
}

function compact(n: number): string {
  if (n >= 1_000_000) return `${+(n / 1_000_000).toFixed(1)}M`;
  if (n >= 10_000) return `${Math.round(n / 1000)}k`;
  if (n >= 1000) return `${+(n / 1000).toFixed(1)}k`;
  return String(n);
}

const MONTHS = ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"];

/** Dhaka-time labels for the start of a bucket: tick "14:00" or "22 Dec"; full "22 Dec, 14:00–15:00". */
export function dhakaBucketLabels(iso: string, bucket: "HOUR" | "DAY"): { tick: string; label: string } {
  const t = new Date(new Date(iso).getTime() + 6 * 3600_000);
  const day = `${t.getUTCDate()} ${MONTHS[t.getUTCMonth()]}`;
  if (bucket === "DAY") return { tick: day, label: day };
  const hh = (n: number) => `${String(n % 24).padStart(2, "0")}:00`;
  const h = t.getUTCHours();
  return { tick: hh(h), label: `${day}, ${hh(h)}–${hh(h + 1)}` };
}

/** Short date label for a yyyy-mm-dd day: "22 Dec". */
export function dayLabel(date: string): string {
  const [, m, d] = date.split("-").map(Number);
  return m && d ? `${d} ${MONTHS[m - 1]}` : date;
}
