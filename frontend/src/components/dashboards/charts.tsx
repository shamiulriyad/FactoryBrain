"use client";

// Small, dependency-free charts for the home dashboards. One lime series against
// a grey track: counted against target, present against scheduled. Numbers are
// always written next to the marks, and every chart has a text version for
// screen readers, so nothing depends on colour alone.

import { useState, type ReactNode } from "react";
import { cn } from "@/lib/cn";

const LIME = "var(--chart-1)";
const TRACK = "var(--bg-surface-3)";

const fmt = (n: number) => n.toLocaleString("en-US");

/** A thin bar: `value` of `max`, with an optional marker (e.g. where the target sits by now). */
export function Meter({ value, max, marker, label, className }: { value: number; max: number; marker?: number | null; label: string; className?: string }) {
  const share = max > 0 ? Math.min(1, Math.max(0, value / max)) : 0;
  const mark = marker != null && max > 0 ? Math.min(1, Math.max(0, marker / max)) : null;
  return (
    <div className={cn("relative h-2 w-full", className)} style={{ background: TRACK }} role="img" aria-label={label}>
      <div className="absolute inset-y-0 left-0" style={{ width: `${share * 100}%`, background: LIME }} />
      {mark != null && <div className="absolute -inset-y-1 w-0.5 bg-fg-primary" style={{ left: `calc(${mark * 100}% - 1px)` }} aria-hidden />}
    </div>
  );
}

export type LineBar = { id: string; name: string; target: number; actual: number | null; pct: number | null; state?: ReactNode; href?: string };

/** Each line's counted pieces against its target for the day. */
export function LineBars({ rows, testId }: { rows: LineBar[]; testId?: string }) {
  const max = Math.max(1, ...rows.map((r) => Math.max(r.target, r.actual ?? 0)));
  return (
    <div data-testid={testId}>
      <ul className="space-y-4">
        {rows.map((r) => (
          <li key={r.id}>
            <div className="mb-1.5 flex items-baseline justify-between gap-3 text-caption">
              <span className="truncate font-medium text-fg-primary">{r.name}</span>
              <span className="flex shrink-0 items-center gap-2 tabular-nums text-fg-secondary">
                <span><span className="text-fg-primary">{r.actual == null ? "No data" : fmt(r.actual)}</span> / {fmt(r.target)}</span>
                <span className="w-14 text-right text-fg-primary">{r.pct == null ? "—" : `${Math.round(r.pct)} %`}</span>
                {r.state}
              </span>
            </div>
            <div className="relative h-2.5" style={{ background: TRACK, width: `${(r.target / max) * 100}%`, minWidth: "2px" }}>
              <div className="absolute inset-y-0 left-0" style={{ width: `${r.target > 0 ? Math.min(100, ((r.actual ?? 0) / r.target) * 100) : 0}%`, background: LIME }} />
            </div>
          </li>
        ))}
      </ul>
      <Legend items={[{ label: "Counted", swatch: LIME }, { label: "Target", swatch: TRACK }]} />
    </div>
  );
}

