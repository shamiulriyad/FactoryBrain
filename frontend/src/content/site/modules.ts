/**
 * Product modules shown on /product and /product/[slug]. Every statement here
 * describes what the BunonBrain application actually does today (see
 * README.md, ARCHITECTURE.md and ACCESS_CONTROL.md). Capabilities that are
 * not built yet carry status "planned"; browser-only demonstrations carry
 * status "demo".
 */

export type ModuleStatus = "available" | "demo" | "planned";

export interface ModuleCapability {
  title: string;
  body: string;
  status?: ModuleStatus;
}

export interface ProductModule {
  slug: string;
  name: string;
  /** One line for menus and cards. */
  short: string;
  icon: IconName;
  status: ModuleStatus;
  group: "Operations" | "Production" | "Documents & Commercial" | "Intelligence" | "Platform" | "Workforce" | "Health & Welfare";
  summary: string;
  problem: string;
  how: { title: string; body: string }[];
  beneficiaries: { role: string; benefit: string }[];
  capabilities: ModuleCapability[];
  /** Real product screenshot under /public/site/screens (demo data). */
  screenshot?: { src: string; alt: string };
  notes?: string[];
  related: string[];
}

export type IconName =
  | "factory" | "gauge" | "scan" | "file" | "check" | "message" | "bot" | "chart" | "shield" | "users" | "clock" | "plug" | "layers" | "brain" | "bell"
  | "camera" | "cpu" | "mail" | "bank" | "badge" | "receipt" | "wrench" | "heart" | "sheet";

