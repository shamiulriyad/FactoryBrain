// The app's navigation, in one place. The sidebar, the mobile drawer, the
// top bar title, the Ctrl/Cmd K palette and the app layout's page gate all
// render from this data, so a page's required permissions are declared once.
// Hiding an item is a convenience: the API enforces every permission on
// every request.

import {
  MonitorDot,
  BarChart3,
  Bell,
  BookOpenText,
  Bot,
  Box,
  ClipboardCheck,
  Factory,
  Gauge,
  HelpCircle,
  Layers,
  LayoutGrid,
  Lightbulb,
  MessageSquareText,
  Network,
  PlugZap,
  ScanLine,
  ScrollText,
  Settings,
  ShieldCheck,
  Truck,
  UsersRound,
} from "lucide-react";
import type { LucideIcon } from "lucide-react";
import { FileStack, Target, KeyRound, ShieldHalf, UserCircle2, UserCog, Building2, IdCard, Inbox, Globe, ArrowRightLeft, CalendarCheck, Cctv, ChartNoAxesCombined, Mail } from "lucide-react";
import { Stethoscope, HeartPulse, Siren, Pill, Ambulance, CalendarClock, ClipboardList, Megaphone, HardHat, MessageSquareWarning, FileHeart, Settings2, Activity, Contact, Syringe } from "lucide-react";
import { FileSpreadsheet } from "lucide-react";
import { P } from "@/lib/access";
import { EXCEL_AI_ENABLED } from "@/lib/excelAi";

/** Which live count a badge shows. */
export type BadgeSource = "alerts" | "approvals";

export interface NavItem {
  id: string;
  /** i18n key for the label. */
  labelKey: string;
  /** Literal label (records from the API, e.g. a production floor); wins over labelKey. */
  label?: string;
  href: string;
  icon?: LucideIcon;
  /** Production floors show their floor code in a round "lift button" instead of an icon. */
  floorCode?: string;
  floorId?: string;
  badge?: BadgeSource;
  /**
   * Permissions that open the page (any one is enough). Empty = every
   * signed-in user. Items the user can't open are hidden, and the app
   * layout shows Access denied if the URL is opened directly.
   */
  perms: string[];
  /** Browser-only demo dataset; no API behind it. */
  demo?: boolean;
  /** Hidden from interactive-demo visitors (a shared demo identity has no account to manage). */
  hideInDemo?: boolean;
  /** Extra words for the command palette. */
  keywords?: string;
}

export interface NavGroup {
  id: string;
  /** i18n key for the group label. */
  labelKey: string;
  items: NavItem[];
}

