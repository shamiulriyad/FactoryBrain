// Module analytics (GET /api/analytics/modules…): types that mirror the API,
// the permissions that open the section, and how its figures read. Every
// figure comes from the API; nothing here works out an analytic.

import { P } from "@/lib/access";

export type ModuleFilterName = "department" | "line" | "style" | "buyer" | "source";
export type Compare = "NONE" | "PREVIOUS" | "YEAR" | "CUSTOM";
export type Grain = "DAY" | "WEEK" | "MONTH" | "QUARTER" | "YEAR";

export type ModuleDefinition = {
  id: string; title: string; group: string; purpose: string; permissions: string[]; filters: ModuleFilterName[];
  records: { id: string; title: string }[]; link?: string | null;
};
export type ModuleOption = { id: string; label: string; factoryId?: string | null };
export type ModuleFilterOptions = { factories: ModuleOption[]; departments: ModuleOption[]; lines: ModuleOption[]; styles: ModuleOption[]; buyers: string[] };

export type ModuleKpi = {
  id: string; label: string; value?: number | null; unit: string; previous?: number | null; changePct?: number | null; better?: "UP" | "DOWN" | null;
  kind: string; availability: string; how: string; note?: string | null; numerator?: number | null; denominator?: number | null;
};
export type ChartType = "LINE" | "AREA" | "COLUMN" | "BAR" | "STACKED" | "DONUT" | "HEATMAP" | "PROGRESS" | "PARETO" | "SCATTER";
export type SeriesRole = "ACTUAL" | "TARGET" | "PREVIOUS" | "AVERAGE";
export type ModuleSeries = { key: string; label: string; role: SeriesRole };
export type ModulePoint = { key: string; label: string; values: Record<string, number | null | undefined>; drill?: string | null };
export type ModuleChart = {
  id: string; title: string; type: ChartType; unit: string; series: ModuleSeries[]; points: ModulePoint[]; how: string;
  note?: string | null; drillFilter?: string | null; wide: boolean; hasData: boolean;
};
export type Cell = string | number | boolean | null;
export type ModuleTable = { id: string; title: string; columns: string[]; rows: Cell[][]; note?: string | null };
export type ModuleForecast = {
  title: string; unit: string; available: boolean; reason?: string | null; method: string; historyDays: number; backtestErrorPct?: number | null;
  history: { date: string; value: number }[]; points: { date: string; estimate: number; low: number; high: number }[]; limits: string;
};
export type ModulePeriod = { from: string; to: string; days: number };
export type ModuleAnalytics = {
  module: ModuleDefinition; scope: string; period: ModulePeriod; comparison?: ModulePeriod | null; compare: Compare; grain: Grain; timeZone: string; source: string;
  filters: { name: string; value: string }[]; generatedAt: string; kpis: ModuleKpi[]; charts: ModuleChart[]; tables: ModuleTable[]; forecast?: ModuleForecast | null;
  warnings: string[]; limits: string[];
};
export type ModuleRecords = { kind: string; title: string; columns: string[]; items: { cells: Cell[]; link?: string | null }[]; page: number; pageSize: number; total: number };
export type ModuleHeadline = { module: ModuleDefinition; kpis: ModuleKpi[]; trend?: ModuleChart | null; error?: string | null; warnings?: string[] | null };
export type SystemAnalytics = { scope: string; period: ModulePeriod; comparison?: ModulePeriod | null; compare: Compare; timeZone: string; generatedAt: string; modules: ModuleHeadline[] };

/** Any of these opens the section (the API checks each module's own permission again). */
export const MODULE_PERMS: string[] = [
  P.ProductionView, P.PlanningView, P.QcView, P.DevicesView, P.MerchandisingView, P.InventoryView, P.WorkersView, P.AttendanceView, P.MedicalReportsAggregate,
  P.DocumentsView, P.MonitoringView, P.ApprovalsView, P.ExcelAiView, P.DocumentsControl, P.AuditView
];

export const COMPARE_LABEL: Record<Compare, string> = { NONE: "No comparison", PREVIOUS: "Previous period", YEAR: "Same dates last year", CUSTOM: "Chosen dates" };
export const GRAIN_LABEL: Record<Grain, string> = { DAY: "Day", WEEK: "Week", MONTH: "Month", QUARTER: "Quarter", YEAR: "Year" };

/** A number as people read it: thousands separated, at most two decimals. */
export function num(v: number | null | undefined): string {
  return v == null ? "—" : v.toLocaleString("en-US", { maximumFractionDigits: 2 });
}

/** "orders" for many, "order" for exactly one. */
export function unitFor(v: number | null | undefined, unit: string): string {
  return v !== 1 || !/^[a-z ]+s$/.test(unit) ? unit : unit.endsWith("ies") ? `${unit.slice(0, -3)}y` : unit.slice(0, -1);
}

/** Notes from the API in the singular where a count is one: "1 bills not approved" → "1 bill not approved". */
export function note(text: string): string {
  return text.replace(/(^|[^\d.,])1 ([A-Za-z]{2,}s)\b/g, (all, before: string, word: string) =>
    /^(was|has|this|is)$/.test(word) ? all : `${before}1 ${word.endsWith("ies") ? `${word.slice(0, -3)}y` : /(ch|sh|x)es$/.test(word) ? word.slice(0, -2) : word.slice(0, -1)}`);
}

/** A value with its unit: "94.3%", "1,956 pieces". A correlation has no unit. */
export function withUnit(v: number | null | undefined, unit: string): string {
  if (v == null) return "No data";
  return unit === "%" ? `${num(v)}%` : unit === "r" || !unit ? num(v) : `${num(v)} ${unitFor(v, unit)}`;
}

/** What a chart's numbers are, in a short sentence. */
export function unitHint(unit: string): string {
  if (unit === "r" || !unit) return "";
  return unit === "%" ? "In percent." : unit === "as entered" ? "Amounts as they were entered." : unit.startsWith("of ") ? `Balance against the ${unit.slice(3)}.` : `In ${unit}.`;
}

const MONTHS = ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"];

/** "12 Dec 2026" for a yyyy-mm-dd day. */
export function longDay(day: string): string {
  const [y, m, d] = day.split("-").map(Number);
  return y && m && d ? `${d} ${MONTHS[m - 1]} ${y}` : day;
}

const DAY = /^\d{4}-\d{2}-\d{2}$/;
const STAMP = /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}/;
const stamp = new Intl.DateTimeFormat("en-GB", { timeZone: "Asia/Dhaka", day: "numeric", month: "short", year: "numeric", hour: "2-digit", minute: "2-digit" });

/** A table cell in plain text: days and moments in factory time, numbers separated, nothing as a dash. */
export function cellText(c: Cell | undefined): string {
  if (c === null || c === undefined || c === "") return "—";
  if (typeof c === "number") return num(c);
  if (typeof c === "boolean") return c ? "Yes" : "No";
  if (DAY.test(c)) return longDay(c);
  if (STAMP.test(c)) {
    const d = new Date(c);
    return Number.isNaN(d.getTime()) ? c : stamp.format(d);
  }
  return c;
}
