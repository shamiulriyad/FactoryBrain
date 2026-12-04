namespace BunonBrain.Domain.Entities;

// Medical & worker healthcare. Every record belongs to one factory and, where
// it is about a person, points at the existing WorkerProfile (no second
// employee table). Statuses are text with check constraints. History tables
// (assessments, emergency timeline, stock ledger, complaint updates, document
// revisions, the medical audit log) are append-only in the database.
//
// Clinical text (complaint, notes, diagnosis, treatment, prescriptions) lives
// only here and is returned only to callers with a health-private permission;
// the shared audit_log never carries it.

/// <summary>The medical extension of a worker: one row per worker, created on first use.</summary>
public class MedicalProfile
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid FactoryId { get; set; }
    public Guid WorkerId { get; set; }
    /// <summary>A+, A-, B+, B-, AB+, AB-, O+, O- or null (unknown).</summary>
    public string? BloodGroup { get; set; }
    public string? Allergies { get; set; }
    public string? ChronicConditions { get; set; }
    public string? CurrentMedications { get; set; }
    public string? PastHistory { get; set; }
    public string? Disabilities { get; set; }
    public string? Notes { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public string UpdatedByEmail { get; set; } = default!;
    public uint Version { get; set; }
}

/// <summary>A consent the worker gave or refused (treatment, data sharing, referral information, checkups). Withdrawal is recorded, never deleted.</summary>
public class MedicalConsent
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid FactoryId { get; set; }
    public Guid WorkerId { get; set; }
    /// <summary>TREATMENT, DATA_SHARING, REFERRAL_SHARING, CHECKUP.</summary>
    public string Kind { get; set; } = default!;
    public bool Granted { get; set; }
    public string? Note { get; set; }
    public DateTimeOffset RecordedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? RecordedByUserId { get; set; }
    public string RecordedByEmail { get; set; } = default!;
    public DateTimeOffset? WithdrawnAt { get; set; }
    public string? WithdrawnByEmail { get; set; }
}

/// <summary>One visit to the medical centre: registration → initial assessment → consultation → completion.</summary>
public class MedicalVisit
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Reference { get; set; } = default!;
    public Guid FactoryId { get; set; }
    public Guid WorkerId { get; set; }
    /// <summary>WALK_IN, APPOINTMENT, EMERGENCY, FOLLOW_UP, CHECKUP.</summary>
    public string VisitType { get; set; } = "WALK_IN";
    /// <summary>REGISTERED, ASSESSED, IN_CONSULTATION, COMPLETED, CANCELLED.</summary>
    public string Status { get; set; } = "REGISTERED";
    public DateTimeOffset ArrivedAt { get; set; } = DateTimeOffset.UtcNow;
    public string ChiefComplaint { get; set; } = default!;
    public string? ClinicalNotes { get; set; }
    public string? Diagnosis { get; set; }
    public string? TreatmentPlan { get; set; }
    /// <summary>Set by the clinician at completion: RETURNED_TO_WORK, REST_AT_CENTRE, SENT_HOME, REFERRED, OTHER.</summary>
    public string? Outcome { get; set; }
    public Guid? AppointmentId { get; set; }
    public Guid? EmergencyId { get; set; }
    public Guid? FollowUpId { get; set; }
    public Guid? RegisteredByUserId { get; set; }
    public string RegisteredByEmail { get; set; } = default!;
    public Guid? ClinicianUserId { get; set; }
    public string? ClinicianEmail { get; set; }
    public DateTimeOffset? ConsultationStartedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public string? CancelReason { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public uint Version { get; set; }
}

/// <summary>Vital signs and triage taken during a visit. Append-only: a correction is a new assessment.</summary>
public class ClinicalAssessment
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid FactoryId { get; set; }
    public Guid VisitId { get; set; }
    public Guid WorkerId { get; set; }
    public decimal? TemperatureC { get; set; }
    public int? PulseBpm { get; set; }
    public int? SystolicBp { get; set; }
    public int? DiastolicBp { get; set; }
    public int? RespiratoryRate { get; set; }
    public int? SpO2 { get; set; }
    public decimal? WeightKg { get; set; }
    public decimal? HeightCm { get; set; }
    public int? PainScore { get; set; }
    /// <summary>ROUTINE, URGENT, EMERGENCY.</summary>
    public string Triage { get; set; } = "ROUTINE";
    public string? Notes { get; set; }
    public DateTimeOffset RecordedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? RecordedByUserId { get; set; }
    public string RecordedByEmail { get; set; } = default!;
}

