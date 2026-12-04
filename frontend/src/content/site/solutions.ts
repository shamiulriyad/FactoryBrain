import type { IconName } from "./modules";

/**
 * Solutions are outcomes a factory wants; each one is delivered by product
 * modules (content/site/modules.ts). Copy describes what the modules do
 * today; nothing here promises results or figures.
 */
export interface Solution {
  slug: string;
  name: string;
  short: string;
  icon: IconName;
  headline: string;
  intro: string;
  challenges: { title: string; body: string }[];
  outcomes: { title: string; body: string }[];
  modules: string[];
  forRoles: string[];
}

export const SOLUTIONS: Solution[] = [
  {
    slug: "workforce-management",
    name: "Workforce Management",
    short: "People, roles and assignments tied to the production floor.",
    icon: "users",
    headline: "Know who is where, and who can see what.",
    intro:
      "A garment plant runs on thousands of people across lines, sections and shifts. BunonBrain keeps worker records and line assignments next to the production structure, under access rules that match each person's job.",
    challenges: [
      { title: "Separate registers", body: "Worker lists, line assignments and skills live in different files maintained by different people." },
      { title: "Uncontrolled access", body: "Shared spreadsheets expose personal information to everyone who has the link." },
      { title: "Assignments drift", body: "Moves between lines are made on the floor and rarely recorded." },
    ],
    outcomes: [
      { title: "One directory", body: "Worker profiles linked to factories, lines and workstations." },
      { title: "Access by role", body: "Employment details visible only to the roles that need them." },
      { title: "Recorded moves", body: "Workstation assignments made in the system, within each manager's scope." },
    ],
    modules: ["workforce", "access-control", "attendance-shifts"],
    forRoles: ["HR / Attendance Officer", "Factory Admin", "Production Supervisor"],
  },
  {
    slug: "factory-operations",
    name: "Factory Operations",
    short: "Live line status, alerts and the morning brief.",
    icon: "gauge",
    headline: "See the floor as it is, not as last week's report says it was.",
    intro:
      "BunonBrain brings line status, machine readings and floor alerts into one shared view, so supervisors and managers act on the same information at the same time.",
    challenges: [
      { title: "Late information", body: "Problems are discovered by walking the floor and reported at the end of the shift." },
      { title: "Many versions of the truth", body: "Each section keeps its own numbers, and meetings start by reconciling them." },
      { title: "Alert fatigue", body: "Without priorities, every warning looks equally urgent." },
    ],
    outcomes: [
      { title: "Shared line board", body: "Every line's efficiency, WIP and flags on one screen." },
      { title: "Alerts everyone sees", body: "Stored and broadcast in real time, acknowledged once for the whole team." },
      { title: "A short daily brief", body: "The top issues and pending decisions, ranked by what they put at risk." },
    ],
    modules: ["line-monitoring", "ai-agents", "integrations"],
    forRoles: ["Factory Manager", "Monitoring Operator", "Production Supervisor"],
  },
  {
    slug: "production-management",
    name: "Production Management",
    short: "From buyer order to plan, output and delivery risk.",
    icon: "factory",
    headline: "Plan with approval, record what happened, see what is at risk.",
    intro:
      "Connect buyer orders, merchandising documents, production plans and recorded output, so efficiency and delivery risk are calculated from the plant's own records.",
    challenges: [
      { title: "Plans in spreadsheets", body: "Plans drift from the floor and are compared with actuals too late to help." },
      { title: "Unclear order details", body: "Revised POs and tech packs circulate as attachments with no single confirmed version." },
      { title: "Estimated efficiency", body: "Efficiency is typed in rather than calculated from SMV and output." },
    ],
    outcomes: [
      { title: "Approved plans", body: "Plans become active only after an authorised manager approves them." },
      { title: "Confirmed order data", body: "Values extracted from documents, with their source, confirmed by a merchandiser." },
      { title: "Calculated measures", body: "Efficiency, WIP and delivery risk from recorded output." },
    ],
    modules: ["production-planning", "merchandising", "approvals-workflow"],
    forRoles: ["Planning & IE", "Merchandiser", "Factory Manager"],
  },
  {
    slug: "quality-management",
    name: "Quality Management",
    short: "Inspections with AI assistance and human review.",
    icon: "scan",
    headline: "Quality data you can trace and trust.",
    intro:
      "Record inspections with photos, let a vision model suggest defects where configured, and keep the inspector in charge of every finding. Quality measures come only from reviewed records.",
    challenges: [
      { title: "Paper records", body: "Defects are tallied by hand and summarised days later." },
      { title: "No traceability", body: "It is hard to link a defect to the line and hour that produced it." },
      { title: "Unverifiable automation", body: "Automated inspection is hard to trust when its output can't be checked." },
    ],
    outcomes: [
      { title: "Photo evidence", body: "Every inspection stored with its image and line." },
      { title: "Reviewed findings", body: "AI suggestions are confirmed or corrected by an inspector." },
      { title: "Reliable DHU", body: "Defect rates calculated from reviewed inspections only." },
    ],
    modules: ["quality-inspection", "reports-analytics"],
    forRoles: ["QC Inspector", "Quality Manager", "Factory Manager"],
  },
  {
    slug: "commercial-compliance",
    name: "Commercial & Compliance",
    short: "LCs, bank documents, suppliers, payments and licenses checked before they cost money.",
    icon: "bank",
    headline: "Catch the mistake in the factory, not at the bank or in the audit.",
    intro:
      "Export documents, supplier bills and compliance records are where small mistakes become real costs: a bank discrepancy, a bill paid twice, a license that expired before the audit. BunonBrain checks them against each other while they can still be fixed, and reads the mail they arrive in.",
    challenges: [
      { title: "Bank discrepancies", body: "Invoice, packing list and LC don't match, or the documents are presented late, and the payment waits." },
      { title: "Bills paid without matching", body: "Supplier bills are paid without checking what was ordered and what actually arrived." },
      { title: "Expiry dates in someone's memory", body: "Licenses and certificates lapse unnoticed until the buyer's auditor asks for them." },
      { title: "Hours in the inbox", body: "Buyer, supplier and bank mail is read and retyped by hand every day." },
    ],
    outcomes: [
      { title: "Checked before submission", body: "Invoices, shipments, BTB LCs and bills of exchange checked against the LC as amended." },
      { title: "Three-way match", body: "Supplier bills matched to the PO and the goods received, from an approved supplier list." },
      { title: "Nothing expires unnoticed", body: "Reminders 30, 15 and 7 days before a license expires." },
      { title: "Mail becomes documents", body: "Attachments turn into draft documents; replies are drafted for a person to send." },
    ],
    modules: ["commercial-lc", "procurement-accounts", "compliance-licenses", "email-inbox", "document-automation"],
    forRoles: ["Commercial / Shipping Officer", "Accounts / Finance Officer", "Compliance Officer", "Merchandiser"],
  },
  {
    slug: "worker-health-safety",
    name: "Worker Health & Safety",
    short: "The factory clinic, emergencies and occupational health, private by design.",
    icon: "heart",
    headline: "Care for the people on the floor, and keep their health private.",
    intro:
      "A plant with thousands of workers runs a medical centre every day: fainting on the line, cuts and burns, medicines, checkups and hospital visits. BunonBrain gives the medical team, the welfare officer and the safety officer one record of that work, answers emergencies live, and keeps clinical details with the people allowed to see them.",
    challenges: [
      { title: "Emergencies by phone", body: "An incident upstairs is reported by shouting or calling, and nobody records when help arrived." },
      { title: "Paper registers", body: "Visits, first aid and medicines are written in books that are hard to search and slow to show an auditor." },
      { title: "Medicines out of sight", body: "Stock runs out or expires on the shelf before anyone notices." },
      { title: "Health seen by too many", body: "Diagnoses end up in HR files and shared spreadsheets." },
    ],
    outcomes: [
      { title: "Emergencies answered live", body: "Raised from the floor, received by the medical team at once, and followed to closure." },
      { title: "One clinic record", body: "Visits, prescriptions, checkups, referrals and follow-ups linked to the worker." },
      { title: "Medicine under control", body: "Batches dispensed first-expiry-first-out, with expiry and low-stock alerts." },
      { title: "Private by role", body: "Clinical records for medical staff only, every opening logged; management sees anonymised counts." },
      { title: "Safer floors", body: "Injuries and exposures investigated with root causes and corrective actions." },
    ],
    modules: ["medical-centre", "workforce", "compliance-licenses", "access-control"],
    forRoles: ["Medical Admin", "Doctor & Nurse", "Welfare Officer", "Health & Safety Officer"],
  },
  {
    slug: "analytics-intelligence",
    name: "Analytics & Intelligence",
    short: "Measures, sourced answers and agents that propose, not act.",
    icon: "brain",
    headline: "Answers with sources. Recommendations with a human decision.",
    intro:
      "BunonBrain calculates consistent production and quality measures, answers questions from your own documents with citations, and uses focused agents to recommend actions that go through approval.",
    challenges: [
      { title: "Reports without action", body: "Numbers arrive, but what to do next is left to whoever reads them." },
      { title: "Knowledge locked in documents", body: "Procedures and buyer requirements are hard to find when they're needed." },
      { title: "Automation without accountability", body: "Systems that act on their own are not acceptable on a production floor." },
    ],
    outcomes: [
      { title: "Consistent measures", body: "The same formulas for every line and factory." },
      { title: "Cited answers", body: "Ask in plain language; see the passages behind each answer." },
      { title: "Accountable recommendations", body: "Agent proposals wait for an authorised decision and are audited." },
    ],
    modules: ["reports-analytics", "ask-and-knowledge", "ai-agents"],
    forRoles: ["Factory Manager", "Group management", "Compliance"],
  },
];

export const solutionBySlug = (slug: string) => SOLUTIONS.find((s) => s.slug === slug);
