// Medical & worker healthcare: types mirroring /api/medical (camelCase JSON),
// labels and the API calls. The API omits null fields, so every nullable
// field is optional here. Clinical fields only arrive for callers holding a
// clinical permission; the browser never decides access itself.

import { apiJson, errorFromResponse, ApiError } from "@/lib/api";
import { apiFetch } from "@/lib/auth";

type N<T> = T | null | undefined;

// ── Shared ────────────────────────────────────────────────────────────────

export type MedWorker = { id: string; workerCode: string; fullName: string; department?: N<string>; lineId?: N<string>; designation?: N<string>; gender?: N<string>; age?: N<number> };
export type MedPage<T> = { items: T[]; page: number; pageSize: number; total: number };
export type MedOrg = { factoryId: string; departments: { id: string; name: string }[]; lines: { id: string; name: string }[] };
export type MedStaff = { userId: string; email: string; fullName?: N<string>; roles: string[] };

// ── Profiles ──────────────────────────────────────────────────────────────

export type MedProfileListItem = { worker: MedWorker; bloodGroup?: N<string>; hasAllergies: boolean; hasChronicConditions: boolean; lastVisitAt?: N<string>; visits: number };
export type MedConsent = { id: string; kind: string; granted: boolean; note?: N<string>; recordedAt: string; recordedByEmail: string; withdrawnAt?: N<string>; withdrawnByEmail?: N<string> };
export type MedProfile = {
  bloodGroup?: N<string>; allergies?: N<string>; chronicConditions?: N<string>; currentMedications?: N<string>; pastHistory?: N<string>; disabilities?: N<string>; notes?: N<string>;
  updatedAt?: N<string>; updatedByEmail?: N<string>; version: number;
};
export type MedProfileDetail = {
  worker: MedWorker; factoryId: string; emergencyContact: { name?: N<string>; phone?: N<string>; relation?: N<string> }; profile: MedProfile; consents: MedConsent[];
  visits: MedVisitListItem[]; prescriptions: MedPrescriptionListItem[]; referrals: MedReferralListItem[]; followUps: MedFollowUp[]; checkups: MedCheckupRecord[];
  documents: MedDocumentListItem[]; appointments: MedAppointment[];
};

// ── Visits ────────────────────────────────────────────────────────────────

export type MedVisitListItem = {
  id: string; reference: string; factoryId: string; worker: MedWorker; visitType: string; status: string; arrivedAt: string;
  chiefComplaint?: N<string>; triage?: N<string>; outcome?: N<string>; clinicianEmail?: N<string>; completedAt?: N<string>;
};
export type MedAssessment = {
  id: string; temperatureC?: N<number>; pulseBpm?: N<number>; systolicBp?: N<number>; diastolicBp?: N<number>; respiratoryRate?: N<number>; spO2?: N<number>;
  weightKg?: N<number>; heightCm?: N<number>; painScore?: N<number>; triage: string; notes?: N<string>; recordedAt: string; recordedByEmail: string;
};
export type MedVisitDetail = {
  id: string; reference: string; factoryId: string; worker: MedWorker; visitType: string; status: string; arrivedAt: string;
  chiefComplaint: string; clinicalNotes?: N<string>; diagnosis?: N<string>; treatmentPlan?: N<string>; outcome?: N<string>;
  registeredByEmail: string; clinicianEmail?: N<string>; consultationStartedAt?: N<string>; completedAt?: N<string>; cancelReason?: N<string>;
  appointmentId?: N<string>; emergencyId?: N<string>; emergencyReference?: N<string>; followUpId?: N<string>;
  allergies?: N<string>; chronicConditions?: N<string>; currentMedications?: N<string>;
  assessments: MedAssessment[]; prescriptions: MedPrescriptionListItem[]; referrals: MedReferralListItem[]; followUps: MedFollowUp[]; documents: MedDocumentListItem[];
  version: number; can: { assess: boolean; consult: boolean; complete: boolean; cancel: boolean; prescribe: boolean; draftPrescription: boolean; refer: boolean };
};

// ── Prescriptions ─────────────────────────────────────────────────────────

export type MedPrescriptionListItem = {
  id: string; reference: string; factoryId: string; worker: MedWorker; status: string; items: number; visitId?: N<string>; visitReference?: N<string>;
  createdByEmail: string; prescriberEmail?: N<string>; createdAt: string; finalizedAt?: N<string>;
};
export type MedPrescriptionItem = {
  id: string; position: number; medicineId?: N<string>; medicineName: string; medicineUnit?: N<string>; dose: string; frequency: string; durationDays: number;
  quantity: number; instructions?: N<string>; dispensedQuantity: number; inStock?: N<number>;
};
export type MedDispensation = {
  id: string; prescriptionId: string; prescriptionReference?: N<string>; prescriptionItemId: string; worker?: N<MedWorker>; medicineId: string; medicineName: string;
  batchNumber: string; expiryDate: string; quantity: number; dispensedAt: string; dispensedByEmail: string; note?: N<string>;
};
export type MedPrescriptionDetail = {
  id: string; reference: string; factoryId: string; worker: MedWorker; status: string; notes?: N<string>; visitId?: N<string>; visitReference?: N<string>;
  createdByEmail: string; prescriberEmail?: N<string>; createdAt: string; finalizedAt?: N<string>; cancelledAt?: N<string>; cancelReason?: N<string>;
  allergies?: N<string>; items: MedPrescriptionItem[]; dispensations: MedDispensation[]; version: number;
  can: { edit: boolean; finalize: boolean; cancel: boolean; dispense: boolean };
};
export type MedPrescriptionItemWrite = { medicineId?: string | null; medicineName?: string | null; dose: string; frequency: string; durationDays: number; quantity: number; instructions?: string | null };

// ── Appointments & follow-ups ─────────────────────────────────────────────

