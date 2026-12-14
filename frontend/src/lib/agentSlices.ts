// What each agent reads ("context slices"), in words. The floor slices are
// read by the line, maintenance and manager agents ("*" = all four); each
// department agent reads its own module (see AgentDepartmentReadings.cs).

export const FLOOR_SLICES = ["lines", "targets", "orders", "machines"] as const;

/** Short label for a slice (badges, table cells). */
export const SLICE_LABEL: Record<string, string> = {
  lines: "Lines",
  targets: "Targets",
  orders: "Orders",
  machines: "Machines & devices",
  merch: "Buyer orders & TNA",
  planning: "Production plan",
  stock: "Store stock",
  quality: "QC inspections",
  workforce: "Attendance & overtime"
};

/** Which items of a slice are kept: only those that need attention. */
const SLICE_KEEPS: Record<string, string> = {
  lines: "lines behind plan or with downtime/rejects",
  targets: "lines behind their target",
  orders: "orders at medium/high risk of missing their due date",
  machines: "line stoppages and devices that are offline or under maintenance",
  merch: "buyer orders with overdue or upcoming milestones, a delivery date close with no production order, missing required documents or open document conflicts",
  planning: "production orders due in the next 14 days that are not fully on a line, planned past their due date or on hold, and lines booked beyond capacity",
  stock: "store items out of stock, at or below their reorder level, or running out within a week at the current issue rate",
  quality: "lines with rework, rejects or major/critical defects, the most frequent defects and inspections waiting for review",
  workforce: "lines with late arrivals, early departures, over-long breaks, unapproved work beyond shift, records missing a check-in/out and overtime waiting for approval — as counts, no worker is named"
};

/** The slices an agent reads, "*" expanded. */
export function agentSlices(contextSlices: string[]): string[] {
  return contextSlices.includes("*") ? [...FLOOR_SLICES] : contextSlices;
}

/** One sentence: which items are kept. */
export function sliceKeeps(slices: string[]): string {
  return slices.map((s) => SLICE_KEEPS[s]).filter(Boolean).join("; ");
}

/** What "nothing flagged" means for these slices. */
export function nothingFlagged(slices: string[]): string {
  const floor = slices.every((s) => (FLOOR_SLICES as readonly string[]).includes(s));
  if (floor) return "No line, order or machine of this company is behind plan or flagged";
  return `None of this company's ${slices.map((s) => SLICE_COUNT_NOUN[s] ?? s).join(", ")} needs attention`;
}

/** The noun for a count of readings of a slice ("5 buyer orders"). */
export const SLICE_COUNT_NOUN: Record<string, string> = {
  lines: "lines",
  targets: "targets",
  orders: "orders",
  machines: "machines & devices",
  merch: "buyer orders",
  planning: "plan items",
  stock: "store items",
  quality: "QC items",
  workforce: "lines (attendance)"
};