export const NAV_GROUPS: NavGroup[] = [
  {
    id: "monitor",
    labelKey: "sidebar.monitor",
    items: [
      { id: "overview", labelKey: "nav.overview", href: "/app", icon: LayoutGrid, perms: [P.ProductionView, P.MonitoringView, P.ReportsView, P.PlanningView, P.AttendanceView, P.DevicesView, P.UsersView, P.WorkersView, P.DocumentsView, P.DocumentsMonitor, P.InventoryView, P.MerchandisingView, P.QcView], keywords: "home dashboard my work today summary" },
      { id: "floor-board", labelKey: "nav.floorBoard", href: "/app/overview", icon: Gauge, perms: [P.ProductionView, P.MonitoringView, P.ReportsView], keywords: "dashboard line board brief decisions floor sensors" },
      { id: "monitoring", labelKey: "nav.monitoring", href: "/app/monitoring", icon: MonitorDot, perms: [P.MonitoringView, P.DevicesView], keywords: "monitoring room control room central live realtime real-time signalr events timeline alerts acknowledge escalate resolve dismiss camera grid cctv feed track zone simulator simulated" },
      { id: "floor-map", labelKey: "nav.floorMap", href: "/app/floor-map", icon: Layers, perms: [P.MonitoringView, P.ProductionView], keywords: "building floors map live" },
      { id: "alerts", labelKey: "nav.alerts", href: "/app/activity", icon: Bell, badge: "alerts", perms: [P.MonitoringView, P.ProductionView], keywords: "alerts whatsapp floor notifications activity" },
    ],
  },
  {
    id: "plan",
    labelKey: "sidebar.plan",
    items: [
      { id: "orders", labelKey: "nav.orders", href: "/app/merchandising", icon: Truck, perms: [P.MerchandisingView], keywords: "merchandising buyer order po purchase order shipment tech pack milestones deadlines" },
      { id: "planning", labelKey: "nav.planning", href: "/app/planning", icon: Target, perms: [P.PlanningView], keywords: "planning production plan order orders style styles allocation allocate line target targets daily plan publish capacity monitoring delay exception behind plan actual delivery deadline report" },
      { id: "documents", labelKey: "nav.documents", href: "/app/documents", icon: FileStack, perms: [P.DocumentsView, P.DocumentsMonitor], keywords: "documents documentation paperwork report reports form forms approval approve reject submit review grn requisition issue note invoice packing list shipment aql capa inspection attendance overtime leave payroll bom costing po purchase order compliance audit safety training maintenance device log upload ocr extract archive version" },
      { id: "inbox", labelKey: "nav.inbox", href: "/app/inbox", icon: Mail, perms: [P.InboxView, P.InboxManage], keywords: "email mail inbox imap buyer supplier bank attachment po pi lc bill message" },
      { id: "inventory", labelKey: "nav.inventory", href: "/app/inventory", icon: Box, perms: [P.InventoryView], keywords: "store stock fabric accessories trims warehouse inventory balance ledger grn issue reorder" },
      { id: "analytics", labelKey: "nav.analytics", href: "/app/analytics", icon: ChartNoAxesCombined, perms: [P.ProductionView, P.MonitoringView, P.DevicesView, P.AttendanceView, P.OvertimeView, P.WorkersView, P.ReportsView], keywords: "analytics kpi dashboard overview production output trend line shift machine uptime downtime attendance workforce overtime ai activity insights bottleneck coverage" },
      // Behind NEXT_PUBLIC_EXCEL_AI_ENABLED (and EXCEL_AI_ENABLED on the API).
      ...(EXCEL_AI_ENABLED ? [{ id: "excel-ai", labelKey: "nav.excelAi", href: "/app/excel-ai", icon: FileSpreadsheet, perms: [P.ExcelAiView], keywords: "excel xlsx csv sheet spreadsheet upload analyse analysis allocate allocation capacity reconcile simulate what-if scenario chart pivot export ai assistant agent chat" } satisfies NavItem] : []),
      { id: "reports", labelKey: "nav.reports", href: "/app/analytics/reports", icon: BarChart3, perms: [P.ProductionView, P.MonitoringView, P.DevicesView, P.AttendanceView, P.OvertimeView, P.WorkersView, P.ReportsView], keywords: "report export summary csv pdf daily weekly monthly" },
    ],
  },
  {
    // Pages that predate the floor-based layout; kept reachable here.
    id: "tools",
    labelKey: "sidebar.tools",
    items: [
      { id: "approvals", labelKey: "nav.approvals", href: "/app/approvals", icon: ShieldCheck, badge: "approvals", perms: [P.ApprovalsView], keywords: "approve reject decisions queue" },
      { id: "production", labelKey: "nav.production", href: "/app/production", icon: Factory, perms: [P.ProductionView], keywords: "production planning plan output efficiency wip bottleneck line balancing smv sam target delay shift" },
      { id: "qc", labelKey: "nav.qc", href: "/app/qc", icon: ClipboardCheck, perms: [P.QcView], keywords: "quality defects rework inspections history dhu taxonomy" },
      { id: "vision", labelKey: "nav.vision", href: "/app/vision", icon: ScanLine, perms: [P.QcView], keywords: "camera photo defect image inspect upload vision" },
      { id: "sensors", labelKey: "nav.sensors", href: "/app/sensors", icon: Gauge, perms: [P.DevicesView, P.MonitoringView], keywords: "telemetry energy rfid readings machines" },
      { id: "cameras-devices", labelKey: "nav.camerasDevices", href: "/app/cameras-devices", icon: Cctv, perms: [P.CamerasView, P.DevicesView, P.DevicesSimulate], keywords: "camera cameras cctv ip rtsp webcam recorded video zone zones polygon reference frame coverage device devices iot rfid reader sensor counter esp32 gateway heartbeat health online offline simulator" },
      { id: "attendance", labelKey: "nav.attendance", href: "/app/attendance", icon: CalendarCheck, perms: [P.AttendanceView, P.AttendanceManage, P.ShiftsManage, P.ShiftsAssign, P.OvertimeView, P.OvertimeApprove], keywords: "attendance shift shifts check-in check-out punch rfid card simulator break lunch tea overtime ot late absent present correction roster schedule report" },
      { id: "assignments", labelKey: "nav.assignments", href: "/app/assignments", icon: ArrowRightLeft, perms: [P.WorkersView], keywords: "assignment assign workstation table transfer occupancy capacity line layout machine t-025" },
      { id: "workers", labelKey: "nav.workers", href: "/app/workers", icon: IdCard, perms: [P.WorkersView], keywords: "workers worker directory register employee staff id w-001 import csv export status hr profile" },
      { id: "workforce", labelKey: "nav.workforce", href: "/app/workforce", icon: UsersRound, perms: [P.WorkersView, P.AttendanceView, P.OvertimeView], keywords: "workers hr headcount attendance leave overtime performance" },
      { id: "ask", labelKey: "nav.ask", href: "/app/ask", icon: MessageSquareText, perms: [P.KnowledgeView], keywords: "question rag assistant search manuals" },
      { id: "knowledge", labelKey: "nav.knowledge", href: "/app/knowledge", icon: BookOpenText, perms: [P.KnowledgeView], keywords: "documents rag ingest reindex embeddings manuals" },
      { id: "agents", labelKey: "nav.agents", href: "/app/agents", icon: Bot, perms: [P.KnowledgeView], keywords: "run agent roster" },
      { id: "audit", labelKey: "nav.audit", href: "/app/audit", icon: ScrollText, perms: [P.AuditView], keywords: "log history trail" },
      { id: "insights", labelKey: "nav.insights", href: "/app/insights", icon: Lightbulb, perms: [P.KnowledgeView], keywords: "insights findings agents qc recommendations" },
      { id: "brain", labelKey: "nav.brain", href: "/app/brain", icon: Network, perms: [P.KnowledgeView], keywords: "graph knowledge floors lines machines orders buyers risks" },
      { id: "integrations", labelKey: "nav.integrations", href: "/app/integrations", icon: PlugZap, perms: [P.DevicesView, P.KnowledgeView], keywords: "integrations data sources sensors rfid counters gateways cameras imports" },
    ],
  },
  {
    // Medical & worker healthcare. Each item's perms mirror the API gate of the
    // page's main list; clinical pages need health-private permissions, which
    // administrators do not hold.
    id: "medical",
    labelKey: "sidebar.medical",
    items: [
      { id: "med-dashboard", labelKey: "nav.medDashboard", href: "/app/medical", icon: Stethoscope, perms: [P.MedicalView], keywords: "medical centre clinic health doctor nurse dashboard" },
      { id: "med-emergencies", labelKey: "nav.medEmergencies", href: "/app/medical/emergencies", icon: Siren, perms: [P.MedicalEmergencyReport, P.MedicalEmergencyRespond], keywords: "medical emergency injury fainting burn first aid ambulance accident alert" },
      { id: "med-visits", labelKey: "nav.medVisits", href: "/app/medical/visits", icon: Activity, perms: [P.MedicalRecordsView], keywords: "medical visit consultation walk-in triage vitals assessment diagnosis treatment" },
      { id: "med-appointments", labelKey: "nav.medAppointments", href: "/app/medical/appointments", icon: CalendarClock, perms: [P.MedicalAppointmentsManage, P.MedicalRecordsView], keywords: "medical appointment schedule follow-up follow up reminder check-in" },
      { id: "med-workers", labelKey: "nav.medWorkers", href: "/app/medical/workers", icon: Contact, perms: [P.MedicalRecordsView], keywords: "medical profile health record allergy blood group chronic consent history" },
      { id: "med-prescriptions", labelKey: "nav.medPrescriptions", href: "/app/medical/prescriptions", icon: ClipboardList, perms: [P.MedicalRecordsView, P.MedicalPharmacyDispense], keywords: "prescription medicine dose prescribe finalise print" },
      { id: "med-pharmacy", labelKey: "nav.medPharmacy", href: "/app/medical/pharmacy", icon: Pill, perms: [P.MedicalPharmacyView, P.MedicalPharmacyDispense], keywords: "pharmacy medicine store stock batch expiry dispense receive low stock" },
      { id: "med-checkups", labelKey: "nav.medCheckups", href: "/app/medical/checkups", icon: Syringe, perms: [P.MedicalCheckupsManage, P.MedicalRecordsView], keywords: "health checkup campaign screening bp eye anaemia bmi" },
      { id: "med-referrals", labelKey: "nav.medReferrals", href: "/app/medical/referrals", icon: Ambulance, perms: [P.MedicalReferralsManage, P.MedicalRecordsView], keywords: "hospital referral transfer ambulance escort" },
      { id: "med-documents", labelKey: "nav.medDocuments", href: "/app/medical/documents", icon: FileHeart, perms: [P.MedicalRecordsView, P.MedicalPharmacyDispense, P.MedicalEmergencyRespond, P.MedicalOccupationalManage, P.MedicalReferralsManage, P.MedicalAwarenessManage, P.MedicalDocumentsApprove], keywords: "medical documents register report form pdf approve first aid register" },
      { id: "med-occupational", labelKey: "nav.medOccupational", href: "/app/medical/occupational", icon: HardHat, perms: [P.MedicalOccupationalManage, P.MedicalReportsAggregate], keywords: "occupational health injury accident heat chemical noise dust strain corrective action safety" },
      { id: "med-awareness", labelKey: "nav.medAwareness", href: "/app/medical/awareness", icon: Megaphone, perms: [P.MedicalAwarenessManage], keywords: "health awareness education bangla session hygiene nutrition heat stress" },
      { id: "med-complaints", labelKey: "nav.medComplaints", href: "/app/medical/complaints", icon: MessageSquareWarning, perms: [P.MedicalComplaintsManage], keywords: "healthcare complaint welfare assistance feedback anonymous" },
      { id: "med-reports", labelKey: "nav.medReports", href: "/app/medical/reports", icon: HeartPulse, perms: [P.MedicalReportsAggregate], keywords: "medical report statistics anonymised monthly weekly" },
      { id: "med-settings", labelKey: "nav.medSettings", href: "/app/medical/settings", icon: Settings2, perms: [P.MedicalView], keywords: "medical settings clinic hours emergency fallback access log audit" },
    ],
  },
];

