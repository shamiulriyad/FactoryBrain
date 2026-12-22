/**
 * The "one brain" story told on the public website: the five layers and
 * eighteen parts of BunonBrain, how they are wired, a few end-to-end journeys
 * and what changes for each department. The layers, parts and wires follow
 * BrainMapService.Regions() in the API, so the website and the /app/brain
 * page describe the same system. Journeys use sample data and say so.
 */

export type LayerId = "senses" | "memory" | "thinking" | "actions" | "guard";

export interface BrainLayer {
  id: LayerId;
  name: string;
  /** What the layer does, in a few words. */
  tagline: string;
  body: string;
  /** Hex colour of the layer, readable on navy and on white. */
  color: string;
}

export const LAYERS: BrainLayer[] = [
  {
    id: "senses",
    name: "Senses",
    tagline: "The factory, as it happens",
    body: "Cameras, machine sensors, card readers, hourly output, documents and buyer orders flow in continuously, so the brain knows what is happening now, not what happened yesterday.",
    color: "#10B981",
  },
  {
    id: "memory",
    name: "Memory",
    tagline: "What the factory knows",
    body: "Manuals, SOPs, buyer rules and compliance files, each company in its own store, plus every movement of fabric and trims in the store.",
    color: "#38BDF8",
  },
  {
    id: "thinking",
    name: "Thinking",
    tagline: "Understanding, not just recording",
    body: "Eight AI agents, a verified Excel analyst, production analysis and planning turn readings into what matters: which line is slipping, which order is at risk, what to do next.",
    color: "#F59E0B",
  },
  {
    id: "actions",
    name: "Actions",
    tagline: "The right person, right away",
    body: "Proposals wait for an accountable person to approve. Alerts reach the supervisor of that line, not everyone. The medical centre responds in minutes.",
    color: "#F472B6",
  },
  {
    id: "guard",
    name: "Guard",
    tagline: "Trust built in",
    body: "Every request is checked against the person's role, factory and line. Every decision lands in a log that cannot be edited.",
    color: "#A5B4FC",
  },
];

export interface BrainPart {
  id: string;
  layer: LayerId;
  name: string;
  /** The brain metaphor, as on /app/brain. */
  role: string;
  does: string;
  in: string;
  out: string;
}

export const PARTS: BrainPart[] = [
  { id: "qc-camera", layer: "senses", name: "QC camera", role: "Eyes", does: "Recognises the garment in front of the camera and boxes every likely defect, with its severity and reason.", in: "Garment photos", out: "Defects, major-defect alerts, inspection records" },
  { id: "floor-cameras", layer: "senses", name: "Floor cameras", role: "Eyes on the floor", does: "Notices empty workstations and safety gear (helmets, vests). No face recognition, ever.", in: "Camera events, RFID reads", out: "Monitoring alerts for review" },
  { id: "machines", layer: "senses", name: "Machines & IoT", role: "Nerves", does: "Knows which machine is running, idle, stopped or offline, with real piece counts. No data means Unknown, never downtime.", in: "Sensor heartbeats over MQTT", out: "Machine status, breakdowns, uptime" },
  { id: "attendance", layer: "senses", name: "Attendance", role: "Touch", does: "Every card punch at the gate and the line: who is present, late, on break or on overtime.", in: "RFID card punches", out: "Attendance sessions, overtime" },
  { id: "production-output", layer: "senses", name: "Hourly output", role: "Heartbeat", does: "Each line's output, rework, rejects and downtime, hour by hour.", in: "Hourly entries or counters", out: "Plan versus actual by line" },
  { id: "documents", layer: "senses", name: "Documents & inbox", role: "Ears", does: "Reads the factory's mail and 71 document types; rules first, AI only for what the rules can't find.", in: "Email, attachments, documents", out: "Draft documents, reminders, approvals" },
  { id: "merchandising", layer: "senses", name: "Buyer orders", role: "Reading", does: "Pulls quantities, dates and sizes out of POs and tech packs, with the exact text each value came from.", in: "POs, tech packs, buyer instructions", out: "Confirmed order values, flagged conflicts" },
  { id: "knowledge", layer: "memory", name: "Knowledge base", role: "Long-term memory", does: "Indexes manuals and SOPs, tables, charts and scanned pages included, so every answer can cite its page.", in: "PDFs and policies", out: "Cited passages" },
  { id: "store", layer: "memory", name: "Store & stock", role: "Working memory", does: "Every receipt and issue of fabric, trims and accessories; stock is always the sum of its movements.", in: "GRNs, issues, requisitions", out: "Stock on hand, re-order warnings" },
  { id: "ask", layer: "thinking", name: "Ask BunonBrain", role: "Language", does: "Anyone asks in Bangla or English and gets an answer from the factory's own documents, with sources.", in: "A question", out: "A cited answer" },
  { id: "agents", layer: "thinking", name: "Eight AI agents", role: "Judgement", does: "Line, maintenance, planning, quality, store, workforce, Excel analytics and a manager orchestrator, each proposing what to do and how risky it is.", in: "Readings from every sense", out: "Insights, approval requests, floor alerts" },
  { id: "excel-ai", layer: "thinking", name: "Excel AI analyst", role: "Calculation", does: "Chat with factory data and uploaded spreadsheets. The model never does the arithmetic; verified tools do, and every number is checked.", in: "Factory data, Excel and CSV files", out: "Verified answers, charts, draft plan changes" },
  { id: "production-analysis", layer: "thinking", name: "Production analysis", role: "Pattern finding", does: "Compares output with the plan, finds the bottleneck operation and raises an exception while the shift is still running.", in: "Hourly output, targets, time studies", out: "Exceptions, orders at risk" },
  { id: "planning", layer: "thinking", name: "Planning", role: "Foresight", does: "Places orders on lines within capacity and builds the daily plan that sets every target.", in: "Orders, line capacity, SMV", out: "Line allocations, daily plans" },
  { id: "approvals", layer: "actions", name: "Approvals", role: "Conscience", does: "Nothing risky happens on its own. The person who prepares can't approve; rejection needs a reason.", in: "Proposals, plans, documents", out: "Recorded decisions" },
  { id: "alerts", layer: "actions", name: "Alerts", role: "Voice", does: "Tells the right person at once, by role and line: floor alerts, defect alerts, the notification bell.", in: "Exceptions, defects, agent findings", out: "Live alerts" },
  { id: "medical", layer: "actions", name: "Medical centre", role: "Heart", does: "The factory clinic: emergencies, visits, medicines and checkups. Private: the rest of the brain sees anonymised counts only.", in: "Emergencies, visits", out: "Care, and counts without names" },
  { id: "guard", layer: "guard", name: "Access & audit", role: "Immune system", does: "23 roles, factory and line scope checked on every request; every decision written to an append-only log.", in: "Every request and decision", out: "Allowed or refused, and a record" },
];