/// <summary>A prescription. Drafts can be prepared by clinical staff; only a prescriber finalises one, and only finalised prescriptions are dispensed.</summary>
public class Prescription
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Reference { get; set; } = default!;
    public Guid FactoryId { get; set; }
    public Guid WorkerId { get; set; }
    public Guid? VisitId { get; set; }
    /// <summary>DRAFT, FINALIZED, PARTIALLY_DISPENSED, DISPENSED, CANCELLED.</summary>
    public string Status { get; set; } = "DRAFT";
    public string? Notes { get; set; }
    public Guid? CreatedByUserId { get; set; }
    public string CreatedByEmail { get; set; } = default!;
    public Guid? PrescriberUserId { get; set; }
    public string? PrescriberEmail { get; set; }
    public DateTimeOffset? FinalizedAt { get; set; }
    public DateTimeOffset? CancelledAt { get; set; }
    public string? CancelReason { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public uint Version { get; set; }
    public List<PrescriptionItem> Items { get; set; } = new();
}

public class PrescriptionItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid PrescriptionId { get; set; }
    public int Position { get; set; }
    /// <summary>The catalogue medicine; null for a medicine the store doesn't keep (bought outside).</summary>
    public Guid? MedicineId { get; set; }
    public string MedicineName { get; set; } = default!;
    public string Dose { get; set; } = default!;
    /// <summary>e.g. 1+0+1, twice daily, as needed.</summary>
    public string Frequency { get; set; } = default!;
    public int DurationDays { get; set; }
    /// <summary>Units to dispense (in the medicine's unit).</summary>
    public decimal Quantity { get; set; }
    public string? Instructions { get; set; }
    public decimal DispensedQuantity { get; set; }
}

/// <summary>An appointment with the medical centre, requested by the worker or booked by staff.</summary>
public class MedicalAppointment
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid FactoryId { get; set; }
    public Guid WorkerId { get; set; }
    /// <summary>CONSULTATION, FOLLOW_UP, CHECKUP, ASSISTANCE.</summary>
    public string Kind { get; set; } = "CONSULTATION";
    public string Reason { get; set; } = default!;
    /// <summary>REQUESTED, SCHEDULED, CHECKED_IN, COMPLETED, CANCELLED, NO_SHOW.</summary>
    public string Status { get; set; } = "REQUESTED";
    public DateOnly? PreferredDate { get; set; }
    public DateTimeOffset? ScheduledAt { get; set; }
    public int DurationMinutes { get; set; } = 15;
    public Guid? ClinicianUserId { get; set; }
    public string? ClinicianEmail { get; set; }
    public bool RequestedBySelf { get; set; }
    public Guid? RequestedByUserId { get; set; }
    public string RequestedByEmail { get; set; } = default!;
    public int RescheduleCount { get; set; }
    public string? CancelReason { get; set; }
    public Guid? VisitId { get; set; }
    public Guid? FollowUpId { get; set; }
    public DateTimeOffset? ReminderSentAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public uint Version { get; set; }
}