/** Users, roles, factories: shown to administrators. */
export const ADMIN_GROUP: NavGroup = {
  id: "admin",
  labelKey: "sidebar.admin",
  items: [
    { id: "admin-users", labelKey: "nav.users", href: "/app/admin/users", icon: UserCog, perms: [P.UsersView], keywords: "users accounts people create deactivate reset password roles" },
    { id: "admin-roles", labelKey: "nav.roles", href: "/app/admin/roles", icon: ShieldHalf, perms: [P.RolesView], keywords: "roles rbac access" },
    { id: "admin-permissions", labelKey: "nav.permissions", href: "/app/admin/permissions", icon: KeyRound, perms: [P.RolesView], keywords: "permissions matrix rbac" },
    { id: "admin-factories", labelKey: "nav.factories", href: "/app/admin/factories", icon: Building2, perms: [P.FactoriesManage, P.LinesManage, P.DepartmentsManage], keywords: "factory factories tenant lines departments floors" },
    { id: "admin-website", labelKey: "nav.website", href: "/app/admin/website", icon: Globe, perms: [P.PlatformSettingsManage], keywords: "website homepage hero photo image rotation public site" },
    { id: "admin-inquiries", labelKey: "nav.inquiries", href: "/app/admin/inquiries", icon: Inbox, perms: [P.InquiriesManage], keywords: "website inquiries demo requests contact support leads messages" },
  ],
};
NAV_GROUPS.push(ADMIN_GROUP);