/** Wires between parts, exactly as the API's brain map draws them. "core" is the brain's centre. */
export const WIRES: { from: string; to: string; label: string }[] = [
  { from: "qc-camera", to: "core", label: "garment photos" },
  { from: "floor-cameras", to: "core", label: "camera events" },
  { from: "machines", to: "core", label: "heartbeats" },
  { from: "attendance", to: "core", label: "card punches" },
  { from: "production-output", to: "core", label: "hourly output" },
  { from: "documents", to: "core", label: "documents & mail" },
  { from: "merchandising", to: "core", label: "PO & tech-pack values" },
  { from: "knowledge", to: "core", label: "cited passages" },
  { from: "store", to: "core", label: "stock movements" },
  { from: "medical", to: "core", label: "anonymised counts" },
  { from: "core", to: "ask", label: "question + passages" },
  { from: "core", to: "agents", label: "readings + passages" },
  { from: "core", to: "excel-ai", label: "factory data" },
  { from: "core", to: "production-analysis", label: "output vs plan" },
  { from: "core", to: "planning", label: "orders & capacity" },
  { from: "agents", to: "approvals", label: "proposals" },
  { from: "agents", to: "alerts", label: "floor alerts" },
  { from: "excel-ai", to: "approvals", label: "draft plan changes" },
  { from: "planning", to: "approvals", label: "plans to approve" },
  { from: "production-analysis", to: "alerts", label: "exceptions" },
  { from: "qc-camera", to: "alerts", label: "major defects" },
  { from: "approvals", to: "guard", label: "decisions" },
];

export interface JourneyStep {
  time: string;
  /** Brain part ids this step touches. */
  parts: string[];
  text: string;
}

export interface Journey {
  id: string;
  title: string;
  short: string;
  steps: JourneyStep[];
  result: string;
}