export const MODULES: ProductModule[] = [
  {
    slug: "production-planning",
    name: "Production Planning",
    short: "Orders, approval-gated plans, output and line efficiency.",
    icon: "factory",
    status: "available",
    group: "Production",
    summary:
      "Plan sewing output against buyer orders, record what each line actually produced, and see efficiency, work in progress and delivery risk calculated from the plant's own records.",
    problem:
      "Most plants plan in spreadsheets that drift from what happens on the floor. Planned and actual output are compared days later, efficiency is estimated rather than calculated, and a late order is noticed when it is already late.",
    how: [
      { title: "Set up the plant", body: "An administrator adds lines, shifts and styles with their SMV. Nothing is pre-seeded: the plan starts from your own data." },
      { title: "Plan and approve", body: "Planners draft a production plan per order and line. A plan is submitted for approval and only becomes active after an authorised manager approves it." },
      { title: "Record output", body: "Hourly or shift output is recorded on screen or imported from a file. Corrections are kept as corrections, so the original entry is never silently overwritten." },
      { title: "Compare and act", body: "Planned versus actual, line efficiency from SMV, WIP and order-level delivery risk update from the recorded output." },
    ],
    beneficiaries: [
      { role: "Planning & IE", benefit: "One plan of record, with time studies and line-balancing proposals built from observations." },
      { role: "Factory Manager", benefit: "Approves plans and sees which orders are at risk before the ex-factory date." },
      { role: "Production Supervisor", benefit: "Sees targets and recorded output for the lines they are assigned to." },
    ],
    capabilities: [
      { title: "Orders and styles", body: "Buyer orders with quantities and dates, styles with SMV, linked to the lines that make them." },
      { title: "Approval-gated plans", body: "Draft, submit, approve, activate, complete or cancel, with every change request resolved explicitly." },
      { title: "Output recording and import", body: "Manual entry and file import, with an audit-friendly correction flow." },
      { title: "Efficiency from SMV", body: "Line efficiency calculated from produced minutes against available minutes, not typed in." },
      { title: "WIP and delivery risk", body: "Work in progress per line and a risk view for each order against its delivery date." },
      { title: "Time study and line balancing", body: "Record operation observations, find the bottleneck and generate a balancing proposal that goes through approval before it is applied." },
    ],
    related: ["line-monitoring", "approvals-workflow", "reports-analytics"],
  },
  {
    slug: "line-monitoring",
    name: "Line Board & Floor Alerts",
    short: "Live line status, sensor readings and alerts for the floor.",
    icon: "gauge",
    status: "available",
    group: "Operations",
    summary:
      "A shared view of every sewing line: throughput, efficiency against target, bottlenecks and machine health, with floor alerts pushed to everyone watching in real time.",
    problem:
      "Supervisors learn about a stopped machine or a growing pile of bundles by walking the floor. By the time the information reaches the office, the hour is lost.",
    how: [
      { title: "Collect signals", body: "Machine, energy and bundle readings arrive through the sensor ingest API. Without hardware, a built-in simulator produces a realistic event stream for evaluation." },
      { title: "Compute the board", body: "The line board turns readings and recorded output into line status, efficiency and flags." },
      { title: "Broadcast alerts", body: "Alerts are stored by the server and sent to every open screen over a live channel, so acknowledging one updates it for everyone." },
    ],
    beneficiaries: [
      { role: "Monitoring Operator", benefit: "Watches the board and reviews alerts as they arrive." },
      { role: "Production Supervisor", benefit: "Sees which of their lines needs attention first." },
      { role: "Factory Manager", benefit: "Starts the day with a short morning brief instead of a long report." },
    ],
    capabilities: [
      { title: "Line status board", body: "Efficiency, target gap, WIP and non-productive time for each line, flagged as on track, watch or critical." },
      { title: "Floor alerts in real time", body: "Server-stored alerts broadcast over SignalR; read state is shared across the team." },
      { title: "Sensor ingest", body: "An API for machine telemetry, energy and RFID bundle scans, with safety limits on what it accepts." },
      { title: "Floor map", body: "A per-floor view of lines and machines." },
      { title: "Morning brief", body: "A generated summary of the top issues, pending decisions and risks for the day." },
    ],
    screenshot: { src: "/site/screens/overview.jpg", alt: "BunonBrain overview with line status board and floor status, demo data" },
    notes: ["Readings arrive over MQTT or HTTPS through the ingest API. Direct PLC and Modbus connectors are not included."],
    related: ["production-planning", "ai-agents", "integrations"],
  },
  {
    slug: "quality-inspection",
    name: "Quality Inspection",
    short: "A live QC camera that names the garment and boxes defects, with inspector review and DHU.",
    icon: "scan",
    status: "available",
    group: "Production",
    summary:
      "A live QC camera (or an uploaded photo) shows the garment to a vision model, which names the garment and boxes likely defects with their severity. Major defects alert the QC officer and the line supervisor at once, the inspector confirms or corrects every finding, and defect rates and DHU are calculated only from reviewed records.",
    problem:
      "Defect data is usually collected on paper and summarised weekly. It is hard to trace a defect back to a line and an hour, and impossible to check what an automated system claimed.",
    how: [
      { title: "Capture", body: "The live QC camera captures each new garment on its own, or an inspector uploads a photo with its line and style." },
      { title: "Analyse", body: "If a vision provider is configured, the image is analysed and likely defects are drawn as boxes. If not, the inspection is stored and marked for manual review; nothing is predicted." },
      { title: "Review", body: "The inspector accepts, rejects or corrects each finding and adds any that were missed." },
      { title: "Measure", body: "Defect rates and DHU are calculated from reviewed inspections only." },
    ],
    beneficiaries: [
      { role: "QC Inspector", benefit: "Faster documentation, with the final say on every finding." },
      { role: "Quality Manager", benefit: "Trends by line and defect category that can be trusted." },
      { role: "Factory Manager", benefit: "A quality picture tied to the lines that produced it." },
    ],
    capabilities: [
      { title: "Configurable vision provider", body: "Use the configured language model's vision capability or your own detection service through a documented HTTP contract." },
      { title: "Human review of every finding", body: "AI output is a suggestion until an inspector reviews it." },
      { title: "Defect taxonomy", body: "Administrators maintain the factory's own defect categories." },
      { title: "History and metrics", body: "Inspection history, defect rates and DHU from reviewed records." },
      { title: "Live QC camera", body: "A browser webcam at the QC table: the garment is named, defects are boxed, and a major defect rings the bell for the QC officer and the line's supervisor." },
    ],
    screenshot: { src: "/site/screens/qc.jpg", alt: "Quality inspection screen in BunonBrain, demo data" },
    related: ["production-planning", "reports-analytics", "ai-agents"],
  },
  {
    slug: "merchandising",
    name: "Merchandising & Documents",
    short: "Buyer orders, milestones and versioned order documents.",
    icon: "file",
    status: "available",
    group: "Production",
    summary:
      "Keep buyer orders, their milestones and every purchase order, tech pack and spec sheet in one place. Values are extracted from the documents with the quoted source, merchandisers confirm them, conflicts between documents are flagged, and every sample sent to the buyer is tracked until the buyer decides.",
    problem:
      "Order details live in email attachments and personal folders. When a buyer revises a PO, nobody is sure which version the floor is working from, or which quantity is correct.",
    how: [
      { title: "Upload", body: "Attach POs, tech packs and spec sheets (PDF, DOCX, CSV, text) to an order. New revisions are stored as versions." },
      { title: "Extract", body: "Values such as quantities, dates and sizes are extracted with the text they came from. By default a rule-based parser does this; a language model can be enabled instead." },
      { title: "Confirm", body: "A merchandiser corrects and confirms extracted values before they are used." },
      { title: "Resolve", body: "When two documents disagree, the conflict is flagged until someone resolves it." },
    ],
    beneficiaries: [
      { role: "Merchandiser", benefit: "One record per order, with the source of every value." },
      { role: "Planning", benefit: "Quantities and dates that have been confirmed, not copied." },
      { role: "Management", benefit: "Deadlines and missing information visible across orders." },
    ],
    capabilities: [
      { title: "Orders and milestones", body: "Buyer orders with milestone tracking and deadlines." },
      { title: "Versioned documents", body: "Every upload kept as a version, with the original file stored." },
      { title: "Sourced extraction", body: "Each extracted value shows the text it came from." },
      { title: "Conflict detection", body: "Disagreements between documents are flagged and resolved explicitly." },
      { title: "Sample approval tracker", body: "Lab dips, strike-offs, fit, size set, PP and shipment samples with the buyer's decision; replies past due and orders delivering soon without an approved PP sample are flagged." },
      { title: "Mail straight from the inbox", body: "Buyer POs and tech packs that arrive by email become draft documents from the factory inbox." },
    ],
    notes: ["There is no OCR for scanned images; images go to the configured AI model and are marked for review."],
    related: ["email-inbox", "production-planning", "commercial-lc"],
  },
  {
    slug: "approvals-workflow",
    name: "Approvals & Workflow",
    short: "Risk-tiered decisions, checked by the server and audited.",
    icon: "check",
    status: "available",
    group: "Platform",
    summary:
      "Risky actions wait in an approval queue instead of happening automatically. The server checks the approver's role and the risk tier, requires a reason to reject, and writes every decision to an append-only audit log.",
    problem:
      "When software can change a plan or move people between lines, someone accountable has to agree first, and there must be a record of who decided what and why.",
    how: [
      { title: "Propose", body: "Agents, production plans and line-balancing proposals create approval requests with a risk tier." },
      { title: "Decide", body: "An authorised person approves or rejects. High-risk items need a higher permission, and rejection needs a reason." },
      { title: "Record", body: "Each decision is written to the audit log in the same transaction. The audit table rejects edits and deletes at the database level." },
    ],
    beneficiaries: [
      { role: "Factory Manager", benefit: "One queue of decisions, ordered by risk." },
      { role: "Administrators", benefit: "A tamper-resistant record for internal review." },
    ],
    capabilities: [
      { title: "Risk tiers", body: "Low, medium and high risk, with separate permissions for high-risk decisions." },
      { title: "Server-side enforcement", body: "Permissions are checked by the API on every request, not just hidden in the interface." },
      { title: "Append-only audit log", body: "Decisions, role changes and settings changes are recorded and cannot be edited through the application." },
    ],
    screenshot: { src: "/site/screens/approvals.jpg", alt: "Approvals queue in BunonBrain, demo data" },
    related: ["access-control", "ai-agents", "production-planning"],
  },
  {
    slug: "ask-and-knowledge",
    name: "Ask BunonBrain & Knowledge Base",
    short: "Answers from your manuals and policies, with sources.",
    icon: "message",
    status: "available",
    group: "Intelligence",
    summary:
      "Ask questions in Bangla or English and get answers drawn from your company's own manuals, procedures and policies, plus a shared library, with the source passages cited so every answer can be checked. Tables, charts, diagrams and scanned pages in PDFs are read too.",
    problem:
      "Procedures and buyer requirements are spread across documents few people read. Supervisors ask the same questions repeatedly, and answers depend on who is asked.",
    how: [
      { title: "Ingest", body: "A Document Controller or administrator adds the company's documents. They are split into passages, with tables, charts and scanned pages read, and indexed in that company's own store." },
      { title: "Retrieve", body: "Each question is matched against the index with hybrid search: vector similarity and keyword (BM25) ranking." },
      { title: "Answer with sources", body: "A language model writes the answer from the retrieved passages and cites them. With no model configured, the system runs in a clearly labelled demo mode." },
    ],
    beneficiaries: [
      { role: "Supervisors", benefit: "Quick, sourced answers on the floor." },
      { role: "Compliance & HR", benefit: "Policies that are actually consulted." },
      { role: "Administrators", benefit: "Control over which provider and model are used." },
    ],
    capabilities: [
      { title: "Hybrid retrieval", body: "Vector and BM25 search combined for better recall on technical terms." },
      { title: "Cited answers", body: "Every answer lists the passages it used." },
      { title: "Choice of provider", body: "OpenAI, Anthropic or Google Gemini, configured by an administrator; API keys are stored encrypted." },
      { title: "Controlled reindexing", body: "Changing embedding settings shows a plan and cost first and runs only after confirmation." },
      { title: "One store per company", body: "Each company's documents are searched only for its own people, next to a shared library. Monthly usage limits keep costs predictable." },
      { title: "Tables, charts and scans", body: "PDF tables keep their rows and columns, charts and diagrams are described, and scanned pages are read, so answers can cite them." },
    ],
    related: ["ai-agents", "reports-analytics"],
  },
  {
    slug: "ai-agents",
    name: "Agents & Insights",
    short: "Eight AI agents that read the factory and propose actions for approval.",
    icon: "bot",
    status: "available",
    group: "Intelligence",
    summary:
      "Eight agents each watch one part of the factory: line efficiency, maintenance and uptime, production planning, quality, store and inventory, workforce and attendance, Excel analytics and allocation, and a manager orchestrator that ranks what matters. Their output becomes insights and, where action is needed, approval requests; agents never act on their own. Each company's agents run on that company's data only.",
    problem:
      "Dashboards show numbers but rarely say what to do next. Automated systems that act without oversight are not acceptable on a production floor.",
    how: [
      { title: "Analyse", body: "Each agent reads its own part of the factory: lines, machines, plans, inspections, stock or attendance." },
      { title: "Combine", body: "The Manager Orchestrator Agent ranks findings by what they put at risk." },
      { title: "Propose", body: "Recommended actions go to the approval queue with a risk tier." },
    ],
    beneficiaries: [
      { role: "Factory Manager", benefit: "Ranked recommendations instead of raw numbers." },
      { role: "Supervisors", benefit: "Early warning on efficiency drops and machine trouble." },
    ],
    capabilities: [
      { title: "Line efficiency analysis", body: "Finds lines falling behind target and likely causes." },
      { title: "Maintenance and uptime", body: "Flags machines at risk from their readings." },
      { title: "Planning, quality, store and workforce", body: "Orders at risk, repeating defects, stock below re-order level and attendance patterns, each with a recommended action." },
      { title: "Human in the loop", body: "Every proposed action passes through approvals." },
    ],
    related: ["approvals-workflow", "line-monitoring", "ask-and-knowledge"],
  },
  {
    slug: "excel-ai",
    name: "Excel AI Analyst",
    short: "Chat with factory data and spreadsheets; every number checked.",
    icon: "sheet",
    status: "available",
    group: "Intelligence",
    summary:
      "Ask questions about the factory's own data or an uploaded Excel or CSV file, in Bangla or English. The language model never does the arithmetic: verified tools for allocation, reconciliation and delay risk calculate, every figure is checked before it is shown, and a proposed plan change goes to Approvals instead of being applied.",
    problem:
      "Planning and commercial teams live in spreadsheets: allocation sheets, supplier statements, goods-received exports. Comparing them by hand takes hours, and a chatbot that guesses numbers is worse than none.",
    how: [
      { title: "Attach", body: "Upload a spreadsheet and confirm how its columns map, or ask about the factory's own records directly." },
      { title: "Ask", body: "The question goes to a set of verified tools; each answer comes as a checked table with a chart and its sources." },
      { title: "Try a scenario", body: "See before and after for a what-if, such as two hours of overtime on a line, without saving anything." },
      { title: "Propose", body: "A change to the plan becomes an approval request. Nothing reaches Planning until someone else approves it." },
    ],
    beneficiaries: [
      { role: "IE / Planning", benefit: "Allocation and delay-risk answers in minutes, with the working shown." },
      { role: "Procurement", benefit: "Supplier sheets reconciled against POs and goods received, differences listed." },
      { role: "Management", benefit: "Answers they can export, and proposals they can approve or reject." },
    ],
    capabilities: [
      { title: "Verified calculations", body: "Allocation, reconciliation and delay risk calculated by tools and checked before display." },
      { title: "Sources and trace", body: "Every answer lists the files and records it used and the steps it took." },
      { title: "Scope enforced", body: "A supervisor's question about another line is refused by the server, and another company's files are never visible." },
      { title: "Approval, not auto-apply", body: "Proposals need a second person; approving your own is refused, and every step is audited." },
      { title: "Export", body: "Tables and results export to Excel." },
    ],
    related: ["ai-agents", "production-planning", "approvals-workflow"],
  },
  {
    slug: "reports-analytics",
    name: "Reports & Analytics",
    short: "Efficiency, quality and delivery measures from recorded data.",
    icon: "chart",
    status: "available",
    group: "Intelligence",
    summary:
      "Measures that managers and buyers ask about, calculated from the records the plant keeps in BunonBrain: planned versus actual, line efficiency, WIP, defect rates and DHU, and delivery risk.",
    problem:
      "Reports assembled by hand each week are late, inconsistent between people, and hard to trace back to source.",
    how: [
      { title: "Record once", body: "Output, inspections and orders are recorded in their own modules." },
      { title: "Calculate consistently", body: "Measures use documented formulas, the same way every time." },
      { title: "Scope by role", body: "Each person sees the factories and lines their role allows." },
    ],
    beneficiaries: [
      { role: "Management", benefit: "Consistent numbers across lines and factories." },
      { role: "Buyers' audits", benefit: "Figures that trace back to individual records." },
    ],
    capabilities: [
      { title: "Production measures", body: "Planned vs actual, efficiency from SMV, WIP, non-productive time." },
      { title: "Quality measures", body: "Defect rates and DHU from reviewed inspections." },
      { title: "Delivery risk", body: "Order-level risk against delivery dates." },
    ],
    related: ["production-planning", "quality-inspection", "line-monitoring"],
  },
  {
    slug: "access-control",
    name: "Role-Based Access Control",
    short: "23 roles of a garment plant and its medical centre, factory and line scope, checked on every request.",
    icon: "shield",
    status: "available",
    group: "Platform",
    summary:
      "People see and do only what their job requires. Twenty-eight system roles, one for each desk of a garment plant and its medical centre, grant module permissions scoped to a factory and, for supervisors, to their assigned lines. Each factory's data is kept apart, clinical records stay with the medical team, and the API checks a permission on every request.",
    problem:
      "In a multi-factory group, a supervisor should not see another factory's data, and a worker should not see colleagues' records. Hiding buttons is not enough.",
    how: [
      { title: "Assign roles", body: "Administrators give each person one or more roles: from Super Admin, Factory Admin and Factory Manager to Merchandiser, Commercial, Procurement, Accounts, Store, QC, Compliance, HR, IE / Planning, Maintenance, Security, Monitoring, Document Controller, Management Viewer, IT and Worker, plus three medical centre roles: Medical Admin, Doctor and Nurse." },
      { title: "Scope", body: "Accounts are tied to factories, and supervisors to production lines." },
      { title: "Enforce", body: "Every API endpoint declares the permission it needs; requests without it are refused." },
    ],
    beneficiaries: [
      { role: "Group management", benefit: "Separate factories in one system." },
      { role: "IT & administrators", benefit: "Clear, auditable access rules." },
      { role: "Workers", benefit: "Access to their own information only." },
    ],
    capabilities: [
      { title: "Twenty-eight system roles", body: "From platform administration to individual workers and the medical team, each with its own menu and home dashboard." },
      { title: "Health-private permissions", body: "Clinical records open only to medical roles. Super Admins and Factory Admins don't inherit them; a medical role has to be given." },
      { title: "Factory and line scope", body: "Each factory's orders, inspections, production, documents, approvals, alerts and mail are kept apart; a record of another factory answers as not found." },
      { title: "Read-only management view", body: "Owners and directors see the whole factory without being able to change or approve anything." },
      { title: "Session security", body: "Short-lived access tokens kept in memory and an HttpOnly refresh cookie; deactivating a user ends their sessions immediately." },
      { title: "Audit of access changes", body: "Role and account changes are written to the audit log." },
    ],
    related: ["approvals-workflow", "workforce"],
  },
  {
    slug: "workforce",
    name: "Workforce Management",
    short: "Worker register, assignments, and a workforce hub on live records.",
    icon: "users",
    status: "available",
    group: "Workforce",
    summary:
      "Keep worker profiles in the same system as the lines they work on. Assign people to lines and workstations, link a worker to a login account, and see headcount, attendance, leave, overtime and performance for the factory in one Workforce hub.",
    problem:
      "Worker records, line assignments and skills usually sit in separate registers, so planners cannot see who is available or trained for an operation.",
    how: [
      { title: "Profiles", body: "HR and administrators create worker profiles one by one or by import, with employment details visible according to role." },
      { title: "Assignment", body: "Supervisors and managers assign workers to lines and workstations within their scope, with a full history." },
      { title: "One hub", body: "The Workforce hub shows headcount by department and line, today's attendance, leave, overtime and performance from the server's records." },
    ],
    beneficiaries: [
      { role: "HR / Attendance Officer", benefit: "One directory linked to the production structure." },
      { role: "Supervisors", benefit: "Know who is assigned to each workstation and who is in today." },
      { role: "Workers", benefit: "See their own record through a linked account." },
    ],
    capabilities: [
      { title: "Worker profiles", body: "Create, import and edit profiles, with employment details visible only to permitted roles." },
      { title: "Workstation assignment", body: "Move workers between lines and workstations in scope; every change is kept." },
      { title: "Account linking", body: "Connect a worker profile to a sign-in account." },
      { title: "Workforce hub", body: "Headcount, attendance today, leave records, overtime requests and workforce analytics together." },
    ],
    screenshot: { src: "/site/screens/workforce.jpg", alt: "BunonBrain Workforce hub with active workers, attendance, overtime awaiting approval and headcount by department and line" },
    related: ["attendance-shifts", "medical-centre", "access-control"],
  },
  {
    slug: "attendance-shifts",
    name: "Attendance & Shift Management",
    short: "RFID check-in, shifts, breaks, leave and overtime approval on the server.",
    icon: "clock",
    status: "available",
    group: "Workforce",
    summary:
      "Server-side attendance, shifts, breaks, holidays, leave and overtime, governed by the same roles and scope as the rest of BunonBrain. Work dates, lateness and overtime follow each factory's time zone.",
    problem:
      "Attendance and overtime drive both payroll and compliance. They need to sit next to production data, under clear access rules, with every correction traceable.",
    how: [
      { title: "Punches", body: "Card readers (RFID) or authorised staff record check-ins, check-outs and breaks; each event keeps its source." },
      { title: "Shifts", body: "Shifts with their breaks are assigned to workers; lateness, early departure and over-break are calculated from them." },
      { title: "Approvals", body: "Overtime is requested and approved, corrections are reviewed, and leave is recorded as an approved document." },
    ],
    beneficiaries: [
      { role: "HR / Attendance Officer", benefit: "Attendance, leave and overtime in one controlled system." },
      { role: "Management", benefit: "Labour availability next to the production plan." },
      { role: "Supervisors", benefit: "Who is checked in, on break or late, line by line." },
    ],
    capabilities: [
      { title: "Attendance records", body: "Daily figures, sessions, missing punches and reports per factory and line." },
      { title: "Shifts and assignment", body: "Shift calendars with breaks, assigned to workers in bulk." },
      { title: "Overtime and corrections", body: "Request, approve and confirm payable overtime; review attendance corrections." },
      { title: "Holidays and leave", body: "Factory holidays and approved leave keep people from being counted absent." },
    ],
    related: ["workforce", "production-planning"],
  },
  {
    slug: "medical-centre",
    name: "Medical Centre & Worker Health",
    short: "The factory clinic, live emergencies, medicines, checkups and referrals, with health records kept private.",
    icon: "heart",
    status: "available",
    group: "Health & Welfare",
    summary:
      "Run the factory medical centre in the same system as the floor: emergencies raised from anywhere and answered live, walk-in visits and consultations, prescriptions and the medicine store, health checkup campaigns, hospital referrals, Bangla-first health awareness, occupational health and welfare complaints. Clinical records open only to the medical team, every opening is logged, and management sees counts, never people.",
    problem:
      "Most factory clinics still keep paper registers. An emergency upstairs is reported by phone, medicines expire on the shelf, checkup results are filed and forgotten, and the first-aid and accident registers a buyer's auditor asks for take days to put together. Where records are digital, a worker's health is often visible to far more people than it should be.",
    how: [
      { title: "Report", body: "A supervisor, security guard, HR or the worker raises an emergency with its type and location. The medical team gets it live, and the factory's manual procedure stays on screen in case the connection drops." },
      { title: "Treat", body: "The nurse registers the visit and records vital signs and triage. The doctor consults, records the diagnosis and completes the visit with an outcome and, if needed, a follow-up." },
      { title: "Prescribe and dispense", body: "The doctor finalises the prescription, with a warning when a medicine matches a recorded allergy. The store dispenses first-expiry-first-out and sees the medicines, never the diagnosis." },
      { title: "Follow up", body: "Appointments, follow-ups, checkup reviews and hospital referrals are tracked until they are closed, with reminders for what is due." },
    ],
    beneficiaries: [
      { role: "Doctor & Nurse", benefit: "Visits, prescriptions and emergencies on one screen, in the order they need attention." },
      { role: "Medical Admin & Store", benefit: "Medicine stock with expiry and low-stock alerts, and registers ready for the auditor." },
      { role: "Welfare and Health & Safety Officers", benefit: "Complaints, welfare requests, injuries and exposures with corrective actions, without access to clinical records." },
      { role: "Workers", benefit: "A Bangla-first page to raise an emergency, request an appointment, see their medicines and send a complaint, anonymously if they choose." },
      { role: "Management", benefit: "Anonymised counts and trends; groups smaller than three people are never shown." },
    ],
    capabilities: [
      { title: "Live emergencies", body: "Raised by supervisors, security, HR or the worker, followed from report to closure, with a manual fallback procedure when the connection is down." },
      { title: "Visits and consultations", body: "Registration, range-checked vital signs, triage, the doctor's diagnosis and plan, outcome and follow-up." },
      { title: "Prescriptions and medicine store", body: "Catalogue, batches, receipts, adjustments and a ledger of every movement; first-expiry-first-out dispensing; expiry and low-stock alerts." },
      { title: "Health checkup campaigns", body: "Blood pressure, pulse, BMI, vision, haemoglobin and blood sugar for a department or line, each result reviewed by a doctor." },
      { title: "Hospital referrals", body: "Hospital directory, transport and escort, the hospital visit and its outcome." },
      { title: "Occupational health", body: "Injuries, accidents, heat, chemical, noise and dust exposure, with root cause, days lost and corrective actions." },
      { title: "Complaints and welfare", body: "Complaints and assistance requests, optionally anonymous, assigned, escalated and rated by the worker." },
      { title: "Bangla-first awareness", body: "Health content in Bangla, with English optional, and sessions with attendance and feedback." },
      { title: "12 medical documents", body: "Visit, first-aid and medicine distribution registers, accident and referral forms, checkup and monthly reports, as PDFs with approval." },
      { title: "Private by design", body: "Clinical access comes only with a medical role, even for administrators, and every opening is written to an append-only access log." },
      { title: "AI for paperwork only", body: "Draft visit summaries and Bangla or English awareness content for a person to edit. AI never diagnoses, prescribes or decides fitness for work." },
    ],
    notes: [
      "Emergency alerts appear in the application, live and as notifications. SMS and phone calls are not included.",
      "Referral details are entered by the coordinator; there is no direct connection to hospital systems.",
    ],
    related: ["workforce", "compliance-licenses", "access-control"],
  },
  {
    slug: "monitoring-camera-ai",
    name: "Monitoring Room & Camera AI",
    short: "Cameras, devices, events and alerts live, with AI analysis of camera frames.",
    icon: "camera",
    status: "available",
    group: "Operations",
    summary:
      "A central monitoring room for the cameras, devices and alerts of the factories and lines a person is responsible for. Camera frames can be analysed by AI for people, activity, helmets and safety vests, and confirmed changes become events and alerts.",
    problem:
      "Cameras record, but nobody watches every screen. Problems are found later on the recording, if at all.",
    how: [
      { title: "Live feed", body: "Events and alerts arrive in real time on every open screen, newest first and in local time." },
      { title: "Camera AI", body: "A browser camera's frames are analysed on the server by a vision model; frames are not stored." },
      { title: "Act", body: "Alerts are acknowledged, escalated or resolved, and every action is kept." },
    ],
    beneficiaries: [
      { role: "Monitoring Operator", benefit: "One screen for cameras, devices and alerts." },
      { role: "Factory Manager", benefit: "Safety issues raised as alerts, not discovered later." },
    ],
    capabilities: [
      { title: "Monitoring room", body: "Cameras, devices, live events and active alerts across your scope." },
      { title: "Camera AI", body: "People, activity, helmet and safety-vest checks with approximate boxes. No face recognition." },
      { title: "Alert workflow", body: "Acknowledge, escalate, resolve or dismiss, with history." },
      { title: "Simulated data labelled", body: "Simulated events are marked as such everywhere they appear." },
    ],
    screenshot: { src: "/site/screens/monitoring.jpg", alt: "BunonBrain monitoring room with cameras, devices, active alerts and a live event feed (simulated events labelled)" },
    related: ["machine-monitoring", "line-monitoring"],
  },
  {
    slug: "machine-monitoring",
    name: "Machine Monitoring (IoT)",
    short: "Running, idle, stopped or in error, from sensors over MQTT, with piece counts.",
    icon: "cpu",
    status: "available",
    group: "Operations",
    summary:
      "ESP32 sensors and piece counters report over MQTT or HTTPS. BunonBrain derives each machine's state, records downtime and counts production, and flags machines that stop or go offline.",
    problem:
      "A stopped machine is noticed on a floor walk, and output is counted by hand at the end of the hour.",
    how: [
      { title: "Connect", body: "Register sensors and counters as devices; they send readings over MQTT (preferred) or HTTPS." },
      { title: "Derive", body: "Readings become machine states (running, idle, stopped, error, offline) and production counts." },
      { title: "Report", body: "Uptime, downtime and counts feed the line view, analytics and planned-versus-actual." },
    ],
    beneficiaries: [
      { role: "Production Supervisor", benefit: "Which machines stopped, and since when." },
      { role: "Maintenance", benefit: "Errors and downtime history per machine." },
      { role: "Planning", benefit: "Actual output from counters, not tallies." },
    ],
    capabilities: [
      { title: "Machine states", body: "Running, idle, stopped, error, maintenance and offline, with reasons." },
      { title: "Piece counters", body: "Production counts with resets, corrections and duplicate handling." },
      { title: "Device health", body: "Heartbeats and online / offline status per device." },
      { title: "IoT simulator", body: "Evaluate the whole flow before any hardware is installed; simulated data is labelled." },
    ],
    related: ["monitoring-camera-ai", "integrations", "production-planning"],
  },
  {
    slug: "floor-map-brain",
    name: "Floor Map & Factory Brain",
    short: "Every floor's live status, and a map of how lines, machines and orders connect.",
    icon: "layers",
    status: "available",
    group: "Intelligence",
    summary:
      "The floor map shows each production floor with its people, machines, open alerts and an OK / Watch / Act status. Factory Brain draws the factory as a graph: floors, lines, machines, open orders, buyers, styles, targets and open risks.",
    problem:
      "Managers see one screen per module and have to connect the dots themselves.",
    how: [
      { title: "Roll up", body: "Alerts, machine states and exceptions are rolled up per floor; only real data sets a status." },
      { title: "Connect", body: "The graph links each order to its buyer, style and lines, and each risk to what it threatens." },
      { title: "Open", body: "Every node and floor opens the record behind it." },
    ],
    beneficiaries: [
      { role: "Factory Manager", benefit: "The whole building at a glance." },
      { role: "Planners", benefit: "See which orders depend on a line with a problem." },
    ],
    capabilities: [
      { title: "Live floor map", body: "Floors stacked like the building, with status, people, machines and alerts." },
      { title: "Floor pages", body: "Lines, machine states and recent alerts for one floor." },
      { title: "Factory graph", body: "Floors, lines, machines, orders, buyers, styles, targets and risks, filterable by kind." },
    ],
    screenshot: { src: "/site/screens/floor-map.jpg", alt: "BunonBrain live floor map with three production floors, checked-in workers, machines, open alerts and cameras" },
    related: ["line-monitoring", "machine-monitoring", "ai-agents"],
  },
  {
    slug: "document-automation",
    name: "Document Automation",
    short: "71 factory documents in twelve departments, checked against each other and exported to PDF, Excel or Word.",
    icon: "file",
    status: "available",
    group: "Documents & Commercial",
    summary:
      "Seventy-one factory documents, from daily production and attendance reports to LCs, supplier bills and fire drill records, are generated from the records already in BunonBrain or filled in as forms with server-side calculations. They are checked against each other before anyone relies on them, reviewed and approved by risk, and exported to PDF, Excel or Word.",
    problem:
      "Clerks retype the same figures into many forms, and buyers and auditors receive documents nobody can trace back to a record.",
    how: [
      { title: "Generate or fill", body: "Reports are generated from the factory's records; forms fill themselves from the registers (workers, machines, store items, suppliers, buyer orders)." },
      { title: "Check", body: "Missing values, errors and warnings are listed before submission, including checks against other documents." },
      { title: "Approve and export", body: "Documents go through review and approval by risk and are exported in the format the reader needs." },
      { title: "Remind", body: "Scheduled drafts, missing and overdue documents, expiring licenses and due maintenance are notified to the people responsible." },
    ],
    beneficiaries: [
      { role: "Document Controller", benefit: "One register of every document and its status." },
      { role: "Compliance", benefit: "Each figure traceable to a record." },
    ],
    capabilities: [
      { title: "71 document types", body: "Production, HR, store, quality, merchandising, commercial, compliance, procurement, accounts, maintenance, security and devices." },
      { title: "Cross-checks", body: "Invoice against packing list and LC, supplier bill against PO and goods received, salary sheet against payroll input, gate movements against gate passes." },
      { title: "Review and approval", body: "Versioned documents; high-risk ones need a reviewer and a different approver, and nobody approves their own." },
      { title: "AI where it helps", body: "Uploads read by rules first and the configured AI only for what is missing; AI drafts of free-text fields for a person to edit." },
      { title: "PDF, Excel, Word", body: "Exports in the format the reader needs, Bangla included." },
    ],
    related: ["commercial-lc", "compliance-licenses", "procurement-accounts", "email-inbox"],
  },
  {
    slug: "email-inbox",
    name: "Email Inbox & AI Replies",
    short: "Factory mailboxes read for you: attachments become draft documents, replies are drafted by AI.",
    icon: "mail",
    status: "available",
    group: "Documents & Commercial",
    summary:
      "BunonBrain reads the factory's mailboxes (Gmail, Outlook or company mail over IMAP), shows each message with the document type it points to, turns an attachment into a draft document in one step, and drafts a reply for a person to check and send from their own mail. Nothing is ever sent by BunonBrain.",
    problem:
      "Merchandisers and commercial staff spend hours a day reading buyer, supplier and bank mail, opening attachments and retyping them into spreadsheets, then chasing replies.",
    how: [
      { title: "Connect", body: "An administrator connects a mailbox once; the password is stored encrypted and the mailbox is only read, never changed." },
      { title: "Read", body: "New mail arrives every few minutes, with its attachments and the document it most likely is: a PO, PI, LC, invoice or bill." },
      { title: "Make the document", body: "One click turns an attachment into a draft document; values are read from it with their source and a person confirms them." },
      { title: "Reply", body: "An AI draft of the reply, in the mail's language, English or Bangla, with facts it doesn't know left as [needs input]. The person edits and sends it." },
    ],
    beneficiaries: [
      { role: "Merchandiser", benefit: "Buyer POs and tech packs become documents without retyping." },
      { role: "Commercial", benefit: "Bank and LC mail filed with the documents it concerns." },
      { role: "Management", benefit: "Every message handled, dismissed or turned into a document is recorded." },
    ],
    capabilities: [
      { title: "IMAP mailboxes", body: "Gmail, Outlook or company mail, several per factory, read-only." },
      { title: "Document type suggestion", body: "Each message and attachment labelled with the document it points to." },
      { title: "Draft document from an attachment", body: "Created with the reader's own document rights and AI extraction for review." },
      { title: "AI reply draft", body: "Never sent and never stored; only the fact that a draft was made is audited." },
      { title: "Kept per factory", body: "Each factory's mail is visible only to that factory's readers." },
    ],
    notes: ["Gmail and Outlook need an app password (two-step sign-in turned on)."],
    related: ["merchandising", "document-automation", "commercial-lc"],
  },
  {
    slug: "commercial-lc",
    name: "Commercial, LC & Banking",
    short: "Export LCs, amendments, BTB LCs, UD / UP, EXP and bank documents checked before the bank sees them.",
    icon: "bank",
    status: "available",
    group: "Documents & Commercial",
    summary:
      "The commercial file of every export: master LC and its amendments, back-to-back LCs, UD / UP, EXP, invoices, packing lists, bills of exchange and bank submissions. BunonBrain checks them against each other before submission, so discrepancies are fixed in the factory instead of at the bank.",
    problem:
      "A small mismatch between an invoice, a packing list and the LC, a late presentation or a shipment after the latest date is enough for the bank to raise a discrepancy, and the money waits.",
    how: [
      { title: "Record the LC", body: "Value with tolerance, latest shipment and expiry dates, presentation period, partial shipment and transhipment." },
      { title: "Amend", body: "An accepted and approved amendment changes the terms every later check uses; a pending or rejected one changes nothing." },
      { title: "Check", body: "Invoices, shipments, BTB LCs, bills of exchange and bank submissions are checked against the LC as amended." },
      { title: "Follow up", body: "The LC position shows invoiced, BTB opened, presented, realised and outstanding amounts per LC." },
    ],
    beneficiaries: [
      { role: "Commercial / Shipping Officer", benefit: "Discrepancies caught before the documents leave the factory." },
      { role: "Accounts", benefit: "Realisation and short payments visible per LC." },
      { role: "Management", benefit: "Every LC's position on one page." },
    ],
    capabilities: [
      { title: "Export LC and amendments", body: "Value with tolerance, dates and terms, with amendments applied in order once accepted." },
      { title: "Back-to-back LCs", body: "All BTB LCs of a master LC above 75% of its value are flagged." },
      { title: "Invoice and shipment checks", body: "Currency, buyer, LC value with tolerance, expiry, latest shipment date, partial shipment." },
      { title: "Bill of exchange", body: "Amount and currency against the invoice; a bill drawn on the buyer instead of a bank is flagged." },
      { title: "Bank submission and realisation", body: "Late presentation, presentation after expiry, bank discrepancies and short realisation." },
      { title: "UD / UP and EXP", body: "Recorded and checked against the invoice." },
    ],
    related: ["document-automation", "procurement-accounts", "email-inbox"],
  },
  {
    slug: "compliance-licenses",
    name: "Compliance & Licenses",
    short: "Licenses with expiry reminders, fire drills, audits and training, ready for the buyer's auditor.",
    icon: "badge",
    status: "available",
    group: "Documents & Commercial",
    summary:
      "Trade, fire, boiler, environment, ETP and buyer certifications with their expiry dates; fire drills with evacuation times; compliance audits with their corrective actions; safety inspections and training records. Reminders go out before anything expires.",
    problem:
      "License renewals and drill dates are kept in a spreadsheet or in someone's memory. An expired certificate is found by the auditor, and the order is at risk.",
    how: [
      { title: "Record", body: "Each license or certificate with its issuer, number and expiry; a renewal replaces the old one." },
      { title: "Remind", body: "Notifications 30, 15 and 7 days before expiry and when expired, once each, to compliance and the approvers." },
      { title: "Drill and audit", body: "Fire drills measure evacuation against the target and count people not accounted for; open critical audit findings need a corrective action." },
    ],
    beneficiaries: [
      { role: "Compliance Officer", benefit: "One register instead of a spreadsheet and a calendar." },
      { role: "Factory Manager", benefit: "Nothing expires unnoticed before a buyer audit." },
    ],
    capabilities: [
      { title: "License and certificate register", body: "Trade, factory, fire, boiler, environment, ETP, bond, IRC / ERC, BGMEA and buyer certifications." },
      { title: "Expiry reminders", body: "30 / 15 / 7 days before and on expiry, once per step." },
      { title: "Fire drill record", body: "Evacuation minutes, people accounted for, corrective actions, and gaps of more than six months flagged." },
      { title: "Audits, safety and training", body: "Findings by severity, safety checklists and trained workers named from the directory." },
    ],
    related: ["document-automation", "access-control"],
  },
  {
    slug: "procurement-accounts",
    name: "Procurement, Store & Accounts",
    short: "Approved suppliers, supplier POs, goods received and bills matched three ways before payment.",
    icon: "receipt",
    status: "available",
    group: "Documents & Commercial",
    summary:
      "From the approved supplier list to payment: supplier POs, fabric and trims bookings, proforma invoices, goods received into store, the stock ledger, supplier bills matched against the PO and the goods received, payment vouchers and salary sheets checked against the approved payroll input.",
    problem:
      "Bills are paid without matching them to what was ordered and what actually arrived, suppliers are typed differently on every document, and stock moves without a record.",
    how: [
      { title: "Approve suppliers", body: "Each supplier registered once and approved; on hold or blacklisted suppliers are flagged wherever they appear." },
      { title: "Order and receive", body: "Supplier POs and bookings; approved GRNs add stock and are checked against the PO." },
      { title: "Match and pay", body: "A supplier bill is matched to the PO and the goods received before a voucher is paid." },
    ],
    beneficiaries: [
      { role: "Procurement Officer", benefit: "Suppliers, POs, bookings and pending deliveries in one place." },
      { role: "Store Officer", benefit: "A stock ledger that moves only through approved documents." },
      { role: "Accounts Officer", benefit: "Bills matched three ways; salaries checked against payroll input." },
    ],
    capabilities: [
      { title: "Approved supplier list", body: "Supplier registration with status, terms and currency; a supplier register report." },
      { title: "Supplier PO, booking and PI", body: "Amounts calculated; under-booking and PIs above the PO flagged." },
      { title: "Store and stock ledger", body: "GRN, requisition, issue note; stock never goes below zero; fabric by roll." },
      { title: "Three-way match", body: "Supplier bill against the supplier PO and the quantities received on approved GRNs." },
      { title: "Payment voucher and salary sheet", body: "Bank details required for bank payments; gross and net calculated; checked against payroll input." },
    ],
    related: ["document-automation", "commercial-lc", "workforce"],
  },
  {
    slug: "maintenance-gate",
    name: "Maintenance & Gate Security",
    short: "Breakdowns with their cause, preventive maintenance reminders, and goods checked at the gate.",
    icon: "wrench",
    status: "available",
    group: "Operations",
    summary:
      "Maintenance officers record breakdowns with the cause and the downtime, plan preventive maintenance with due-date reminders and request spare parts against store stock. Security checks every movement at the gate against an approved gate pass and keeps the visitor register.",
    problem:
      "Machines are repaired but the cause is never recorded, preventive maintenance is skipped, and goods leave the gate on a pass nobody approved.",
    how: [
      { title: "Record", body: "A breakdown needs its cause and downtime; preventive work marks the planned task as done." },
      { title: "Plan and remind", body: "Each machine's tasks, weekly to yearly, with a reminder a week before they are due and when overdue." },
      { title: "Check at the gate", body: "Every movement is matched to its gate pass: approved, the right direction, the right date and the right count." },
    ],
    beneficiaries: [
      { role: "Maintenance Officer", benefit: "Downtime by cause and machine, and nothing due forgotten." },
      { role: "Security / Gate Officer", benefit: "A clear check for every movement, without seeing store documents." },
      { role: "Factory Manager", benefit: "Breakdown causes and gate exceptions on record." },
    ],
    capabilities: [
      { title: "Breakdown and maintenance record", body: "Cause, downtime, parts and their cost, filled from the machine register." },
      { title: "Preventive maintenance plan", body: "Next due dates calculated; reminders before and after they are due." },
      { title: "Spare parts requisition", body: "Checked against store stock; parts the store doesn't hold flagged to buy." },
      { title: "Downtime & PM register", body: "Breakdowns by cause and machine, and every task's status." },
      { title: "Gate movement log and visitor register", body: "Unapproved passes, count mismatches and passes used twice flagged." },
    ],
    related: ["machine-monitoring", "procurement-accounts", "document-automation"],
  },
  {
    slug: "integrations",
    name: "Data Sources & Integrations",
    short: "MQTT and HTTPS ingest, file imports, and every source's status on one page.",
    icon: "plug",
    status: "available",
    group: "Platform",
    summary:
      "BunonBrain works from the data the plant already has. Sensor readings arrive through an ingest API, output can be imported from files, and documents feed merchandising and the knowledge base.",
    problem:
      "New systems that demand new hardware and new habits stall. Adoption works when the first step uses what the factory already records.",
    how: [
      { title: "Start with files", body: "Import output and upload documents with no extra hardware." },
      { title: "Add readings", body: "Send machine, energy or RFID readings to the ingest API when ready." },
      { title: "Evaluate safely", body: "A simulator generates realistic readings so the system can be explored before any hardware is connected." },
    ],
    beneficiaries: [
      { role: "IT / Device Administrator", benefit: "A documented ingest contract with safety limits." },
      { role: "Management", benefit: "Start small, add sources over time." },
    ],
    capabilities: [
      { title: "MQTT and HTTPS ingest", body: "Machine sensors, piece counters, energy meters and RFID readers over MQTT (preferred) or HTTPS." },
      { title: "File imports", body: "Output import and document uploads." },
      { title: "Simulator", body: "A built-in event stream for demonstrations and evaluation." },
      { title: "Integration status", body: "Every source with its devices, record counts and last activity, on one page." },
      { title: "Direct PLC / Modbus connectors", body: "Not included today.", status: "planned" },
    ],
    screenshot: { src: "/site/screens/integrations.jpg", alt: "BunonBrain integrations page listing RFID readers, attendance card readers, machine sensors and production counters with their devices and records" },
    related: ["machine-monitoring", "line-monitoring", "merchandising"],
  },
];

export const moduleBySlug = (slug: string) => MODULES.find((m) => m.slug === slug);

export const STATUS_LABEL: Record<ModuleStatus, string> = {
  available: "Available",
  demo: "Demo preview",
  planned: "Planned",
};