/// <summary>A medical emergency on the factory floor. Severity is classified only by medical responders.</summary>
public class EmergencyIncident
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Reference { get; set; } = default!;
    public Guid FactoryId { get; set; }
    public Guid? WorkerId { get; set; }
    /// <summary>When the person isn't identified yet (e.g. "visitor, female, about 30").</summary>
    public string? PersonDescription { get; set; }
    public string? LineId { get; set; }
    public string Location { get; set; } = default!;
    /// <summary>INJURY, FAINTING, BURN, CHEMICAL, BREATHING, CHEST_PAIN, ELECTRIC_SHOCK, BLEEDING, HEAT_STROKE, OTHER.</summary>
    public string EmergencyType { get; set; } = default!;
    public string? Description { get; set; }
    /// <summary>Null until a responder classifies it: MINOR, MODERATE, SEVERE, CRITICAL.</summary>
    public string? Severity { get; set; }
    /// <summary>REPORTED, ACKNOWLEDGED, RESPONDING, ON_SCENE, TREATED_ON_SITE, TRANSFERRED, CLOSED, CANCELLED.</summary>
    public string Status { get; set; } = "REPORTED";
    public DateTimeOffset ReportedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? ReportedByUserId { get; set; }
    public string ReportedByEmail { get; set; } = default!;
    public string? ReporterPhone { get; set; }
    public Guid? ResponderUserId { get; set; }
    public string? ResponderEmail { get; set; }
    public DateTimeOffset? AcknowledgedAt { get; set; }
    public DateTimeOffset? OnSceneAt { get; set; }
    public DateTimeOffset? ClosedAt { get; set; }
    public string? FirstAidGiven { get; set; }
    public string? ClosureNote { get; set; }
    public Guid? VisitId { get; set; }
    public Guid? ReferralId { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public uint Version { get; set; }
}

/// <summary>One step of an emergency's timeline. Append-only.</summary>
public class EmergencyEvent
{
    public long Id { get; set; }
    public Guid EmergencyId { get; set; }
    public Guid FactoryId { get; set; }
    public DateTimeOffset At { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>REPORTED, ACKNOWLEDGED, SEVERITY, STATUS, NOTE, REFERRAL, VISIT, CLOSED, CANCELLED.</summary>
    public string Kind { get; set; } = default!;
    public string? FromStatus { get; set; }
    public string? ToStatus { get; set; }
    public string? Note { get; set; }
    public Guid? ActorUserId { get; set; }
    public string ActorEmail { get; set; } = default!;
}

/// <summary>A medicine of the factory's medical-store catalogue.</summary>
public class Medicine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid FactoryId { get; set; }
    /// <summary>Short code, upper case, unique within the factory (e.g. <c>PCM-500</c>).</summary>
    public string Code { get; set; } = default!;
    public string GenericName { get; set; } = default!;
    public string? BrandName { get; set; }
    public string? Strength { get; set; }
    /// <summary>TABLET, CAPSULE, SYRUP, SUSPENSION, INJECTION, OINTMENT, CREAM, DROPS, INHALER, SACHET, SOLUTION, DRESSING, OTHER.</summary>
    public string Form { get; set; } = "TABLET";
    /// <summary>Free category, e.g. Analgesic, Antacid, Antibiotic, ORS, First aid.</summary>
    public string Category { get; set; } = default!;
    /// <summary>Unit counted in stock: tablet, capsule, bottle, sachet, tube, piece.</summary>
    public string Unit { get; set; } = default!;
    public decimal MinimumStock { get; set; }
    public bool IsActive { get; set; } = true;
    public string? Notes { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public uint Version { get; set; }
}

/// <summary>One received batch of a medicine, with its expiry and what is left of it.</summary>
public class MedicineBatch
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid FactoryId { get; set; }
    public Guid MedicineId { get; set; }
    public string BatchNumber { get; set; } = default!;
    public DateOnly ExpiryDate { get; set; }
    public string? Supplier { get; set; }
    public decimal? UnitCost { get; set; }
    public decimal ReceivedQuantity { get; set; }
    public decimal QuantityOnHand { get; set; }
    public DateOnly ReceivedOn { get; set; }
    public string ReceivedByEmail { get; set; } = default!;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public uint Version { get; set; }
}

