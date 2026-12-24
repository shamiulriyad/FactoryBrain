"use client";

// The date range of a history list: quick periods (today … last 12 months) or
// exact days. Empty dates mean the whole history, so nothing old is hidden
// unless someone asks for it. Days are factory days (Asia/Dhaka). Lists of planned
// dates (deliveries, due dates, sessions) also offer the days ahead.

import { DateFilter } from "@/components/attendance/shared";
import { FilterSelect } from "@/components/ui/Field";
import { dhakaToday } from "@/lib/monitoring";

export type Range = { from: string; to: string };

function minusDays(day: string, n: number): string {
  const d = new Date(`${day}T00:00:00Z`);
  d.setUTCDate(d.getUTCDate() - n);
  return d.toISOString().slice(0, 10);
}

const PERIODS: { value: string; label: string; of: (today: string) => Range }[] = [
  { value: "all", label: "All dates", of: () => ({ from: "", to: "" }) },
  { value: "today", label: "Today", of: (t) => ({ from: t, to: t }) },
  { value: "7d", label: "Last 7 days", of: (t) => ({ from: minusDays(t, 6), to: t }) },
  { value: "30d", label: "Last 30 days", of: (t) => ({ from: minusDays(t, 29), to: t }) },
  { value: "month", label: "This month", of: (t) => ({ from: `${t.slice(0, 8)}01`, to: t }) },
  { value: "year", label: "This year", of: (t) => ({ from: `${t.slice(0, 4)}-01-01`, to: t }) },
  { value: "12m", label: "Last 12 months", of: (t) => ({ from: minusDays(t, 364), to: t }) }
];

/** The day before the first of the month `n` months after `day`'s: n = 1 is the end of its own month. */
function monthEnd(day: string, n = 1): string {
  return new Date(Date.UTC(Number(day.slice(0, 4)), Number(day.slice(5, 7)) - 1 + n, 0)).toISOString().slice(0, 10);
}

// The same periods for planned dates: "this month" and "this year" run to their last day.
const AHEAD: typeof PERIODS = [
  ...PERIODS.filter((p) => p.value === "all" || p.value === "today"),
  { value: "next7", label: "Next 7 days", of: (t) => ({ from: t, to: minusDays(t, -6) }) },
  { value: "next30", label: "Next 30 days", of: (t) => ({ from: t, to: minusDays(t, -29) }) },
  { value: "month", label: "This month", of: (t) => ({ from: `${t.slice(0, 8)}01`, to: monthEnd(t) }) },
  { value: "year", label: "This year", of: (t) => ({ from: `${t.slice(0, 4)}-01-01`, to: `${t.slice(0, 4)}-12-31` }) },
  ...PERIODS.filter((p) => p.value === "7d" || p.value === "30d" || p.value === "12m")
];

export function HistoryRange({ from, to, onChange, label = "Period", testId = "history-range", allowAll = true, ahead = false, openLabel }: {
  from: string; to: string; onChange: (r: Range) => void; label?: string; testId?: string;
  /** Offer the whole history; off for reports, which need a period. */
  allowAll?: boolean;
  /** The dates are planned ones: offer the coming days too. */
  ahead?: boolean;
  /** What the list shows without dates, when that is not its whole history. */
  openLabel?: string;
}) {
  const today = dhakaToday();
  const periods = ahead ? AHEAD : PERIODS;
  const period = periods.find((p) => { const r = p.of(today); return r.from === from && r.to === to; })?.value ?? "custom";
  return (
    <div className="flex flex-wrap items-center gap-3" data-testid={testId}>
      <FilterSelect label={label} value={period} onChange={(v) => { const p = periods.find((x) => x.value === v); if (p) onChange(p.of(today)); }} testId={`${testId}-period`}>
        {periods.filter((p) => allowAll || p.value !== "all").map((p) => <option key={p.value} value={p.value}>{p.value === "all" && openLabel ? openLabel : p.label}</option>)}
        {period === "custom" && <option value="custom">Chosen dates</option>}
      </FilterSelect>
      <DateFilter label="From" value={from} onChange={(v) => onChange({ from: v, to: to && v > to ? v : to })} />
      <DateFilter label="To" value={to} onChange={(v) => onChange({ from: v && from > v ? v : from, to: v })} />
    </div>
  );
}