/** Personal pages (also reachable from the account menu). */
export const PERSONAL_ITEMS: NavItem[] = [
  { id: "me", labelKey: "nav.me", href: "/app/me", icon: IdCard, perms: [P.SelfView], keywords: "my profile workstation shift worker" },
  { id: "me-health", labelKey: "nav.myHealth", href: "/app/me/health", icon: HeartPulse, perms: [P.SelfView], keywords: "my health medical appointment prescription complaint emergency awareness" },
  { id: "account", labelKey: "nav.account", href: "/app/account", icon: UserCircle2, perms: [], hideInDemo: true, keywords: "account profile password security my access" },
];

/** Pinned to the bottom of the sidebar, above the account button. */
export const FOOTER_ITEMS: NavItem[] = [
  { id: "settings", labelKey: "nav.settings", href: "/app/settings", icon: Settings, perms: [], keywords: "llm ai model api key users roles appearance" },
  { id: "help", labelKey: "nav.help", href: "/app/help", icon: HelpCircle, perms: [], keywords: "help tour support guide" },
];

/** Every navigable item, for the palette and page titles. */
export const ALL_NAV_ITEMS: NavItem[] = [...NAV_GROUPS.flatMap((g) => g.items), ...FOOTER_ITEMS, ...PERSONAL_ITEMS];