/// <summary>One movement of medicine stock. Append-only: the stock ledger.</summary>
public class MedicalStockTransaction
{
    public long Id { get; set; }
    public Guid FactoryId { get; set; }
    public Guid MedicineId { get; set; }
    public Guid BatchId { get; set; }
    /// <summary>RECEIPT, DISPENSE, ADJUST_IN, ADJUST_OUT, EXPIRED_WRITE_OFF.</summary>
    public string Kind { get; set; } = default!;
    /// <summary>Signed: positive in, negative out.</summary>
    public decimal Quantity { get; set; }
    public decimal BatchBalanceAfter { get; set; }
    public string? Reason { get; set; }
    public Guid? DispensationId { get; set; }
    public DateTimeOffset At { get; set; } = DateTimeOffset.UtcNow;
    public Guid? ActorUserId { get; set; }
    public string ActorEmail { get; set; } = default!;
}

/// <summary>Medicine handed to a worker against one prescription line, from one batch.</summary>
public class MedicineDispensation
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid FactoryId { get; set; }
    public Guid PrescriptionId { get; set; }
    public Guid PrescriptionItemId { get; set; }
    public Guid WorkerId { get; set; }
    public Guid MedicineId { get; set; }
    public Guid BatchId { get; set; }
    public decimal Quantity { get; set; }
    public DateTimeOffset DispensedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? DispensedByUserId { get; set; }
    public string DispensedByEmail { get; set; } = default!;
    public string? Note { get; set; }
}

/// <summary>A health checkup campaign (e.g. the annual checkup of the sewing department).</summary>
public class HealthCheckupCampaign
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid FactoryId { get; set; }
    public string Title { get; set; } = default!;
    /// <summary>GENERAL, BP_SCREENING, EYE, ANAEMIA, WOMEN_HEALTH, DENTAL, HEARING, OTHER.</summary>
    public string Kind { get; set; } = "GENERAL";
    public string? Description { get; set; }
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    /// <summary>PLANNED, IN_PROGRESS, COMPLETED, CANCELLED.</summary>
    public string Status { get; set; } = "PLANNED";
    public string CreatedByEmail { get; set; } = default!;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? CompletedAt { get; set; }
    public uint Version { get; set; }
}

/// <summary>One worker's checkup within a campaign: scheduling, measurements and the doctor's review.</summary>
public class HealthCheckupRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CampaignId { get; set; }
    public Guid FactoryId { get; set; }
    public Guid WorkerId { get; set; }
    public DateOnly ScheduledOn { get; set; }
    /// <summary>SCHEDULED, MEASURED, REVIEWED, ABSENT.</summary>
    public string Status { get; set; } = "SCHEDULED";
    public int? SystolicBp { get; set; }
    public int? DiastolicBp { get; set; }
    public int? PulseBpm { get; set; }
    public decimal? TemperatureC { get; set; }
    public decimal? HeightCm { get; set; }
    public decimal? WeightKg { get; set; }
    /// <summary>Calculated by the server from height and weight.</summary>
    public decimal? Bmi { get; set; }
    public string? VisionLeft { get; set; }
    public string? VisionRight { get; set; }
    public decimal? HemoglobinGdl { get; set; }
    public decimal? BloodSugarMmol { get; set; }
    public string? ExaminationFindings { get; set; }
    public DateTimeOffset? MeasuredAt { get; set; }
    public string? MeasuredByEmail { get; set; }
    /// <summary>Set by the reviewing doctor: NORMAL, NEEDS_FOLLOW_UP, REFER.</summary>
    public string? Result { get; set; }
    public string? ReviewNote { get; set; }
    public DateTimeOffset? ReviewedAt { get; set; }
    public string? ReviewedByEmail { get; set; }
    public Guid? FollowUpId { get; set; }
    public uint Version { get; set; }
}

/// <summary>Something to check again with a worker by a date (after a visit, checkup, emergency, referral or injury).</summary>
public class MedicalFollowUp
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid FactoryId { get; set; }
    public Guid WorkerId { get; set; }
    /// <summary>VISIT, CHECKUP, EMERGENCY, REFERRAL, OCCUPATIONAL, OTHER.</summary>
    public string SourceType { get; set; } = "OTHER";
    public Guid? SourceId { get; set; }
    public DateOnly DueDate { get; set; }
    public string Reason { get; set; } = default!;
    /// <summary>PENDING, SCHEDULED, DONE, MISSED, CANCELLED.</summary>
    public string Status { get; set; } = "PENDING";
    public Guid? AppointmentId { get; set; }
    public Guid? CompletedVisitId { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public string? Note { get; set; }
    public string CreatedByEmail { get; set; } = default!;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public uint Version { get; set; }
}

