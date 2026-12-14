// Permission codes and role ids, mirroring the API's AccessCatalog
// (BunonBrain.Application/Access/AccessCatalog.cs). Used only to decide
// what the UI shows; the API decides what is allowed. The full role →
// permission matrix is fetched from GET /api/roles and /api/permissions.

export const P = {
  FactoriesView: "factories.view",
  FactoriesManage: "factories.manage",
  PlatformSettingsManage: "platform.settings.manage",
  KnowledgeManage: "knowledge.manage",
  InquiriesManage: "inquiries.manage",
  UsersView: "users.view",
  UsersCreate: "users.create",
  UsersUpdate: "users.update",
  UsersDeactivate: "users.deactivate",
  UsersResetPassword: "users.reset_password",
  RolesView: "roles.view",
  RolesAssign: "roles.assign",
  AuditView: "audit.view",
  LinesView: "lines.view",
  LinesManage: "lines.manage",
  DepartmentsManage: "departments.manage",
  SettingsManage: "settings.manage",
  WorkersView: "workers.view",
  WorkersDetailsView: "workers.details.view",
  WorkersManage: "workers.manage",
  WorkersAssign: "workers.assign",
  AttendanceView: "attendance.view",
  AttendanceRecord: "attendance.record",
  AttendanceManage: "attendance.manage",
  AttendanceApprove: "attendance.approve",
  ShiftsManage: "shifts.manage",
  ShiftsAssign: "shifts.assign",
  OvertimeView: "overtime.view",
  OvertimeManage: "overtime.manage",
  OvertimeApprove: "overtime.approve",
  MonitoringView: "monitoring.view",
  MonitoringAlertsReview: "monitoring.alerts.review",
  MonitoringAlertsEscalate: "monitoring.alerts.escalate",
  MonitoringAlertsDismiss: "monitoring.alerts.dismiss",
  MonitoringEventsReview: "monitoring.events.review",
  MonitoringEventsIngest: "monitoring.events.ingest",
  MonitoringSimulate: "monitoring.simulate",
  ProductionView: "production.view",
  ProductionManage: "production.manage",
  ProductionSetup: "production.setup",
  ProductionAlertsReview: "production.alerts.review",
  QcView: "qc.view",
  QcManage: "qc.manage",
  MerchandisingView: "merchandising.view",
  MerchandisingManage: "merchandising.manage",
  ApprovalsView: "approvals.view",
  ApprovalsDecide: "approvals.decide",
  ApprovalsDecideHigh: "approvals.decide_high",
  PlanningView: "planning.view",
  PlanningOrdersManage: "planning.orders.manage",
  PlanningStylesManage: "planning.styles.manage",
  PlanningAllocationsManage: "planning.allocations.manage",
  PlanningTargetsManage: "planning.targets.manage",
  PlanningPlansManage: "planning.plans.manage",
  PlanningPlansApprove: "planning.plans.approve",
  PlanningPlansPublish: "planning.plans.publish",
  PlanningExceptionsReview: "planning.exceptions.review",
  PlanningSetup: "planning.setup",
  PlanningReportsExport: "planning.reports.export",
  DevicesView: "devices.view",
  DevicesManage: "devices.manage",
  DevicesLogsView: "devices.logs.view",
  DevicesSimulate: "devices.simulate",
  CamerasView: "cameras.view",
  CamerasManage: "cameras.manage",
  DocumentsView: "documents.view",
  DocumentsCreate: "documents.create",
  DocumentsReview: "documents.review",
  DocumentsApprove: "documents.approve",
  DocumentsApproveHigh: "documents.approve_high",
  DocumentsControl: "documents.control",
  DocumentsMonitor: "documents.monitor",
  InventoryView: "inventory.view",
  InventoryManage: "inventory.manage",
  ReportsView: "reports.view",
  KnowledgeView: "knowledge.view",
  AgentsRun: "agents.run",
  ExcelAiView: "excel_ai.view",
  ExcelAiQueryInternal: "excel_ai.query_internal",
  ExcelAiUploadExternal: "excel_ai.upload_external",
  ExcelAiRunAnalysis: "excel_ai.run_analysis",
  ExcelAiSimulate: "excel_ai.simulate",
  ExcelAiExport: "excel_ai.export",
  ExcelAiApplyDraft: "excel_ai.apply_draft",
  ExcelAiScheduleReport: "excel_ai.schedule_report",
  ExcelAiViewAllSessions: "excel_ai.view_all_sessions",
  ExcelAiManageSettings: "excel_ai.manage_settings",
  SelfView: "self.view",
  NotificationsView: "notifications.view",
  InboxView: "inbox.view",
  InboxManage: "inbox.manage",
  MedicalView: "medical.view",
  MedicalReportsAggregate: "medical.reports.view",
  MedicalEmergencyReport: "medical.emergency.report",
  MedicalPharmacyView: "medical.pharmacy.view",
  MedicalPharmacyManage: "medical.pharmacy.manage",
  MedicalAwarenessManage: "medical.awareness.manage",
  MedicalSettingsManage: "medical.settings.manage",
  MedicalRecordsView: "medical.records.view",
  MedicalRecordsManage: "medical.records.manage",
  MedicalClinicalDecide: "medical.clinical.decide",
  MedicalPrescribe: "medical.prescribe",
  MedicalAppointmentsManage: "medical.appointments.manage",
  MedicalEmergencyRespond: "medical.emergency.respond",
  MedicalPharmacyDispense: "medical.pharmacy.dispense",
  MedicalCheckupsManage: "medical.checkups.manage",
  MedicalReferralsManage: "medical.referrals.manage",
  MedicalDocumentsApprove: "medical.documents.approve",
  MedicalOccupationalManage: "medical.occupational.manage",
  MedicalComplaintsManage: "medical.complaints.manage",
  MedicalAuditView: "medical.audit.view"
} as const;