export type MedAppointment = {
  id: string; factoryId: string; worker: MedWorker; kind: string; reason?: N<string>; status: string; preferredDate?: N<string>; scheduledAt?: N<string>;
  durationMinutes: number; clinicianEmail?: N<string>; requestedBySelf: boolean; requestedByEmail: string; rescheduleCount: number; cancelReason?: N<string>;
  visitId?: N<string>; followUpId?: N<string>; createdAt: string; version: number;
};
export type MedFollowUp = {
  id: string; factoryId: string; worker: MedWorker; sourceType: string; sourceId?: N<string>; sourceReference?: N<string>; dueDate: string; reason: string;
  status: string; appointmentId?: N<string>; completedVisitId?: N<string>; note?: N<string>; overdue: boolean; createdByEmail: string; createdAt: string; version: number;
};

// ── Emergencies & referrals ───────────────────────────────────────────────

export type MedEmergencyListItem = {
  id: string; reference: string; factoryId: string; worker?: N<MedWorker>; personDescription?: N<string>; lineId?: N<string>; location: string;
  emergencyType: string; severity?: N<string>; status: string; reportedAt: string; reportedByEmail: string; responderEmail?: N<string>; minutesToAcknowledge?: N<number>;
};
export type MedFallback = { ambulancePhone?: N<string>; medicalCentrePhone?: N<string>; nearestHospital?: N<string>; nearestHospitalPhone?: N<string>; procedure?: N<string> };
export type MedEmergencyDetail = {
  summary: MedEmergencyListItem; description?: N<string>; reporterPhone?: N<string>; acknowledgedAt?: N<string>; onSceneAt?: N<string>; closedAt?: N<string>;
  firstAidGiven?: N<string>; closureNote?: N<string>; visitId?: N<string>; visitReference?: N<string>; referralId?: N<string>; referralReference?: N<string>;
  timeline: { id: number; at: string; kind: string; fromStatus?: N<string>; toStatus?: N<string>; note?: N<string>; actorEmail: string }[];
  version: number; can: { respond: boolean; openVisit: boolean; refer: boolean; occupational: boolean }; fallback: MedFallback;
};
export type MedEmergencyPing = { id: string; reference: string; factoryId: string; change: string; status: string; severity?: N<string>; emergencyType: string; location: string; at: string };

export type MedHospital = {
  id: string; factoryId: string; name: string; kind: string; address?: N<string>; phone?: N<string>; emergencyPhone?: N<string>; distanceKm?: N<number>;
  services?: N<string>; isActive: boolean; version: number;
};
export type MedReferralListItem = {
  id: string; reference: string; factoryId: string; worker: MedWorker; hospitalName: string; urgency: string; status: string; createdAt: string; appointmentAt?: N<string>; referredByEmail: string;
};
export type MedReferralDetail = {
  summary: MedReferralListItem; hospitalId: string; hospital?: N<MedHospital>; reason: string; clinicalSummary?: N<string>; transport?: N<string>; escort?: N<string>;
  hospitalVisitDate?: N<string>; hospitalFindings?: N<string>; outcome?: N<string>; visitId?: N<string>; visitReference?: N<string>; emergencyId?: N<string>; emergencyReference?: N<string>;
  followUpId?: N<string>; coordinatorEmail?: N<string>; closedAt?: N<string>; cancelReason?: N<string>; documents: MedDocumentListItem[]; version: number;
  can: { coordinate: boolean; cancel: boolean };
};

// ── Pharmacy ──────────────────────────────────────────────────────────────

export type MedMedicine = {
  id: string; factoryId: string; code: string; genericName: string; brandName?: N<string>; strength?: N<string>; form: string; category: string; unit: string;
  minimumStock: number; isActive: boolean; notes?: N<string>; onHand: number; nearestExpiry?: N<string>; lowStock: boolean; batches: number; version: number;
};
export type MedBatch = {
  id: string; medicineId: string; medicineCode: string; medicineName: string; batchNumber: string; expiryDate: string; supplier?: N<string>; unitCost?: N<number>;
  receivedQuantity: number; quantityOnHand: number; receivedOn: string; receivedByEmail: string; daysToExpiry: number;
};
export type MedStockTransaction = {
  id: number; at: string; medicineId: string; medicineCode: string; medicineName: string; batchNumber: string; kind: string; quantity: number; batchBalanceAfter: number;
  reason?: N<string>; prescriptionReference?: N<string>; actorEmail: string;
};
export type MedStockAlerts = { lowStock: MedMedicine[]; expiring: MedBatch[]; expired: MedBatch[]; expiryAlertDays: number };

// ── Checkups ──────────────────────────────────────────────────────────────

export type MedCampaign = {
  id: string; factoryId: string; title: string; kind: string; description?: N<string>; startDate: string; endDate: string; status: string;
  scheduled: number; measured: number; reviewed: number; absent: number; needsFollowUp: number; createdByEmail: string; createdAt: string; version: number;
};
export type MedCheckupRecord = {
  id: string; campaignId: string; campaignTitle?: N<string>; worker: MedWorker; scheduledOn: string; status: string;
  systolicBp?: N<number>; diastolicBp?: N<number>; pulseBpm?: N<number>; temperatureC?: N<number>; heightCm?: N<number>; weightKg?: N<number>; bmi?: N<number>;
  visionLeft?: N<string>; visionRight?: N<string>; hemoglobinGdl?: N<number>; bloodSugarMmol?: N<number>; examinationFindings?: N<string>;
  measuredAt?: N<string>; measuredByEmail?: N<string>; result?: N<string>; reviewNote?: N<string>; reviewedAt?: N<string>; reviewedByEmail?: N<string>; followUpId?: N<string>; version: number;
};
export type MedCampaignDetail = { campaign: MedCampaign; records: MedCheckupRecord[]; clinicalVisible: boolean };