/** Pieces per hour today: one column per hour, with a hover read-out. */
export function HourlyColumns({ points, testId }: { points: { hour: string; label: string; pieces: number }[]; testId?: string }) {
  const [hover, setHover] = useState<number | null>(null);
  const max = Math.max(1, ...points.map((p) => p.pieces));
  const ticks = niceTicks(max);
  const top = ticks[ticks.length - 1];
  const H = 140;
  const total = points.reduce((s, p) => s + p.pieces, 0);
  const shown = hover != null ? points[hover] : null;
  return (
    <figure data-testid={testId}>
      <div className="mb-2 flex items-baseline justify-between gap-3 text-caption">
        <span className="text-fg-tertiary">{shown ? shown.label : `${points.length} hours`}</span>
        <span className="tabular-nums text-fg-primary">{shown ? `${fmt(shown.pieces)} pieces` : `${fmt(total)} pieces in all`}</span>
      </div>
      <div className="relative flex gap-2">
        <div className="relative w-8 shrink-0 text-right text-[11px] tabular-nums text-fg-tertiary" style={{ height: H }} aria-hidden>
          {ticks.map((t) => <span key={t} className="absolute right-0 -translate-y-1/2" style={{ top: H - (t / top) * H }}>{fmt(t)}</span>)}
        </div>
        <div className="relative flex-1" style={{ height: H }} onMouseLeave={() => setHover(null)}>
          {ticks.map((t) => <div key={t} className="absolute inset-x-0 border-t border-border-subtle" style={{ top: H - (t / top) * H }} aria-hidden />)}
          <div className="absolute inset-0 flex items-end gap-[2px]">
            {points.map((p, i) => (
              <button
                key={p.hour}
                type="button"
                className="group relative flex h-full flex-1 items-end focus-visible:outline-none"
                onMouseEnter={() => setHover(i)}
                onFocus={() => setHover(i)}
                onBlur={() => setHover(null)}
                aria-label={`${p.label}: ${fmt(p.pieces)} pieces`}
              >
                <span
                  className={cn("block w-full transition-opacity", hover != null && hover !== i && "opacity-40")}
                  style={{ height: `${(p.pieces / top) * 100}%`, minHeight: p.pieces > 0 ? 2 : 0, background: LIME, borderRadius: "2px 2px 0 0" }}
                />
              </button>
            ))}
          </div>
        </div>
      </div>
      <div className="mt-1.5 flex gap-2 text-[11px] text-fg-tertiary" aria-hidden>
        <span className="w-8 shrink-0" />
        <div className="flex flex-1 justify-between tabular-nums">
          <span>{points[0]?.label.split(/[–-]/)[0]}</span>
          {points.length > 2 && <span>{points[Math.floor(points.length / 2)]?.label.split(/[–-]/)[0]}</span>}
          <span>{points[points.length - 1]?.label.split(/[–-]/)[0]}</span>
        </div>
      </div>
      <table className="sr-only">
        <caption>Pieces counted per hour today</caption>
        <thead><tr><th>Hour</th><th>Pieces</th></tr></thead>
        <tbody>{points.map((p) => <tr key={p.hour}><td>{p.label}</td><td>{p.pieces}</td></tr>)}</tbody>
      </table>
    </figure>
  );
}

/** Parts of a whole in status colours (machine states). Each part is named in the legend with its count. */
export function StatusStack({ parts, label }: { parts: { label: string; value: number; color: string }[]; label: string }) {
  const total = parts.reduce((s, p) => s + p.value, 0);
  const shown = parts.filter((p) => p.value > 0);
  return (
    <div>
      <div className="flex h-2.5 w-full gap-[2px]" style={{ background: total ? undefined : TRACK }} role="img" aria-label={`${label}: ${shown.map((p) => `${p.value} ${p.label}`).join(", ") || "none"}`}>
        {shown.map((p) => <div key={p.label} style={{ width: `${(p.value / total) * 100}%`, background: p.color }} />)}
      </div>
      <Legend items={parts.map((p) => ({ label: `${p.label} ${p.value}`, swatch: p.color }))} />
    </div>
  );
}

export function Legend({ items }: { items: { label: string; swatch: string }[] }) {
  return (
    <ul className="mt-3 flex flex-wrap gap-x-4 gap-y-1 text-[12px] text-fg-tertiary">
      {items.map((i) => (
        <li key={i.label} className="inline-flex items-center gap-1.5">
          <span className="inline-block size-2.5" style={{ background: i.swatch }} aria-hidden />
          {i.label}
        </li>
      ))}
    </ul>
  );
}

function niceTicks(max: number): number[] {
  const raw = max / 3;
  const pow = 10 ** Math.floor(Math.log10(raw));
  // Counts are whole numbers: never a step below 1 (it would repeat a rounded tick).
  const step = Math.max(1, [1, 2, 2.5, 5, 10].map((m) => m * pow).find((s) => s >= raw) ?? raw);
  const out: number[] = [];
  for (let t = 0; t <= max + step * 0.001 || out.length < 2; t += step) out.push(Math.round(t));
  if (out[out.length - 1] < max) out.push(Math.round(out[out.length - 1] + step));
  return out;
}