export type Permission = (typeof P)[keyof typeof P];

export const ROLE_IDS = [
  "SuperAdmin",
  "FactoryAdmin",
  "FactoryManager",
  "ProductionSupervisor",
  "MonitoringOperator",
  "HrOfficer",
  "DeviceAdmin",
  "Worker",
  "DocumentController",
  "Merchandiser",
  "StoreOfficer",
  "QcOfficer",
  "ComplianceOfficer",
  "CommercialOfficer",
  "ManagementViewer",
  "PlanningOfficer",
  "ProcurementOfficer",
  "AccountsOfficer",
  "MaintenanceOfficer",
  "SecurityOfficer",
  "MedicalAdmin",
  "Doctor",
  "Nurse",
  "MedicalOfficer",
  "MedicalStoreOfficer",
  "WelfareOfficer",
  "HealthSafetyOfficer",
  "ExternalReferralCoordinator"
] as const;

export type RoleId = (typeof ROLE_IDS)[number];

export const ROLE_LABEL: Record<RoleId, string> = {
  SuperAdmin: "Super Admin",
  FactoryAdmin: "Factory Admin",
  FactoryManager: "Factory Manager",
  ProductionSupervisor: "Production Supervisor",
  MonitoringOperator: "Monitoring Operator",
  HrOfficer: "HR / Attendance Officer",
  DeviceAdmin: "IT / Device Administrator",
  Worker: "Worker",
  DocumentController: "Document Controller",
  Merchandiser: "Merchandiser",
  StoreOfficer: "Store / Inventory Officer",
  QcOfficer: "QC / QA Officer",
  ComplianceOfficer: "Compliance Officer",
  CommercialOfficer: "Commercial / Shipping Officer",
  ManagementViewer: "Management Viewer",
  PlanningOfficer: "IE / Planning Officer",
  ProcurementOfficer: "Procurement / Purchase Officer",
  AccountsOfficer: "Accounts / Finance Officer",
  MaintenanceOfficer: "Maintenance Officer",
  SecurityOfficer: "Security / Gate Officer",
  MedicalAdmin: "Medical Admin",
  Doctor: "Doctor",
  Nurse: "Nurse",
  MedicalOfficer: "Medical Officer",
  MedicalStoreOfficer: "Medical Store Officer",
  WelfareOfficer: "Welfare Officer",
  HealthSafetyOfficer: "Health & Safety Officer",
  ExternalReferralCoordinator: "External Referral Coordinator"
};

export function roleLabel(id: string): string {
  return (ROLE_LABEL as Record<string, string>)[id] ?? id;
}

export const SCOPE_LABEL: Record<string, string> = {
  Platform: "All factories",
  Factory: "Assigned factories",
  Line: "Assigned lines",
  Self: "Own records"
};

// ─── API contracts (GET/PUT /api/users, /api/roles, /api/permissions, /api/factories, /api/workers) ───

export type PagedResult<T> = { items: T[]; page: number; pageSize: number; total: number };

export type LineRef = { id: string; name: string; factoryId: string | null };
export type FactoryRef = { id: string; code: string; name: string };
/** A worker: id, permanent Worker ID (e.g. W-001) and name. */
export type WorkerRef = { id: string; workerCode: string; fullName: string };

export type UserSummary = {
  id: string;
  email: string;
  fullName?: string | null;
  isActive: boolean;
  mustChangePassword: boolean;
  roles: string[];
  factories: FactoryRef[];
  lineCount: number;
  createdAt: string;
  lastLoginAt?: string | null;
  canManage: boolean;
};

export type UserCapabilities = {
  edit: boolean;
  changeStatus: boolean;
  assignRoles: boolean;
  changeScope: boolean;
  resetPassword: boolean;
  grantableRoles: string[];
};

export type UserDetail = {
  id: string;
  email: string;
  fullName?: string | null;
  phone?: string | null;
  isActive: boolean;
  mustChangePassword: boolean;
  roles: string[];
  permissions: string[];
  scope: string;
  factories: FactoryRef[];
  lines: LineRef[];
  worker?: WorkerRef | null;
  createdAt: string;
  updatedAt?: string | null;
  lastLoginAt?: string | null;
  deactivatedAt?: string | null;
  can: UserCapabilities;
};

export type RoleDto = {
  id: string;
  name: string;
  description: string;
  scope: string;
  rank: number;
  isSystem: boolean;
  managedBy: string[];
  permissions: string[];
  userCount: number;
  canGrant: boolean;
};

export type PermissionDto = {
  code: string;
  module: string;
  name: string;
  description: string;
  platformOnly: boolean;
  reserved: boolean;
  roles: string[];
};

export type PermissionModule = { module: string; permissions: PermissionDto[] };

export type FactoryDto = {
  id: string;
  code: string;
  name: string;
  location?: string | null;
  isActive: boolean;
  userCount: number;
  lineCount: number;
  createdAt: string;
  updatedAt: string;
};

export type FactoryLine = { id: string; name: string; workstations: number; isActive: boolean; factoryId: string | null };

export type AccountProfile = {
  id: string;
  email: string;
  fullName?: string | null;
  phone?: string | null;
  roles: string[];
  permissions: string[];
  scope: string;
  factories: FactoryRef[];
  lines: LineRef[];
  worker?: WorkerRef | null;
  mustChangePassword: boolean;
  createdAt: string;
  lastLoginAt?: string | null;
};