/// <summary>A hospital or clinic the factory refers workers to.</summary>
public class Hospital
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid FactoryId { get; set; }
    public string Name { get; set; } = default!;
    /// <summary>GOVERNMENT, PRIVATE, NGO, SPECIALIST.</summary>
    public string Kind { get; set; } = "GOVERNMENT";
    public string? Address { get; set; }
    public string? Phone { get; set; }
    public string? EmergencyPhone { get; set; }
    public decimal? DistanceKm { get; set; }
    public string? Services { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public uint Version { get; set; }
}

/// <summary>A referral of a worker to a hospital, decided by a clinician and arranged by the referral coordinator.</summary>
public class HospitalReferral
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Reference { get; set; } = default!;
    public Guid FactoryId { get; set; }
    public Guid WorkerId { get; set; }
    public Guid HospitalId { get; set; }
    public Guid? VisitId { get; set; }
    public Guid? EmergencyId { get; set; }
    /// <summary>ROUTINE, URGENT, EMERGENCY.</summary>
    public string Urgency { get; set; } = "ROUTINE";
    /// <summary>Why the worker is referred, written for the hospital.</summary>
    public string Reason { get; set; } = default!;
    public string? ClinicalSummary { get; set; }
    /// <summary>REQUESTED, ARRANGED, AT_HOSPITAL, ADMITTED, RETURNED, CLOSED, CANCELLED.</summary>
    public string Status { get; set; } = "REQUESTED";
    public string? Transport { get; set; }
    public string? Escort { get; set; }
    public DateTimeOffset? AppointmentAt { get; set; }
    public DateOnly? HospitalVisitDate { get; set; }
    public string? HospitalFindings { get; set; }
    public string? Outcome { get; set; }
    public Guid? FollowUpId { get; set; }
    public Guid? ReferredByUserId { get; set; }
    public string ReferredByEmail { get; set; } = default!;
    public string? CoordinatorEmail { get; set; }
    public DateTimeOffset? ClosedAt { get; set; }
    public string? CancelReason { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public uint Version { get; set; }
}

/// <summary>A medical document: generated from medical records (registers, summaries, forms, reports) or uploaded (e.g. a hospital discharge paper). Stored privately.</summary>
public class MedicalDocument
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Reference { get; set; } = default!;
    public Guid FactoryId { get; set; }
    /// <summary>A code of MedicalDocumentTypes, or ATTACHMENT for an upload.</summary>
    public string Kind { get; set; } = default!;
    public string Title { get; set; } = default!;
    public Guid? WorkerId { get; set; }
    /// <summary>VISIT, PRESCRIPTION, REFERRAL, EMERGENCY, CAMPAIGN, OCCUPATIONAL or null (period documents).</summary>
    public string? SourceType { get; set; }
    public Guid? SourceId { get; set; }
    public DateOnly? PeriodFrom { get; set; }
    public DateOnly? PeriodTo { get; set; }
    /// <summary>DRAFT, SUBMITTED, APPROVED, REJECTED.</summary>
    public string Status { get; set; } = "DRAFT";
    public int CurrentRevision { get; set; } = 1;
    public Guid? CreatedByUserId { get; set; }
    public string CreatedByEmail { get; set; } = default!;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? SubmittedAt { get; set; }
    public Guid? DecidedByUserId { get; set; }
    public string? DecidedByEmail { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
    public string? DecisionNote { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public uint Version { get; set; }
}

/// <summary>One revision of a medical document: the rendered PDF (or uploaded file) and what it was built from. Append-only.</summary>
public class MedicalDocumentRevision
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid DocumentId { get; set; }
    public Guid FactoryId { get; set; }
    public int Number { get; set; }
    /// <summary>The render model (JSON) for generated documents; null for uploads.</summary>
    public string? ContentJson { get; set; }
    public string StorageKey { get; set; } = default!;
    public string ContentType { get; set; } = default!;
    public string FileName { get; set; } = default!;
    public long SizeBytes { get; set; }
    public string Sha256 { get; set; } = default!;
    public string? Note { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? CreatedByUserId { get; set; }
    public string CreatedByEmail { get; set; } = default!;
}

/// <summary>A piece of Bangla-first health education.</summary>
public class HealthAwarenessContent
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid FactoryId { get; set; }
    /// <summary>HYGIENE, NUTRITION, HEAT_STRESS, POSTURE, RESPIRATORY, WOMENS_HEALTH, MENTAL_WELLBEING, FIRST_AID, OTHER.</summary>
    public string Category { get; set; } = default!;
    public string TitleBn { get; set; } = default!;
    public string? TitleEn { get; set; }
    public string BodyBn { get; set; } = default!;
    public string? BodyEn { get; set; }
    public bool IsPublished { get; set; }
    public string CreatedByEmail { get; set; } = default!;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public uint Version { get; set; }
}