/** End-to-end journeys. Times and names are sample data. */
export const JOURNEYS: Journey[] = [
  {
    id: "line",
    title: "A line falls behind",
    short: "Caught at 10 a.m., not at 6 p.m.",
    steps: [
      { time: "09:00", parts: ["production-output"], text: "Line 4 records 92 pieces against a target of 120." },
      { time: "10:00", parts: ["production-analysis"], text: "Second hour below plan. Production analysis finds the bottleneck: collar attach." },
      { time: "10:01", parts: ["alerts"], text: "The line 4 supervisor and the floor in-charge get an alert, with the order at risk." },
      { time: "10:02", parts: ["agents"], text: "The Line Efficiency agent proposes moving one skilled operator from line 6. Risk: medium." },
      { time: "10:08", parts: ["approvals", "guard"], text: "The factory manager approves. The decision and the reason are logged." },
      { time: "11:00", parts: ["production-output"], text: "Line 4 is back to 118 an hour. The shipment date holds." },
    ],
    result: "The day is saved during the shift, not explained the next morning.",
  },
  {
    id: "defect",
    title: "The camera sees a defect",
    short: "From one photo to a corrective action",
    steps: [
      { time: "14:12", parts: ["qc-camera"], text: "The live QC camera sees a new garment and boxes an open seam on the side seam. Severity: major." },
      { time: "14:12", parts: ["alerts"], text: "The QC officer and the line supervisor hear the bell at once." },
      { time: "14:15", parts: ["qc-camera"], text: "The inspector confirms the finding. DHU updates, from reviewed records only." },
      { time: "16:30", parts: ["agents"], text: "The same defect appears again. The Quality agent suggests a likely cause and a fix." },
      { time: "17:00", parts: ["documents", "approvals"], text: "A CAPA report is raised and approved, so the buyer's auditor can see it later." },
    ],
    result: "Defects are fixed at the machine, not found in the final inspection.",
  },
  {
    id: "machine",
    title: "A machine stops",
    short: "Every minute of downtime accounted for",
    steps: [
      { time: "11:20", parts: ["machines"], text: "A sensor reports STOPPED on machine L2-14. It turns red on the live floor map." },
      { time: "11:22", parts: ["alerts"], text: "The maintenance officer opens a breakdown record with its cause." },
      { time: "11:25", parts: ["store"], text: "A spare needle plate is requested; the store sees it is in stock." },
      { time: "11:41", parts: ["machines"], text: "Running again. 21 minutes go into the downtime register automatically." },
      { time: "Week", parts: ["agents", "approvals"], text: "The Maintenance agent notices the third stop this week and proposes preventive maintenance." },
    ],
    result: "Breakdowns become a pattern you can fix, not a surprise.",
  },
  {
    id: "ask",
    title: "A new supervisor has a question",
    short: "The factory's knowledge, on demand",
    steps: [
      { time: "Once", parts: ["knowledge"], text: "The document controller uploads the factory's SOPs; tables, charts and scanned pages are read too." },
      { time: "08:40", parts: ["ask"], text: "A new supervisor asks in Bangla: what do I do when a needle breaks?" },
      { time: "08:40", parts: ["ask", "knowledge"], text: "The answer comes from the factory's own needle policy, with the document and page cited." },
      { time: "Always", parts: ["guard"], text: "Answers come only from that company's documents and the shared library, never from another company's." },
    ],
    result: "Seniors stop answering the same question twenty times a week.",
  },
  {
    id: "order",
    title: "A buyer order, end to end",
    short: "From PO to the factory gate",
    steps: [
      { time: "Day 1", parts: ["merchandising"], text: "The buyer's PO and tech pack arrive by mail. Quantities, sizes and dates are extracted with their source; the merchandiser confirms." },
      { time: "Day 2", parts: ["documents", "store"], text: "Fabric and trims are booked against the order; goods are received; the supplier bill is matched three ways before payment." },
      { time: "Day 5", parts: ["planning", "approvals"], text: "Planning places the order on lines within capacity; the manager approves the daily plan and targets go to the lines." },
      { time: "Daily", parts: ["production-output", "production-analysis", "qc-camera"], text: "Output, quality and risk to the ship date are tracked hour by hour." },
      { time: "Ship", parts: ["documents", "guard"], text: "Invoice and packing list are checked against the LC; the gate pass is matched at the gate." },
    ],
    result: "One order, one record, typed once and checked at every hand-off.",
  },
];

export interface Outcome {
  title: string;
  lead: string;
  points: string[];
  reduces: string;
}