// ── Documents ─────────────────────────────────────────────────────────────

export type MedDocumentType = { code: string; name: string; description: string; source: string; period: boolean; canCreate: boolean };
export type MedDocumentListItem = {
  id: string; reference: string; factoryId: string; kind: string; kindName: string; title: string; worker?: N<MedWorker>; sourceType?: N<string>; sourceId?: N<string>;
  periodFrom?: N<string>; periodTo?: N<string>; status: string; currentRevision: number; createdByEmail: string; createdAt: string; decidedByEmail?: N<string>; decidedAt?: N<string>;
};
export type MedDocumentDetail = {
  document: MedDocumentListItem; decisionNote?: N<string>;
  revisions: { id: string; number: number; fileName: string; contentType: string; sizeBytes: number; sha256: string; note?: N<string>; createdAt: string; createdByEmail: string }[];
  history: { at: string; action: string; actorEmail: string; fromState?: N<string>; toState?: N<string>; detail?: N<string> }[];
  version: number; can: { regenerate: boolean; submit: boolean; approve: boolean };
};

// ── Awareness, complaints, occupational ───────────────────────────────────

export type MedAwarenessContent = {
  id: string; factoryId: string; category: string; titleBn: string; titleEn?: N<string>; bodyBn: string; bodyEn?: N<string>; isPublished: boolean;
  createdByEmail: string; updatedAt: string; version: number;
};
export type MedAwarenessSession = {
  id: string; factoryId: string; contentId?: N<string>; contentTitle?: N<string>; title: string; category: string; sessionDate: string; location?: N<string>;
  facilitator?: N<string>; targetDepartmentId?: N<string>; targetDepartment?: N<string>; status: string; notes?: N<string>; participants: number; attended: number;
  averageRating?: N<number>; version: number;
};
export type MedParticipation = { id: string; worker: MedWorker; attended: boolean; rating?: N<number>; feedback?: N<string>; recordedAt: string };
export type MedAwarenessSessionDetail = { campaign: MedAwarenessSession; content?: N<MedAwarenessContent>; participants: MedParticipation[] };

export type MedComplaintListItem = {
  id: string; reference: string; factoryId: string; worker?: N<MedWorker>; isAnonymous: boolean; kind: string; subject: string; priority: string; status: string;
  escalationLevel: number; assignedToEmail?: N<string>; createdAt: string; updatedAt: string;
};
export type MedComplaintDetail = {
  summary: MedComplaintListItem; description: string; submittedVia: string; resolution?: N<string>; resolvedAt?: N<string>; feedbackRating?: N<number>; feedback?: N<string>;
  closedAt?: N<string>; updates: { id: number; at: string; kind: string; fromStatus?: N<string>; toStatus?: N<string>; note?: N<string>; actorEmail: string }[]; version: number;
};

export type MedOccupationalListItem = {
  id: string; reference: string; factoryId: string; worker?: N<MedWorker>; kind: string; occurredAt: string; location?: N<string>; lineId?: N<string>;
  department?: N<string>; severity: string; status: string; lostDays?: N<number>; openActions: number;
};
export type MedCorrectiveAction = {
  id: string; action: string; owner?: N<string>; dueDate?: N<string>; status: string; overdue: boolean; doneAt?: N<string>; doneByEmail?: N<string>; createdByEmail: string; version: number;
};
export type MedOccupationalDetail = {
  summary: MedOccupationalListItem; departmentId?: N<string>; description: string; bodyPart?: N<string>; exposureLevel?: N<number>; exposureUnit?: N<string>; rootCause?: N<string>;
  emergencyId?: N<string>; emergencyReference?: N<string>; visitId?: N<string>; visitReference?: N<string>; reportedByEmail: string; closedAt?: N<string>;
  actions: MedCorrectiveAction[]; documents: MedDocumentListItem[]; version: number;
};
export type MedTrendRow = { period: string; key: string; count: number };
export type MedOccupationalTrends = {
  byMonthAndKind: MedTrendRow[]; byDepartment: MedTrendRow[]; bySeverity: MedTrendRow[]; lostDays: number; openActions: number; overdueActions: number; suppressedBelow: number;
};

// ── Dashboard, reports, audit, settings, self ─────────────────────────────

