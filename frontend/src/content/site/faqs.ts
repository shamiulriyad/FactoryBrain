/** Frequently asked questions. Answers describe the product as it is today. */
export interface Faq {
  q: string;
  a: string;
  category: "Product" | "Data & security" | "Getting started" | "AI";
}

export const FAQS: Faq[] = [
  {
    category: "Product",
    q: "What is BunonBrain?",
    a: "BunonBrain is the brain of a garment factory: one connected system that sees the floor through cameras, machine sensors and card readers, remembers every document, thinks with eight AI agents and tells the right person what to do, while people approve every decision that matters. It brings production planning, line and machine monitoring, quality inspection, merchandising, 71 factory documents (from daily reports to LCs, supplier bills and licenses), the factory email inbox, approvals, workforce records and the factory medical centre into one application, with access controlled by role, factory and production line.",
  },
  {
    category: "Product",
    q: "Which parts of the product are available today?",
    a: "Production planning, the line board and floor alerts, the monitoring room with camera AI, machine monitoring over MQTT, the floor map and Factory Brain, quality inspection, merchandising with sample tracking, document automation, commercial and LC documents, compliance and licenses, procurement, store and accounts, maintenance and gate security, the email inbox with AI reply drafts, approvals, Ask BunonBrain, agents, reports, role-based access control, worker profiles, attendance with shifts, leave and overtime, and the medical centre with emergencies, the clinic, medicines, checkups and referrals are available. Direct PLC and Modbus connectors are planned. Each product page shows its status.",
  },
  {
    category: "Getting started",
    q: "Do we need new hardware to start?",
    a: "No. You can start with the records you already keep: production output can be entered or imported from files, and order documents and inspection photos are uploaded. Machine, energy and RFID readings can be added later through the ingest API.",
  },
  {
    category: "Getting started",
    q: "Can we try it without connecting our factory?",
    a: "Yes. BunonBrain includes a simulator that produces a realistic stream of line and machine readings, so the system can be evaluated before any data or hardware is connected. Request a demo and we'll walk you through it.",
  },
  {
    category: "AI",
    q: "Does BunonBrain make decisions on its own?",
    a: "No. Agents and vision models produce recommendations. Anything that changes a plan or an assignment goes to the approval queue, where an authorised person approves or rejects it, and the decision is written to an append-only audit log.",
  },
  {
    category: "AI",
    q: "Which AI providers does it use?",
    a: "An administrator chooses the provider for Ask and agents: OpenAI, Anthropic or Google Gemini. API keys are stored encrypted in the database. Without a key, Ask and agents run in a clearly labelled demo mode, and quality inspections are stored for manual review with nothing predicted.",
  },
  {
    category: "Data & security",
    q: "Who can see our data?",
    a: "Every account has one or more of 23 roles, one for each desk of a garment plant and its medical centre, and is scoped to factories and, for supervisors, production lines. Each factory's data is kept apart. The API checks the required permission on every request, so people only see and change what their role allows.",
  },
  {
    category: "Product",
    q: "Does BunonBrain send email on our behalf?",
    a: "No. It reads the factory's mailboxes over IMAP without changing them, turns attachments into draft documents, and drafts replies with AI. A person edits the draft and sends it from their own mail. Mailbox passwords are stored encrypted.",
  },
  {
    category: "Product",
    q: "Can it catch LC discrepancies before the bank does?",
    a: "Yes. Invoices, shipments, back-to-back LCs, bills of exchange and bank submissions are checked against the export LC, as changed by any accepted amendment: value with tolerance, currency, buyer, latest shipment date, expiry, partial shipment and the presentation period. Problems are shown before the documents are submitted.",
  },
  {
    category: "Getting started",
    q: "Is it only for large factories?",
    a: "No. A factory can start with one or two departments, for example commercial and merchandising, and add the rest later. Multi-factory groups keep each factory's data apart and see all of them from one account.",
  },
  {
    category: "Data & security",
    q: "Who can see workers' medical records?",
    a: "Only the medical team. Clinical records open to the medical roles: Doctor, Nurse and Medical Admin; Super Admins and Factory Admins don't get that access unless they are given a medical role. HR and supervisors can report an emergency but never read a diagnosis. Every opening of a record is written to an append-only access log, and management sees anonymised counts in which groups smaller than three people are not shown.",
  },
  {
    category: "AI",
    q: "Does the AI diagnose or prescribe?",
    a: "No. In the medical centre AI only helps with paperwork: it drafts a visit summary for the clinician to edit, and health awareness content in Bangla or English. It never diagnoses, prescribes or decides whether someone is fit for work, and nothing it drafts is saved until a person saves it.",
  },
  {
    category: "Data & security",
    q: "How is sign-in protected?",
    a: "Passwords are stored as salted hashes. Signing in issues a short-lived access token held in memory and an HttpOnly refresh cookie. Sign-in attempts are rate-limited, and deactivating a user ends their sessions immediately.",
  },
  {
    category: "Data & security",
    q: "Where is our data stored?",
    a: "Application data is stored in a PostgreSQL database chosen when BunonBrain is deployed. Uploaded inspection images and order documents are stored in the file storage configured for the deployment. Hosting location and arrangements are agreed for each customer.",
  },
];