/**
 * What each role sees in the sidebar: only the pages it works in, in the order it
 * uses them. Everything else stays reachable from the dashboard's shortcuts and the
 * search (Ctrl K), and every page still checks its permission, so a shorter menu
 * never grants or hides access by itself. A person with several roles gets the
 * union of their roles' menus. Group ids are shared so two roles' groups merge.
 */
type RoleMenu = { id: string; labelKey: string; items: string[] }[];

const ROLE_MENUS: Record<string, RoleMenu> = {
  SuperAdmin: [
    { id: "home", labelKey: "sidebar.monitor", items: ["overview", "monitoring", "alerts", "floor-map"] },
    { id: "work", labelKey: "sidebar.plan", items: ["planning", "documents", "inbox", "analytics", "excel-ai", "reports", "approvals"] },
    { id: "people", labelKey: "sidebar.people", items: ["workforce"] },
    { id: "ai", labelKey: "sidebar.assistant", items: ["ask", "knowledge", "insights", "brain", "agents"] },
    { id: "admin", labelKey: "sidebar.admin", items: ["admin-users", "admin-roles", "admin-factories", "admin-website", "admin-inquiries"] },
    { id: "system", labelKey: "sidebar.system", items: ["audit", "integrations"] },
    { id: "medical", labelKey: "sidebar.medical", items: ["med-dashboard", "med-pharmacy", "med-reports", "med-settings"] },
  ],
  FactoryAdmin: [
    { id: "home", labelKey: "sidebar.monitor", items: ["overview", "monitoring", "alerts", "floor-map"] },
    { id: "work", labelKey: "sidebar.plan", items: ["planning", "documents", "inbox", "inventory", "analytics", "excel-ai", "reports", "approvals"] },
    { id: "people", labelKey: "sidebar.people", items: ["workforce", "workers", "attendance", "assignments"] },
    { id: "ai", labelKey: "sidebar.assistant", items: ["ask", "knowledge", "insights", "brain", "agents"] },
    { id: "admin", labelKey: "sidebar.admin", items: ["admin-users", "admin-roles", "admin-factories"] },
    { id: "system", labelKey: "sidebar.system", items: ["audit", "integrations"] },
    { id: "medical", labelKey: "sidebar.medical", items: ["med-dashboard", "med-emergencies", "med-pharmacy", "med-reports", "med-settings"] },
  ],
  FactoryManager: [
    { id: "home", labelKey: "sidebar.monitor", items: ["overview", "monitoring", "alerts", "floor-map"] },
    { id: "work", labelKey: "sidebar.plan", items: ["planning", "documents", "inbox", "orders", "approvals", "analytics", "excel-ai", "reports", "qc", "inventory"] },
    { id: "people", labelKey: "sidebar.people", items: ["workforce", "attendance", "assignments", "workers"] },
    { id: "ai", labelKey: "sidebar.assistant", items: ["ask", "insights", "brain"] },
    { id: "medical", labelKey: "sidebar.medical", items: ["med-dashboard", "med-emergencies", "med-occupational", "med-reports"] },
  ],
  ProductionSupervisor: [
    { id: "home", labelKey: "sidebar.monitor", items: ["overview", "alerts", "floor-board"] },
    { id: "work", labelKey: "sidebar.plan", items: ["planning", "documents", "qc", "excel-ai"] },
    { id: "people", labelKey: "sidebar.people", items: ["assignments", "attendance", "workers"] },
    { id: "ai", labelKey: "sidebar.assistant", items: ["ask"] },
    { id: "medical", labelKey: "sidebar.medical", items: ["med-emergencies"] },
  ],
  MonitoringOperator: [
    { id: "home", labelKey: "sidebar.monitor", items: ["overview", "monitoring", "alerts", "floor-map"] },
    { id: "work", labelKey: "sidebar.plan", items: ["planning", "documents", "analytics"] },
    { id: "system", labelKey: "sidebar.system", items: ["cameras-devices"] },
  ],
  HrOfficer: [
    { id: "home", labelKey: "sidebar.monitor", items: ["overview"] },
    { id: "people", labelKey: "sidebar.people", items: ["workforce", "workers", "attendance", "assignments"] },
    { id: "work", labelKey: "sidebar.plan", items: ["documents", "analytics", "excel-ai", "reports"] },
    { id: "medical", labelKey: "sidebar.medical", items: ["med-emergencies"] },
  ],
  DeviceAdmin: [
    { id: "home", labelKey: "sidebar.monitor", items: ["overview", "monitoring"] },
    { id: "system", labelKey: "sidebar.system", items: ["cameras-devices", "sensors", "integrations", "documents", "analytics"] },
  ],
  DocumentController: [
    { id: "home", labelKey: "sidebar.monitor", items: ["overview"] },
    { id: "work", labelKey: "sidebar.plan", items: ["documents", "inbox", "inventory", "reports"] },
  ],
  Merchandiser: [
    { id: "home", labelKey: "sidebar.monitor", items: ["overview"] },
    { id: "work", labelKey: "sidebar.plan", items: ["documents", "inbox", "orders", "planning", "inventory", "excel-ai"] },
  ],
  StoreOfficer: [
    { id: "home", labelKey: "sidebar.monitor", items: ["overview"] },
    { id: "work", labelKey: "sidebar.plan", items: ["documents", "inventory", "excel-ai"] },
  ],
  QcOfficer: [
    { id: "home", labelKey: "sidebar.monitor", items: ["overview"] },
    { id: "work", labelKey: "sidebar.plan", items: ["documents", "qc", "vision", "excel-ai"] },
  ],
  ComplianceOfficer: [
    { id: "home", labelKey: "sidebar.monitor", items: ["overview"] },
    { id: "work", labelKey: "sidebar.plan", items: ["documents"] },
    { id: "people", labelKey: "sidebar.people", items: ["workers"] },
    { id: "medical", labelKey: "sidebar.medical", items: ["med-dashboard", "med-occupational", "med-reports"] },
  ],
  CommercialOfficer: [
    { id: "home", labelKey: "sidebar.monitor", items: ["overview"] },
    { id: "work", labelKey: "sidebar.plan", items: ["documents", "inbox", "orders", "excel-ai"] },
  ],
  Worker: [
    { id: "mine", labelKey: "sidebar.mine", items: ["me", "me-health", "account"] },
  ],
  ManagementViewer: [
    { id: "home", labelKey: "sidebar.monitor", items: ["overview", "floor-board", "monitoring", "floor-map"] },
    { id: "work", labelKey: "sidebar.plan", items: ["planning", "production", "orders", "qc", "inventory", "documents", "inbox", "analytics", "excel-ai", "reports", "approvals"] },
    { id: "people", labelKey: "sidebar.people", items: ["workforce", "attendance", "workers"] },
    { id: "ai", labelKey: "sidebar.assistant", items: ["ask", "insights"] },
    { id: "medical", labelKey: "sidebar.medical", items: ["med-dashboard", "med-occupational", "med-reports"] },
  ],
  AccountsOfficer: [
    { id: "home", labelKey: "sidebar.monitor", items: ["overview"] },
    { id: "work", labelKey: "sidebar.plan", items: ["documents", "inbox", "inventory", "orders", "excel-ai", "reports"] },
    { id: "people", labelKey: "sidebar.people", items: ["workers"] },
  ],
  SecurityOfficer: [
    { id: "home", labelKey: "sidebar.monitor", items: ["overview"] },
    { id: "work", labelKey: "sidebar.plan", items: ["documents"] },
    { id: "medical", labelKey: "sidebar.medical", items: ["med-emergencies"] },
  ],
  MaintenanceOfficer: [
    { id: "home", labelKey: "sidebar.monitor", items: ["overview", "monitoring"] },
    { id: "work", labelKey: "sidebar.plan", items: ["documents", "inventory", "analytics", "excel-ai"] },
    { id: "system", labelKey: "sidebar.system", items: ["sensors"] },
  ],
  ProcurementOfficer: [
    { id: "home", labelKey: "sidebar.monitor", items: ["overview"] },
    { id: "work", labelKey: "sidebar.plan", items: ["documents", "inbox", "orders", "inventory", "planning", "excel-ai"] },
  ],
  PlanningOfficer: [
    { id: "home", labelKey: "sidebar.monitor", items: ["overview", "floor-board"] },
    { id: "work", labelKey: "sidebar.plan", items: ["planning", "production", "qc", "documents", "excel-ai", "reports"] },
    { id: "people", labelKey: "sidebar.people", items: ["attendance", "workers"] },
    { id: "ai", labelKey: "sidebar.assistant", items: ["ask"] },
  ],
  MedicalAdmin: [
    { id: "medical", labelKey: "sidebar.medical", items: ["med-dashboard", "med-emergencies", "med-visits", "med-appointments", "med-workers", "med-prescriptions", "med-pharmacy", "med-checkups", "med-referrals", "med-documents", "med-occupational", "med-awareness", "med-complaints", "med-reports", "med-settings"] },
  ],
  Doctor: [
    { id: "medical", labelKey: "sidebar.medical", items: ["med-dashboard", "med-emergencies", "med-visits", "med-appointments", "med-workers", "med-prescriptions", "med-checkups", "med-referrals", "med-documents", "med-occupational", "med-reports", "med-settings"] },
  ],
  MedicalOfficer: [
    { id: "medical", labelKey: "sidebar.medical", items: ["med-dashboard", "med-emergencies", "med-visits", "med-appointments", "med-workers", "med-prescriptions", "med-checkups", "med-referrals", "med-documents", "med-occupational", "med-awareness", "med-reports", "med-settings"] },
  ],
  Nurse: [
    { id: "medical", labelKey: "sidebar.medical", items: ["med-dashboard", "med-emergencies", "med-visits", "med-appointments", "med-workers", "med-prescriptions", "med-pharmacy", "med-checkups", "med-documents", "med-occupational", "med-awareness", "med-settings"] },
  ],
  MedicalStoreOfficer: [
    { id: "medical", labelKey: "sidebar.medical", items: ["med-dashboard", "med-pharmacy", "med-prescriptions", "med-documents", "med-emergencies", "med-settings"] },
  ],
  WelfareOfficer: [
    { id: "medical", labelKey: "sidebar.medical", items: ["med-dashboard", "med-complaints", "med-appointments", "med-awareness", "med-emergencies", "med-reports", "med-settings"] },
  ],
  HealthSafetyOfficer: [
    { id: "medical", labelKey: "sidebar.medical", items: ["med-dashboard", "med-occupational", "med-awareness", "med-documents", "med-emergencies", "med-reports", "med-settings"] },
  ],
  ExternalReferralCoordinator: [
    { id: "medical", labelKey: "sidebar.medical", items: ["med-dashboard", "med-referrals", "med-documents", "med-emergencies", "med-settings"] },
  ],
};