export type MedCount = { key: string; count: number };
export type MedDayCount = { day: string; count: number };
export type MedActivity = { at: string; action: string; entityType: string; entityId: string; reference?: N<string>; actorEmail: string; toState?: N<string> };
export type MedDashboard = {
  factoryId: string; today: string;
  visitsToday: number; visitsThisMonth: number; consultationsToday: number; pendingAppointments: number; appointmentsToday: number; activeEmergencies: number; emergenciesThisMonth: number;
  followUpsDue: number; lowStock: number; expiringSoon: number; upcomingCheckups: number; openReferrals: number; openComplaints: number; openOccupational: number;
  visitsByDay: MedDayCount[]; visitsByOutcome: MedCount[]; referralsByStatus: MedCount[];
  emergencies?: N<MedEmergencyListItem[]>; todaysAppointments?: N<MedAppointment[]>; dueFollowUps?: N<MedFollowUp[]>; stock?: N<MedStockAlerts>;
  campaigns?: N<MedCampaign[]>; recentActivity?: N<MedActivity[]>; fallback: MedFallback;
};
export type MedReport = {
  factoryId: string; period: string; from: string; to: string; suppressedBelow: number;
  visits: number; visitsByType: MedCount[]; visitsByOutcome: MedCount[]; visitsByDay: MedDayCount[]; visitsByDepartment: MedCount[];
  appointments: number; appointmentsByStatus: MedCount[];
  emergencies: number; emergenciesByType: MedCount[]; emergenciesBySeverity: MedCount[]; averageMinutesToAcknowledge?: N<number>;
  medicineUse: MedCount[]; lowStockItems: number; expiredBatches: number;
  checkupsScheduled: number; checkupsMeasured: number; checkupsAbsent: number; checkupResults: MedCount[];
  referrals: number; referralsByStatus: MedCount[]; referralsByUrgency: MedCount[];
  occupationalIncidents: number; occupationalByKind: MedCount[]; occupationalByDepartment: MedCount[];
  complaints: number; complaintsByKind: MedCount[]; awarenessSessions: number; awarenessAttendance: number;
};
export type MedAuditEntry = {
  id: number; occurredAt: string; actorEmail: string; actorRole: string; action: string; entityType: string; entityId: string; worker?: N<MedWorker>;
  fromState?: N<string>; toState?: N<string>; detail?: N<string>;
};
export type MedSettings = {
  factoryId: string; clinicOpensAt?: N<string>; clinicClosesAt?: N<string>; appointmentMinutes: number; expiryAlertDays: number; ambulancePhone?: N<string>;
  medicalCentrePhone?: N<string>; nearestHospitalId?: N<string>; emergencyFallback?: N<string>; updatedAt?: N<string>; updatedByEmail?: N<string>; version: number;
};
export type MedSelfOverview = {
  worker?: N<MedWorker>; factoryId?: N<string>; appointments: MedAppointment[];
  prescriptions: { id: string; reference: string; status: string; finalizedAt?: N<string>; prescriberEmail?: N<string>;
    items: { medicineName: string; dose: string; frequency: string; durationDays: number; instructions?: N<string> }[] }[];
  complaints: MedComplaintListItem[]; followUps: MedFollowUp[]; awareness: MedAwarenessContent[]; sessions: MedAwarenessSession[]; fallback: MedFallback;
};
export type MedAiStatus = { configured: boolean; provider?: N<string>; model?: N<string>; reason?: N<string> };
export type MedAiDraft = { title: string; body: string; checkBeforeUse: string[]; provider: string; model: string; aiGenerated: boolean };

// ── Vocabularies (mirror MedicalRules) ────────────────────────────────────

export const BLOOD_GROUPS = ["A+", "A-", "B+", "B-", "AB+", "AB-", "O+", "O-"];
export const CONSENT_KINDS = ["TREATMENT", "DATA_SHARING", "REFERRAL_SHARING", "CHECKUP"];
export const VISIT_TYPES = ["WALK_IN", "APPOINTMENT", "EMERGENCY", "FOLLOW_UP", "CHECKUP"];
export const VISIT_STATUSES = ["REGISTERED", "ASSESSED", "IN_CONSULTATION", "COMPLETED", "CANCELLED"];
export const VISIT_OUTCOMES = ["RETURNED_TO_WORK", "REST_AT_CENTRE", "SENT_HOME", "REFERRED", "OTHER"];
export const TRIAGE = ["ROUTINE", "URGENT", "EMERGENCY"];
export const APPOINTMENT_KINDS = ["CONSULTATION", "FOLLOW_UP", "CHECKUP", "ASSISTANCE"];
export const APPOINTMENT_STATUSES = ["REQUESTED", "SCHEDULED", "CHECKED_IN", "COMPLETED", "CANCELLED", "NO_SHOW"];
export const FOLLOWUP_STATUSES = ["PENDING", "SCHEDULED", "DONE", "MISSED", "CANCELLED"];
export const EMERGENCY_TYPES = ["INJURY", "FAINTING", "BURN", "CHEMICAL", "BREATHING", "CHEST_PAIN", "ELECTRIC_SHOCK", "BLEEDING", "HEAT_STROKE", "OTHER"];
export const SEVERITIES = ["MINOR", "MODERATE", "SEVERE", "CRITICAL"];
export const EMERGENCY_NEXT: Record<string, string[]> = {
  REPORTED: ["ACKNOWLEDGED", "RESPONDING", "ON_SCENE"],
  ACKNOWLEDGED: ["RESPONDING", "ON_SCENE"],
  RESPONDING: ["ON_SCENE", "TREATED_ON_SITE", "TRANSFERRED"],
  ON_SCENE: ["TREATED_ON_SITE", "TRANSFERRED"],
  TREATED_ON_SITE: ["TRANSFERRED"],
  TRANSFERRED: []
};
export const ACTIVE_EMERGENCY = ["REPORTED", "ACKNOWLEDGED", "RESPONDING", "ON_SCENE", "TREATED_ON_SITE", "TRANSFERRED"];
export const PRESCRIPTION_STATUSES = ["DRAFT", "FINALIZED", "PARTIALLY_DISPENSED", "DISPENSED", "CANCELLED"];
export const MEDICINE_FORMS = ["TABLET", "CAPSULE", "SYRUP", "SUSPENSION", "INJECTION", "OINTMENT", "CREAM", "DROPS", "INHALER", "SACHET", "SOLUTION", "DRESSING", "OTHER"];
export const ADJUST_KINDS = ["ADJUST_IN", "ADJUST_OUT", "EXPIRED_WRITE_OFF"];
export const CAMPAIGN_KINDS = ["GENERAL", "BP_SCREENING", "EYE", "ANAEMIA", "WOMEN_HEALTH", "DENTAL", "HEARING", "OTHER"];
export const CAMPAIGN_NEXT: Record<string, string[]> = { PLANNED: ["IN_PROGRESS", "CANCELLED"], IN_PROGRESS: ["COMPLETED", "CANCELLED"] };
export const CHECKUP_RESULTS = ["NORMAL", "NEEDS_FOLLOW_UP", "REFER"];
export const HOSPITAL_KINDS = ["GOVERNMENT", "PRIVATE", "NGO", "SPECIALIST"];
export const URGENCIES = ["ROUTINE", "URGENT", "EMERGENCY"];
export const REFERRAL_STATUSES = ["REQUESTED", "ARRANGED", "AT_HOSPITAL", "ADMITTED", "RETURNED", "CLOSED", "CANCELLED"];
export const REFERRAL_NEXT: Record<string, string[]> = {
  REQUESTED: ["ARRANGED", "AT_HOSPITAL"], ARRANGED: ["AT_HOSPITAL"], AT_HOSPITAL: ["ADMITTED", "RETURNED"], ADMITTED: ["RETURNED"], RETURNED: ["CLOSED"]
};
export const AWARENESS_CATEGORIES = ["HYGIENE", "NUTRITION", "HEAT_STRESS", "POSTURE", "RESPIRATORY", "WOMENS_HEALTH", "MENTAL_WELLBEING", "FIRST_AID", "OTHER"];
export const OCCUPATIONAL_KINDS = ["INJURY", "ACCIDENT", "HEAT_EXPOSURE", "CHEMICAL_EXPOSURE", "NOISE_EXPOSURE", "DUST_EXPOSURE", "REPETITIVE_STRAIN", "NEAR_MISS"];
export const OCCUPATIONAL_SEVERITIES = ["MINOR", "MODERATE", "SEVERE"];
export const OCCUPATIONAL_STATUSES = ["REPORTED", "INVESTIGATING", "ACTION_PLANNED", "CLOSED"];
export const OCCUPATIONAL_NEXT: Record<string, string[]> = {
  REPORTED: ["INVESTIGATING", "ACTION_PLANNED", "CLOSED"], INVESTIGATING: ["ACTION_PLANNED", "CLOSED"], ACTION_PLANNED: ["CLOSED", "INVESTIGATING"], CLOSED: ["INVESTIGATING"]
};
export const COMPLAINT_KINDS = ["SERVICE_COMPLAINT", "MEDICAL_ASSISTANCE", "WELFARE_ASSISTANCE", "FEEDBACK"];
export const COMPLAINT_STATUSES = ["SUBMITTED", "ASSIGNED", "INVESTIGATING", "RESOLVED", "CLOSED"];
export const COMPLAINT_NEXT: Record<string, string[]> = {
  SUBMITTED: ["ASSIGNED", "INVESTIGATING", "RESOLVED"], ASSIGNED: ["INVESTIGATING", "RESOLVED"], INVESTIGATING: ["RESOLVED"], RESOLVED: ["CLOSED", "INVESTIGATING"]
};
export const PRIORITIES = ["NORMAL", "HIGH"];