/// <summary>An awareness / training session, with attendance and feedback.</summary>
public class HealthAwarenessCampaign
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid FactoryId { get; set; }
    public Guid? ContentId { get; set; }
    public string Title { get; set; } = default!;
    public string Category { get; set; } = default!;
    public DateOnly SessionDate { get; set; }
    public string? Location { get; set; }
    public string? Facilitator { get; set; }
    public Guid? TargetDepartmentId { get; set; }
    /// <summary>PLANNED, HELD, CANCELLED.</summary>
    public string Status { get; set; } = "PLANNED";
    public string? Notes { get; set; }
    public string CreatedByEmail { get; set; } = default!;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public uint Version { get; set; }
}

public class AwarenessParticipation
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CampaignId { get; set; }
    public Guid FactoryId { get; set; }
    public Guid WorkerId { get; set; }
    public bool Attended { get; set; }
    /// <summary>1–5, from the worker.</summary>
    public int? Rating { get; set; }
    public string? Feedback { get; set; }
    public DateTimeOffset RecordedAt { get; set; } = DateTimeOffset.UtcNow;
    public string RecordedByEmail { get; set; } = default!;
}

/// <summary>A workplace injury, accident, exposure or strain complaint, investigated with corrective actions.</summary>
public class OccupationalHealthIncident
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Reference { get; set; } = default!;
    public Guid FactoryId { get; set; }
    public Guid? WorkerId { get; set; }
    /// <summary>INJURY, ACCIDENT, HEAT_EXPOSURE, CHEMICAL_EXPOSURE, NOISE_EXPOSURE, DUST_EXPOSURE, REPETITIVE_STRAIN, NEAR_MISS.</summary>
    public string Kind { get; set; } = default!;
    public DateTimeOffset OccurredAt { get; set; }
    public string? Location { get; set; }
    public string? LineId { get; set; }
    public Guid? DepartmentId { get; set; }
    public string Description { get; set; } = default!;
    public string? BodyPart { get; set; }
    /// <summary>MINOR, MODERATE, SEVERE.</summary>
    public string Severity { get; set; } = "MINOR";
    public int? LostDays { get; set; }
    public decimal? ExposureLevel { get; set; }
    /// <summary>e.g. °C, dB(A), mg/m3, ppm.</summary>
    public string? ExposureUnit { get; set; }
    public string? RootCause { get; set; }
    /// <summary>REPORTED, INVESTIGATING, ACTION_PLANNED, CLOSED.</summary>
    public string Status { get; set; } = "REPORTED";
    public Guid? EmergencyId { get; set; }
    public Guid? VisitId { get; set; }
    public string ReportedByEmail { get; set; } = default!;
    public DateTimeOffset? ClosedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public uint Version { get; set; }
}

public class OccupationalCorrectiveAction
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid IncidentId { get; set; }
    public Guid FactoryId { get; set; }
    public string Action { get; set; } = default!;
    public string? Owner { get; set; }
    public DateOnly? DueDate { get; set; }
    /// <summary>OPEN, DONE.</summary>
    public string Status { get; set; } = "OPEN";
    public DateTimeOffset? DoneAt { get; set; }
    public string? DoneByEmail { get; set; }
    public string CreatedByEmail { get; set; } = default!;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public uint Version { get; set; }
}