/**
 * The sidebar groups for a signed-in user: their roles' curated menus, limited to
 * pages their permissions open. A user whose roles have no curated menu (or none of
 * its pages) gets the full permitted list, so nobody ends up with an empty menu.
 */
export function menuFor(user: { roles?: string[]; permissions?: string[] } | null | undefined, allowed: (item: NavItem) => boolean): NavGroup[] {
  const byId = new Map(ALL_NAV_ITEMS.map((i) => [i.id, i]));
  const groups = new Map<string, NavGroup>();
  const seen = new Set<string>();
  for (const role of user?.roles ?? []) {
    for (const g of ROLE_MENUS[role] ?? []) {
      for (const id of g.items) {
        const item = byId.get(id);
        if (!item || seen.has(id) || !allowed(item)) continue;
        seen.add(id);
        const group = groups.get(g.id) ?? { id: g.id, labelKey: g.labelKey, items: [] };
        group.items.push(item);
        groups.set(g.id, group);
      }
    }
  }
  // Groups keep the order of the highest-ranked role that has them.
  const curated = [...groups.values()];
  if (curated.length > 0) return curated;
  return NAV_GROUPS.map((g) => ({ ...g, items: g.items.filter(allowed) })).filter((g) => g.items.length > 0);
}


/** Stable test id per item, matching the e2e suite (`nav-<path after /app/>`). */
export function navTestId(item: NavItem): string {
  return `nav-${item.href.replace(/^\/app\/?/, "").replace(/\//g, "-") || "overview"}`;
}