/** "IN_CONSULTATION" → "In consultation". */
export function label(code: N<string>): string {
  if (!code) return "—";
  const s = code.replace(/_/g, " ").toLowerCase();
  return s.charAt(0).toUpperCase() + s.slice(1);
}

export type Tone = "neutral" | "accent" | "info" | "success" | "warning" | "danger";

/** Badge tone for any medical status, severity, triage or result. */
export function tone(code: N<string>): Tone {
  switch (code) {
    case "CRITICAL": case "SEVERE": case "EMERGENCY": case "REPORTED": case "EXPIRED": case "LOW_STOCK": case "REFER": case "REJECTED": case "URGENT": case "MISSED":
      return "danger";
    case "MODERATE": case "ABSENT": case "EXPIRING": case "ACKNOWLEDGED": case "RESPONDING": case "ON_SCENE": case "REQUESTED": case "PENDING": case "NEEDS_FOLLOW_UP":
    case "INVESTIGATING": case "SUBMITTED": case "AT_HOSPITAL": case "ADMITTED": case "PARTIALLY_DISPENSED": case "HIGH": case "NO_SHOW": case "ACTION_PLANNED":
      return "warning";
    case "COMPLETED": case "CLOSED": case "DISPENSED": case "APPROVED": case "NORMAL": case "RESOLVED": case "RETURNED": case "HELD": case "TREATED_ON_SITE":
    case "RETURNED_TO_WORK": case "MINOR": case "ROUTINE": case "DONE": case "REVIEWED":
      return "success";
    case "IN_CONSULTATION": case "ASSESSED": case "SCHEDULED": case "CHECKED_IN": case "FINALIZED": case "IN_PROGRESS": case "ARRANGED": case "ASSIGNED":
    case "TRANSFERRED": case "PLANNED": case "MEASURED":
      return "info";
    default:
      return "neutral";
  }
}

// ── API ───────────────────────────────────────────────────────────────────

const qs = (o: Record<string, string | number | boolean | null | undefined>) => {
  const p = new URLSearchParams();
  for (const [k, v] of Object.entries(o)) if (v !== null && v !== undefined && v !== "" && v !== false) p.set(k, String(v));
  const s = p.toString();
  return s ? `?${s}` : "";
};

type Q = Record<string, string | number | boolean | null | undefined>;
const post = <T>(path: string, body?: unknown) => apiJson<T>(path, { method: "POST", body: body ?? {} });
const put = <T>(path: string, body: unknown) => apiJson<T>(path, { method: "PUT", body });
const B = "/api/medical";

async function send(url: string, init: RequestInit, timeoutMs = 120_000): Promise<Response> {
  const ctrl = new AbortController();
  const timer = setTimeout(() => ctrl.abort(), timeoutMs);
  try {
    const res = await apiFetch(url, { cache: "no-store", ...init, signal: ctrl.signal });
    if (!res.ok) throw await errorFromResponse(res);
    return res;
  } catch (e) {
    if (e instanceof ApiError) throw e;
    if ((e as Error).name === "AbortError") throw new ApiError({ status: 0, kind: "timeout", message: "The request took too long. Try again." });
    throw new ApiError({ status: 0, kind: "network", message: "Could not reach the server. Check your connection and try again." });
  } finally {
    clearTimeout(timer);
  }
}