/** The three outcomes a factory buys BunonBrain for. */
export const OUTCOMES: Outcome[] = [
  {
    title: "Ship on time",
    lead: "Late lines and orders at risk show up during the shift, while there is still time to act.",
    points: ["Plan versus actual, every hour, every line", "Bottleneck operations named", "Orders at risk before the ex-factory date"],
    reduces: "Air freight, late-delivery discounts, emergency overtime",
  },
  {
    title: "Fewer defects",
    lead: "The camera sees defects at the line, the right people hear about them at once, and causes get fixed.",
    points: ["Defects boxed on the garment photo", "Major-defect alerts to QC and the supervisor", "DHU from reviewed records only"],
    reduces: "Rework, rejected cartons, failed final inspections",
  },
  {
    title: "Less paperwork",
    lead: "Documents are drafted from the records you already have and checked against each other before anyone signs.",
    points: ["71 document types in 12 departments", "Mail and attachments read for you", "LC, invoice and supplier-bill checks"],
    reduces: "Retyping, hunting for files, bank discrepancies, audit panic",
  },
];

/** What changes for each department (qualitative: no invented percentages). */
export const IMPACT: { area: string; before: string; after: string; less: string }[] = [
  {
    area: "Production floor",
    before: "Hourly output on a whiteboard; the manager learns about a slow line at the end of the day.",
    after: "A live line board with plan versus actual, exceptions while the shift runs, and a proposed fix.",
    less: "Adding up hourly sheets, end-of-day reports, phone calls to find out which line is behind",
  },
  {
    area: "Quality",
    before: "Paper check sheets; defects found at end-line or final inspection, when many pieces need rework.",
    after: "Defects boxed on the photo, alerts to QC and the supervisor at once, live DHU and suggested CAPA.",
    less: "Calculating DHU by hand, writing AQL and CAPA reports, collecting evidence for buyers",
  },
  {
    area: "Planning & IE",
    before: "Plans rebuilt in Excel; capacity in someone's head; late orders noticed late.",
    after: "Allocation within capacity, daily plans that set targets, orders at risk flagged early, what-if answers checked by the Excel analyst.",
    less: "Rebuilding spreadsheets, status meetings, chasing order updates",
  },
  {
    area: "Merchandising",
    before: "POs and tech packs read by hand and retyped; mismatched sizes or dates discovered late.",
    after: "Values extracted with their source, confirmed by the merchandiser, conflicts flagged early.",
    less: "Typing POs into spreadsheets, comparing document versions",
  },
  {
    area: "Maintenance",
    before: "A supervisor fetches the mechanic; downtime is a guess; nobody knows which machine fails most.",
    after: "Machine status live from sensors, timed breakdown records, preventive maintenance proposed.",
    less: "Calculating downtime, monthly machine reports",
  },
  {
    area: "HR & attendance",
    before: "Punch data exported to Excel; lateness, overtime and leave matched by hand for days.",
    after: "Sessions from card punches, overtime and leave approved in the system, payroll input ready.",
    less: "Matching attendance, overtime sheets, month-end payroll input",
  },
  {
    area: "Store, procurement & accounts",
    before: "Stock in a ledger; POs, goods received and bills in different places; gate passes on paper.",
    after: "Stock from every movement, re-order warnings, three-way match before payment, gate passes checked at the gate.",
    less: "Stock reconciliation, bill checking, the risk of paying twice",
  },
  {
    area: "Compliance & audits",
    before: "Days spent finding files before a buyer audit; expired licenses noticed too late.",
    after: "Documents in one place with approvals and an audit trail; reminders 30, 15 and 7 days before expiry.",
    less: "Audit preparation, file hunting, proving who approved what",
  },
  {
    area: "Everyone",
    before: "\"What's the rule?\" means calling a senior or digging through folders.",
    after: "Ask in Bangla or English and get the factory's own answer, with the page cited.",
    less: "Answering the same question again and again; training time for new staff",
  },
  {
    area: "Owners & management",
    before: "Reports arrive the next day, in a different format from every department.",
    after: "The whole factory on one screen, a daily brief from the manager agent, and every risky decision in their hands.",
    less: "Waiting for reports, meetings to assemble the picture",
  },
];

/** Measures agreed and measured before and after in a pilot. */
export const KPIS: { name: string; how: string }[] = [
  { name: "Line efficiency", how: "Output × SMV ÷ (operators × minutes), from hourly output and time studies" },
  { name: "On-time shipments", how: "Shipments on time ÷ all shipments, from orders and shipment documents" },
  { name: "Air-freight cases", how: "Number and cost, from commercial and accounts records" },
  { name: "DHU and rework", how: "Defects ÷ pieces checked × 100, from reviewed inspections" },
  { name: "Unplanned downtime", how: "Minutes per line per day, from the downtime register" },
  { name: "Document turnaround", how: "Hours from submission to approval, from approvals and the audit log" },
  { name: "Month-end HR work", how: "Staff hours to prepare payroll input, before and after" },
  { name: "Questions answered", how: "Ask questions per week and the share answered with sources" },
];