/// <summary>A healthcare complaint, assistance request or feedback. An anonymous one stores no worker or account.</summary>
public class HealthcareComplaint
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Reference { get; set; } = default!;
    public Guid FactoryId { get; set; }
    public Guid? WorkerId { get; set; }
    public bool IsAnonymous { get; set; }
    /// <summary>SERVICE_COMPLAINT, MEDICAL_ASSISTANCE, WELFARE_ASSISTANCE, FEEDBACK.</summary>
    public string Kind { get; set; } = default!;
    public string Subject { get; set; } = default!;
    public string Description { get; set; } = default!;
    /// <summary>NORMAL, HIGH.</summary>
    public string Priority { get; set; } = "NORMAL";
    /// <summary>SUBMITTED, ASSIGNED, INVESTIGATING, RESOLVED, CLOSED.</summary>
    public string Status { get; set; } = "SUBMITTED";
    public int EscalationLevel { get; set; }
    public Guid? AssignedToUserId { get; set; }
    public string? AssignedToEmail { get; set; }
    public string? Resolution { get; set; }
    public DateTimeOffset? ResolvedAt { get; set; }
    public int? FeedbackRating { get; set; }
    public string? Feedback { get; set; }
    public DateTimeOffset? ClosedAt { get; set; }
    /// <summary>SELF (the worker, signed in) or STAFF (recorded on the worker's behalf).</summary>
    public string SubmittedVia { get; set; } = "STAFF";
    /// <summary>The account that submitted it; always null for anonymous complaints.</summary>
    public Guid? SubmittedByUserId { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public uint Version { get; set; }
}

/// <summary>One step of a complaint's history. Append-only.</summary>
public class ComplaintUpdate
{
    public long Id { get; set; }
    public Guid ComplaintId { get; set; }
    public Guid FactoryId { get; set; }
    public DateTimeOffset At { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>SUBMITTED, ASSIGNED, NOTE, ESCALATED, STATUS, RESOLVED, FEEDBACK, CLOSED, REOPENED.</summary>
    public string Kind { get; set; } = default!;
    public string? FromStatus { get; set; }
    public string? ToStatus { get; set; }
    public string? Note { get; set; }
    public string ActorEmail { get; set; } = default!;
}

/// <summary>Medical-centre settings of one factory.</summary>
public class MedicalSettings
{
    public Guid FactoryId { get; set; }
    public TimeOnly? ClinicOpensAt { get; set; }
    public TimeOnly? ClinicClosesAt { get; set; }
    public int AppointmentMinutes { get; set; } = 15;
    public int ExpiryAlertDays { get; set; } = 60;
    public string? AmbulancePhone { get; set; }
    public string? MedicalCentrePhone { get; set; }
    public Guid? NearestHospitalId { get; set; }
    /// <summary>The manual procedure staff follow when the system or network is down (shown on the emergency page).</summary>
    public string? EmergencyFallback { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public string? UpdatedByEmail { get; set; }
    public uint Version { get; set; }
}

/// <summary>
/// Who opened or changed which medical record. Append-only, readable only
/// with medical.audit.view. Detail is non-clinical by design (references and
/// state names, never diagnoses).
/// </summary>
public class MedicalAuditLog
{
    public long Id { get; set; }
    public DateTimeOffset OccurredAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid FactoryId { get; set; }
    public Guid? ActorUserId { get; set; }
    public string ActorEmail { get; set; } = default!;
    public string ActorRole { get; set; } = default!;
    /// <summary>e.g. visit.viewed, visit.completed, prescription.finalized, profile.viewed.</summary>
    public string Action { get; set; } = default!;
    public string EntityType { get; set; } = default!;
    public string EntityId { get; set; } = default!;
    public Guid? WorkerId { get; set; }
    public string? FromState { get; set; }
    public string? ToState { get; set; }
    public string? Detail { get; set; }
    public string? TraceId { get; set; }
}