export const medApi = {
  // Paths for useResource (GET).
  workersPath: (q: Q) => `${B}/workers${qs(q)}`,
  staffPath: (q: Q) => `${B}/staff${qs(q)}`,
  orgPath: (factoryId?: string) => `${B}/org${qs({ factoryId })}`,
  profilesPath: (q: Q) => `${B}/profiles${qs(q)}`,
  profilePath: (workerId: string, q: Q = {}) => `${B}/profiles/${workerId}${qs(q)}`,
  visitsPath: (q: Q) => `${B}/visits${qs(q)}`,
  visitPath: (id: string) => `${B}/visits/${id}`,
  prescriptionsPath: (q: Q) => `${B}/prescriptions${qs(q)}`,
  prescriptionPath: (id: string) => `${B}/prescriptions/${id}`,
  appointmentsPath: (q: Q) => `${B}/appointments${qs(q)}`,
  followUpsPath: (q: Q) => `${B}/follow-ups${qs(q)}`,
  mePath: (q: Q = {}) => `${B}/me${qs(q)}`,
  emergenciesPath: (q: Q) => `${B}/emergencies${qs(q)}`,
  emergencyPath: (id: string) => `${B}/emergencies/${id}`,
  fallbackPath: (factoryId?: string) => `${B}/emergency-fallback${qs({ factoryId })}`,
  hospitalsPath: (q: Q) => `${B}/hospitals${qs(q)}`,
  referralsPath: (q: Q) => `${B}/referrals${qs(q)}`,
  referralPath: (id: string) => `${B}/referrals/${id}`,
  medicinesPath: (q: Q) => `${B}/pharmacy/medicines${qs(q)}`,
  batchesPath: (q: Q) => `${B}/pharmacy/batches${qs(q)}`,
  transactionsPath: (q: Q) => `${B}/pharmacy/transactions${qs(q)}`,
  alertsPath: (factoryId?: string) => `${B}/pharmacy/alerts${qs({ factoryId })}`,
  queuePath: (factoryId?: string) => `${B}/pharmacy/queue${qs({ factoryId })}`,
  dispensationsPath: (q: Q) => `${B}/pharmacy/dispensations${qs(q)}`,
  campaignsPath: (q: Q) => `${B}/checkups/campaigns${qs(q)}`,
  campaignPath: (id: string) => `${B}/checkups/campaigns/${id}`,
  docTypesPath: `${B}/documents/types`,
  documentsPath: (q: Q) => `${B}/documents${qs(q)}`,
  documentPath: (id: string) => `${B}/documents/${id}`,
  contentPath: (q: Q) => `${B}/awareness/content${qs(q)}`,
  sessionsPath: (q: Q) => `${B}/awareness/sessions${qs(q)}`,
  sessionPath: (id: string) => `${B}/awareness/sessions/${id}`,
  complaintsPath: (q: Q) => `${B}/complaints${qs(q)}`,
  complaintPath: (id: string) => `${B}/complaints/${id}`,
  occupationalPath: (q: Q) => `${B}/occupational${qs(q)}`,
  incidentPath: (id: string) => `${B}/occupational/${id}`,
  trendsPath: (q: Q) => `${B}/occupational/trends${qs(q)}`,
  dashboardPath: (factoryId?: string) => `${B}/dashboard${qs({ factoryId })}`,
  reportPath: (q: Q) => `${B}/reports${qs(q)}`,
  auditPath: (q: Q) => `${B}/audit${qs(q)}`,
  settingsPath: (factoryId?: string) => `${B}/settings${qs({ factoryId })}`,
  aiStatusPath: `${B}/ai/status`,

  searchWorkers: (factoryId: string, q: string) => apiJson<MedWorker[]>(`${B}/workers${qs({ factoryId, q })}`),

  // Profiles
  saveProfile: (workerId: string, body: Partial<MedProfile> & { expectedVersion?: number }) => put<MedProfileDetail>(`${B}/profiles/${workerId}`, body),
  recordConsent: (workerId: string, body: { kind: string; granted: boolean; note?: string | null }) => post<MedConsent>(`${B}/profiles/${workerId}/consents`, body),
  withdrawConsent: (id: string) => post<MedConsent>(`${B}/consents/${id}/withdraw`),

  // Visits
  createVisit: (body: { factoryId: string; workerId: string; visitType: string; chiefComplaint: string; appointmentId?: string | null; emergencyId?: string | null; followUpId?: string | null }) =>
    post<MedVisitDetail>(`${B}/visits`, body),
  assess: (id: string, body: Record<string, unknown>) => post<MedVisitDetail>(`${B}/visits/${id}/assessments`, body),
  consult: (id: string, body: { clinicalNotes?: string | null; diagnosis?: string | null; treatmentPlan?: string | null; expectedVersion?: number }) =>
    put<MedVisitDetail>(`${B}/visits/${id}/consultation`, body),
  completeVisit: (id: string, body: { clinicalNotes?: string | null; diagnosis?: string | null; treatmentPlan?: string | null; outcome: string; followUpDate?: string | null; followUpReason?: string | null; expectedVersion?: number }) =>
    post<MedVisitDetail>(`${B}/visits/${id}/complete`, body),
  cancelVisit: (id: string, reason: string) => post<MedVisitDetail>(`${B}/visits/${id}/cancel`, { reason }),

  // Prescriptions
  createPrescription: (body: { factoryId: string; workerId: string; visitId?: string | null; notes?: string | null; items: MedPrescriptionItemWrite[] }) =>
    post<MedPrescriptionDetail>(`${B}/prescriptions`, body),
  updatePrescription: (id: string, body: { notes?: string | null; items: MedPrescriptionItemWrite[]; expectedVersion?: number }) => put<MedPrescriptionDetail>(`${B}/prescriptions/${id}`, body),
  finalizePrescription: (id: string, body: { acknowledgeAllergyWarning?: boolean; expectedVersion?: number }) => post<MedPrescriptionDetail>(`${B}/prescriptions/${id}/finalize`, body),
  cancelPrescription: (id: string, reason: string) => post<MedPrescriptionDetail>(`${B}/prescriptions/${id}/cancel`, { reason }),

  // Appointments & follow-ups
  createAppointment: (body: { factoryId: string; workerId: string; kind: string; reason?: string | null; preferredDate?: string | null; scheduledAt?: string | null; durationMinutes?: number | null; clinicianUserId?: string | null; followUpId?: string | null }) =>
    post<MedAppointment>(`${B}/appointments`, body),
  schedule: (id: string, body: { scheduledAt: string; durationMinutes?: number | null; clinicianUserId?: string | null; expectedVersion?: number }) =>
    post<MedAppointment>(`${B}/appointments/${id}/schedule`, body),
  cancelAppointment: (id: string, reason: string) => post<MedAppointment>(`${B}/appointments/${id}/cancel`, { reason }),
  noShow: (id: string) => post<MedAppointment>(`${B}/appointments/${id}/no-show`),
  checkIn: (id: string) => post<{ appointment: MedAppointment; visitId: string; visitReference: string }>(`${B}/appointments/${id}/check-in`),
  createFollowUp: (body: { factoryId: string; workerId: string; dueDate: string; reason: string; sourceType?: string; sourceId?: string | null }) => post<MedFollowUp>(`${B}/follow-ups`, body),
  followUpStatus: (id: string, status: string, note?: string | null) => post<MedFollowUp>(`${B}/follow-ups/${id}/status`, { status, note }),

  // Self-service
  requestAppointment: (body: { kind: string; reason?: string | null; preferredDate?: string | null }) => post<MedAppointment>(`${B}/me/appointments`, body),
  cancelMyAppointment: (id: string) => post<MedAppointment>(`${B}/me/appointments/${id}/cancel`),
  reportMyEmergency: (body: { location: string; emergencyType: string; description?: string | null; reporterPhone?: string | null }) => post<MedEmergencyDetail>(`${B}/me/emergency`, body),
  myComplaint: (body: { kind: string; subject: string; description: string; anonymous: boolean }) => post<MedComplaintListItem>(`${B}/me/complaints`, body),
  myComplaintFeedback: (id: string, body: { rating: number; feedback?: string | null }) => post<MedComplaintListItem>(`${B}/me/complaints/${id}/feedback`, body),
  mySessionFeedback: (id: string, body: { rating: number; feedback?: string | null }) => post<MedAwarenessSession>(`${B}/me/awareness/${id}/feedback`, body),

  // Emergencies
  reportEmergency: (body: { factoryId: string; workerId?: string | null; personDescription?: string | null; lineId?: string | null; location: string; emergencyType: string; description?: string | null; reporterPhone?: string | null }) =>
    post<MedEmergencyDetail>(`${B}/emergencies`, body),
  acknowledge: (id: string) => post<MedEmergencyDetail>(`${B}/emergencies/${id}/acknowledge`),
  updateEmergency: (id: string, body: { status?: string | null; severity?: string | null; note?: string | null; firstAidGiven?: string | null; expectedVersion?: number }) =>
    post<MedEmergencyDetail>(`${B}/emergencies/${id}/update`, body),
  emergencyNote: (id: string, note: string) => post<MedEmergencyDetail>(`${B}/emergencies/${id}/notes`, { note }),
  emergencyVisit: (id: string) => post<MedEmergencyDetail>(`${B}/emergencies/${id}/visit`),
  emergencyRefer: (id: string, body: { hospitalId: string; urgency: string; reason: string; transport?: string | null; escort?: string | null }) =>
    post<MedEmergencyDetail>(`${B}/emergencies/${id}/refer`, body),
  closeEmergency: (id: string, body: { closureNote: string; followUpDate?: string | null; followUpReason?: string | null; expectedVersion?: number }) =>
    post<MedEmergencyDetail>(`${B}/emergencies/${id}/close`, body),
  cancelEmergency: (id: string, reason: string) => post<MedEmergencyDetail>(`${B}/emergencies/${id}/cancel`, { reason }),

  // Hospitals & referrals
  saveHospital: (id: string | null, body: Partial<MedHospital> & { factoryId?: string; expectedVersion?: number }) =>
    id ? put<MedHospital>(`${B}/hospitals/${id}`, body) : post<MedHospital>(`${B}/hospitals`, body),
  createReferral: (body: { factoryId: string; workerId: string; hospitalId: string; visitId?: string | null; emergencyId?: string | null; urgency: string; reason: string; clinicalSummary?: string | null }) =>
    post<MedReferralDetail>(`${B}/referrals`, body),
  updateReferral: (id: string, body: { status?: string | null; transport?: string | null; escort?: string | null; appointmentAt?: string | null; hospitalVisitDate?: string | null;
    hospitalFindings?: string | null; outcome?: string | null; followUpDate?: string | null; followUpReason?: string | null; expectedVersion?: number }) => post<MedReferralDetail>(`${B}/referrals/${id}/update`, body),
  cancelReferral: (id: string, reason: string) => post<MedReferralDetail>(`${B}/referrals/${id}/cancel`, { reason }),

  // Pharmacy
  saveMedicine: (id: string | null, body: Record<string, unknown>) => (id ? put<MedMedicine>(`${B}/pharmacy/medicines/${id}`, body) : post<MedMedicine>(`${B}/pharmacy/medicines`, body)),
  receive: (body: { medicineId: string; batchNumber: string; expiryDate: string; quantity: number; supplier?: string | null; unitCost?: number | null; receivedOn?: string | null }) =>
    post<MedBatch>(`${B}/pharmacy/receipts`, body),
  adjust: (body: { batchId: string; kind: string; quantity: number; reason: string }) => post<MedBatch>(`${B}/pharmacy/adjustments`, body),
  dispense: (prescriptionId: string, body: { lines: { itemId: string; quantity: number }[]; note?: string | null; expectedVersion?: number }) =>
    post<MedPrescriptionDetail>(`${B}/pharmacy/dispense/${prescriptionId}`, body),

  // Checkups
  saveCampaign: (id: string | null, body: Record<string, unknown>) =>
    id ? put<MedCampaignDetail>(`${B}/checkups/campaigns/${id}`, body) : post<MedCampaignDetail>(`${B}/checkups/campaigns`, body),
  campaignStatus: (id: string, status: string) => post<MedCampaignDetail>(`${B}/checkups/campaigns/${id}/status`, { status }),
  addCampaignWorkers: (id: string, body: { departmentIds?: string[]; workerIds?: string[]; lineId?: string | null; scheduledOn?: string | null }) =>
    post<MedCampaignDetail>(`${B}/checkups/campaigns/${id}/workers`, body),
  measure: (recordId: string, body: Record<string, unknown>) => post<MedCheckupRecord>(`${B}/checkups/records/${recordId}/measure`, body),
  absent: (recordId: string) => post<MedCheckupRecord>(`${B}/checkups/records/${recordId}/absent`),
  review: (recordId: string, body: { result: string; reviewNote?: string | null; followUpDate?: string | null; expectedVersion?: number }) =>
    post<MedCheckupRecord>(`${B}/checkups/records/${recordId}/review`, body),

  // Documents
  generate: (body: { factoryId: string; kind: string; sourceId?: string | null; from?: string | null; to?: string | null }) =>
    apiJson<MedDocumentDetail>(`${B}/documents/generate`, { method: "POST", body, timeoutMs: 120_000 }),
  async upload(f: { factoryId: string; workerId?: string | null; sourceType?: string | null; sourceId?: string | null; title?: string | null; file: File }): Promise<MedDocumentDetail> {
    const form = new FormData();
    form.append("file", f.file, f.file.name);
    form.append("factoryId", f.factoryId);
    if (f.workerId) form.append("workerId", f.workerId);
    if (f.sourceType) form.append("sourceType", f.sourceType);
    if (f.sourceId) form.append("sourceId", f.sourceId);
    if (f.title) form.append("title", f.title);
    const res = await send(`${B}/documents/upload`, { method: "POST", body: form });
    return (await res.json()) as MedDocumentDetail;
  },
  regenerate: (id: string) => apiJson<MedDocumentDetail>(`${B}/documents/${id}/regenerate`, { method: "POST", body: {}, timeoutMs: 120_000 }),
  submitDocument: (id: string) => post<MedDocumentDetail>(`${B}/documents/${id}/submit`),
  decideDocument: (id: string, approve: boolean, note?: string | null) => post<MedDocumentDetail>(`${B}/documents/${id}/${approve ? "approve" : "reject"}`, { note }),
  /** Opens the (audited) file in a new tab through an object URL: the API needs the bearer token. */
  async openDocument(id: string, revision?: number) {
    const win = window.open("", "_blank");
    try {
      const res = await send(`${B}/documents/${id}/file${qs({ revision })}`, { method: "GET" });
      const href = URL.createObjectURL(await res.blob());
      if (win) win.location.href = href;
      else window.location.href = href;
      setTimeout(() => URL.revokeObjectURL(href), 60_000);
    } catch (e) {
      win?.close();
      throw e;
    }
  },

  // Awareness
  saveContent: (id: string | null, body: Record<string, unknown>) =>
    id ? put<MedAwarenessContent>(`${B}/awareness/content/${id}`, body) : post<MedAwarenessContent>(`${B}/awareness/content`, body),
  saveSession: (id: string | null, body: Record<string, unknown>) =>
    id ? put<MedAwarenessSessionDetail>(`${B}/awareness/sessions/${id}`, body) : post<MedAwarenessSessionDetail>(`${B}/awareness/sessions`, body),
  attendance: (id: string, body: { workerIds?: string[]; departmentId?: string | null; attended: boolean }) => post<MedAwarenessSessionDetail>(`${B}/awareness/sessions/${id}/attendance`, body),
  participationFeedback: (id: string, body: { rating: number; feedback?: string | null }) => post<MedAwarenessSessionDetail>(`${B}/awareness/participation/${id}/feedback`, body),

  // Complaints
  createComplaint: (body: { factoryId: string; workerId?: string | null; anonymous: boolean; kind: string; subject: string; description: string; priority: string }) =>
    post<MedComplaintDetail>(`${B}/complaints`, body),
  complaintAction: (id: string, body: { action: string; assigneeUserId?: string | null; status?: string | null; note?: string | null; resolution?: string | null; expectedVersion?: number }) =>
    post<MedComplaintDetail>(`${B}/complaints/${id}/actions`, body),

  // Occupational
  saveIncident: (id: string | null, body: Record<string, unknown>) =>
    id ? put<MedOccupationalDetail>(`${B}/occupational/${id}`, body) : post<MedOccupationalDetail>(`${B}/occupational`, body),
  addAction: (id: string, body: { action: string; owner?: string | null; dueDate?: string | null }) => post<MedOccupationalDetail>(`${B}/occupational/${id}/actions`, body),
  actionDone: (actionId: string) => post<MedOccupationalDetail>(`${B}/occupational/actions/${actionId}/done`),

  // Settings & AI
  saveSettings: (body: Partial<MedSettings> & { factoryId: string; expectedVersion?: number }) => put<MedSettings>(`${B}/settings`, body),
  aiVisitSummary: (visitId: string, language: "en" | "bn") => apiJson<MedAiDraft>(`${B}/ai/visit-summary`, { method: "POST", body: { visitId, language }, timeoutMs: 120_000 }),
  aiAwareness: (body: { topic: string; category?: string | null; audience?: string | null }) => apiJson<MedAiDraft>(`${B}/ai/awareness-draft`, { method: "POST", body, timeoutMs: 120_000 })
};
