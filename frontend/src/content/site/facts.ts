/**
 * Facts shown on the public website, in one place so every page says the
 * same thing. Platform numbers come from the application itself
 * (AccessCatalog.cs, DocumentCatalog.cs); market numbers come from the
 * published sources listed in MARKET_SOURCES. Update them here, not on pages.
 */

export const PLATFORM = {
  /** System roles in AccessCatalog.AllRoles (twenty plant roles and eight medical roles). */
  roles: 28,
  /** The medical centre's own roles (MEDICAL.md §1). */
  medicalRoles: 8,
  /** Medical document types (MEDICAL.md §3). */
  medicalDocumentTypes: 12,
  /** Document types in DocumentCatalog.All. */
  documentTypes: 71,
  /** Document categories (departments) in DocumentCategories.All. */
  documentDepartments: 12,
  /** Automated backend tests in the last full run. */
  automatedTests: "2,800+",
} as const;

/** The system roles, grouped the way a plant is organised. */
export const ROLE_GROUPS: { group: string; roles: string[] }[] = [
  { group: "Administration", roles: ["Super Admin", "Factory Admin"] },
  { group: "Management", roles: ["Factory Manager", "Management Viewer"] },
  { group: "Production & engineering", roles: ["Production Supervisor", "IE / Planning Officer", "Monitoring Operator", "Maintenance Officer"] },
  { group: "Quality & compliance", roles: ["QC / QA Officer", "Compliance Officer"] },
  { group: "Merchandising & commercial", roles: ["Merchandiser", "Commercial / Shipping Officer"] },
  { group: "Purchasing & finance", roles: ["Procurement / Purchase Officer", "Accounts / Finance Officer"] },
  { group: "Store, gate & records", roles: ["Store / Inventory Officer", "Security / Gate Officer", "Document Controller"] },
  { group: "People & systems", roles: ["HR / Attendance Officer", "IT / Device Administrator", "Worker"] },
  {
    group: "Medical centre & welfare",
    roles: ["Medical Admin", "Medical Officer", "Doctor", "Nurse", "Medical Store Officer", "Welfare Officer", "Health & Safety Officer", "External Referral Coordinator"],
  },
];

/** The document departments and a few of their document types. */
export const DOCUMENT_DEPARTMENTS: { name: string; examples: string }[] = [
  { name: "Production", examples: "Daily, line-wise, cutting, sewing, finishing, WIP and downtime reports" },
  { name: "HR & attendance", examples: "Attendance, overtime, leave, payroll input, appointment letter, ID card, service book" },
  { name: "Store & inventory", examples: "GRN, requisition, issue note, stock register and balance, gate pass and gate register" },
  { name: "Quality", examples: "Inline, end-line and final inspection, defect, rework, AQL, CAPA, 4-point fabric inspection" },
  { name: "Merchandising", examples: "Buyer PO, order sheet, BOM, costing, buyer instructions, sample submission and status" },
  { name: "Commercial & shipping", examples: "Invoice, packing list, shipment, export LC, LC amendment, BTB LC, UD / UP, EXP, bill of exchange" },
  { name: "Compliance", examples: "Audit, safety inspection, training, fire drill, licenses and their expiry register" },
  { name: "Procurement", examples: "Supplier registration and register, supplier PO, fabric / trims booking, PI, delivery status" },
  { name: "Accounts & finance", examples: "Supplier bill (three-way match), payment voucher, salary sheet" },
  { name: "Maintenance", examples: "Breakdown record with its cause, preventive maintenance plan, spare parts, downtime register" },
  { name: "Security & gate", examples: "Gate movement log checked against gate passes, visitor register" },
  { name: "Devices", examples: "Device log report" },
];

/** Bangladesh's garment industry, from published sources (MARKET_SOURCES). */
export const MARKET = [
  { value: "$39.3B", label: "RMG exports, FY2024-25", note: "up 8.8% on the year before" },
  { value: "~81%", label: "of Bangladesh's exports", note: "of US$48.3B in FY2024-25" },
  { value: "2,100+", label: "active BGMEA factories", note: "about 2,900 across all associations" },
  { value: "1.91 / 5", label: "Industry 4.0 maturity", note: "survey of 142 textile and apparel plants" },
] as const;

export const MARKET_SOURCES: { label: string; href: string }[] = [
  { label: "Prothom Alo: exports hit $48b in FY25", href: "https://en.prothomalo.com/business/local/orsl6o594v" },
  { label: "The Financial Express: exports fetch $48.28b in FY25", href: "https://thefinancialexpress.com.bd/trade/exports-fetch-4828b-in-fy25" },
  { label: "Prothom Alo: 128 new garment factories in 15 months", href: "https://en.prothomalo.com/business/local/28c1y6vs76" },
  { label: "Heliyon (2024): Industry 4.0 adoption in Bangladesh's textile and apparel industry", href: "https://pmc.ncbi.nlm.nih.gov/articles/PMC11176855/" },
];