export function isActivePath(pathname: string | null, href: string): boolean {
  if (!pathname) return false;
  if (href === "/app") return pathname === "/app";
  return pathname === href || pathname.startsWith(href + "/");
}

/** The nav item for the current path (longest match), for page titles. */
export function currentNavItem(pathname: string | null): NavItem | null {
  let best: NavItem | null = null;
  for (const it of ALL_NAV_ITEMS) {
    if (isActivePath(pathname, it.href) && (!best || it.href.length > best.href.length)) best = it;
  }
  return best;
}

/* ------------------------------------------------------------------ */
/* Factory switcher (stub until the API exposes the user's factories)  */
/* ------------------------------------------------------------------ */

export interface FactoryOption {
  id: string;
  code: string;
  name: string;
  /** e.g. "5 floors · Shift A" */
  detail: string;
}

/**
 * The factory's production floors as a nav group (from the live floor
 * status), shown right after the group that holds the floor map.
 */
export function withFloors(menu: NavGroup[], floors: { id: string; code: string; name: string }[]): NavGroup[] {
  const at = menu.findIndex((g) => g.items.some((i) => i.id === "floor-map"));
  if (at < 0 || floors.length === 0) return menu;
  const group: NavGroup = {
    id: "floors",
    labelKey: "sidebar.floors",
    items: floors.map((f) => ({
      id: `floor-${f.id}`,
      labelKey: "sidebar.floors",
      label: f.name,
      href: `/app/floors/${f.id}`,
      floorCode: f.code,
      floorId: f.id,
      perms: [P.ProductionView, P.MonitoringView],
      keywords: `floor ${f.code} ${f.name}`,
    })),
  };
  return [...menu.slice(0, at + 1), group, ...menu.slice(at + 1)];
}
