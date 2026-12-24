using BunonBrain.Application.Access;
using BunonBrain.Application.Dtos.Access;

namespace BunonBrain.Application.Abstractions.Interfaces;

// Medical & worker healthcare: API shapes and services. Clinical fields
// (complaint, notes, diagnosis, treatment, prescriptions, measurements) are
// only ever filled for callers holding a health-private permission; every
// other caller gets counts or the non-clinical parts. See MEDICAL.md.

// ── Shared ────────────────────────────────────────────────────────────────

/// <summary>A worker as the medical centre sees them: directory facts only.</summary>
public sealed record MedWorker(Guid Id, string WorkerCode, string FullName, string? Department, string? LineId, string? Designation, string? Gender, int? Age);

public sealed record MedPage<T>(IReadOnlyList<T> Items, int Page, int PageSize, int Total);

public sealed record MedStaff(Guid UserId, string Email, string? FullName, IReadOnlyList<string> Roles);

/// <summary>Departments and lines of a factory, for medical forms (the general org endpoints need workers/lines permissions).</summary>
public sealed record MedOrgRef(string Id, string Name);
public sealed record MedOrg(Guid FactoryId, IReadOnlyList<MedOrgRef> Departments, IReadOnlyList<MedOrgRef> Lines);

public sealed record MedReasonBody(string? Reason);
public sealed record MedNoteBody(string? Note);

// ── Profiles & consent ───────────────────────────────────────────────────

public sealed record MedProfileListItem(MedWorker Worker, string? BloodGroup, bool HasAllergies, bool HasChronicConditions, DateTimeOffset? LastVisitAt, int Visits);

public sealed record MedConsentDto(Guid Id, string Kind, bool Granted, string? Note, DateTimeOffset RecordedAt, string RecordedByEmail, DateTimeOffset? WithdrawnAt, string? WithdrawnByEmail);

public sealed record MedProfileDto(string? BloodGroup, string? Allergies, string? ChronicConditions, string? CurrentMedications, string? PastHistory, string? Disabilities, string? Notes,
    DateTimeOffset? UpdatedAt, string? UpdatedByEmail, uint Version);

public sealed record MedEmergencyContact(string? Name, string? Phone, string? Relation);

public sealed record MedProfileDetail(MedWorker Worker, Guid FactoryId, MedEmergencyContact EmergencyContact, MedProfileDto Profile, IReadOnlyList<MedConsentDto> Consents,
    IReadOnlyList<MedVisitListItem> Visits, IReadOnlyList<MedPrescriptionListItem> Prescriptions, IReadOnlyList<MedReferralListItem> Referrals,
    IReadOnlyList<MedFollowUpDto> FollowUps, IReadOnlyList<MedCheckupRecordDto> Checkups, IReadOnlyList<MedDocumentListItem> Documents, IReadOnlyList<MedAppointmentDto> Appointments);

public sealed record MedProfileWrite(string? BloodGroup, string? Allergies, string? ChronicConditions, string? CurrentMedications, string? PastHistory, string? Disabilities, string? Notes, uint? ExpectedVersion);

public sealed record MedConsentWrite(string? Kind, bool? Granted, string? Note);

// ── Visits ─────────────────────────────────────────────────────────────────

public sealed record MedVisitListItem(Guid Id, string Reference, Guid FactoryId, MedWorker Worker, string VisitType, string Status, DateTimeOffset ArrivedAt,
    string? ChiefComplaint, string? Triage, string? Outcome, string? ClinicianEmail, DateTimeOffset? CompletedAt);

public sealed record MedAssessmentDto(Guid Id, decimal? TemperatureC, int? PulseBpm, int? SystolicBp, int? DiastolicBp, int? RespiratoryRate, int? SpO2,
    decimal? WeightKg, decimal? HeightCm, int? PainScore, string Triage, string? Notes, DateTimeOffset RecordedAt, string RecordedByEmail);

public sealed record MedVisitDetail(Guid Id, string Reference, Guid FactoryId, MedWorker Worker, string VisitType, string Status, DateTimeOffset ArrivedAt,
    string ChiefComplaint, string? ClinicalNotes, string? Diagnosis, string? TreatmentPlan, string? Outcome,
    string RegisteredByEmail, string? ClinicianEmail, DateTimeOffset? ConsultationStartedAt, DateTimeOffset? CompletedAt, string? CancelReason,
    Guid? AppointmentId, Guid? EmergencyId, string? EmergencyReference, Guid? FollowUpId,
    string? Allergies, string? ChronicConditions, string? CurrentMedications,
    IReadOnlyList<MedAssessmentDto> Assessments, IReadOnlyList<MedPrescriptionListItem> Prescriptions, IReadOnlyList<MedReferralListItem> Referrals,
    IReadOnlyList<MedFollowUpDto> FollowUps, IReadOnlyList<MedDocumentListItem> Documents, uint Version,
    MedVisitCapabilities Can);

public sealed record MedVisitCapabilities(bool Assess, bool Consult, bool Complete, bool Cancel, bool Prescribe, bool DraftPrescription, bool Refer);

public sealed record MedVisitQuery(Guid? FactoryId, string? Status, string? Q, Guid? WorkerId, DateOnly? From, DateOnly? To, int Page, int PageSize);

public sealed record MedVisitCreate(Guid? FactoryId, Guid? WorkerId, string? VisitType, string? ChiefComplaint, Guid? AppointmentId, Guid? EmergencyId, Guid? FollowUpId);

public sealed record MedAssessmentWrite(decimal? TemperatureC, int? PulseBpm, int? SystolicBp, int? DiastolicBp, int? RespiratoryRate, int? SpO2,
    decimal? WeightKg, decimal? HeightCm, int? PainScore, string? Triage, string? Notes);

public sealed record MedConsultationWrite(string? ClinicalNotes, string? Diagnosis, string? TreatmentPlan, uint? ExpectedVersion);

public sealed record MedVisitComplete(string? ClinicalNotes, string? Diagnosis, string? TreatmentPlan, string? Outcome, DateOnly? FollowUpDate, string? FollowUpReason, uint? ExpectedVersion);

// ── Prescriptions ──────────────────────────────────────────────────────────

public sealed record MedPrescriptionListItem(Guid Id, string Reference, Guid FactoryId, MedWorker Worker, string Status, int Items, Guid? VisitId, string? VisitReference,
    string CreatedByEmail, string? PrescriberEmail, DateTimeOffset CreatedAt, DateTimeOffset? FinalizedAt);

public sealed record MedPrescriptionItemDto(Guid Id, int Position, Guid? MedicineId, string MedicineName, string? MedicineUnit, string Dose, string Frequency, int DurationDays,
    decimal Quantity, string? Instructions, decimal DispensedQuantity, decimal? InStock);

public sealed record MedDispensationDto(Guid Id, Guid PrescriptionId, string? PrescriptionReference, Guid PrescriptionItemId, MedWorker? Worker, Guid MedicineId, string MedicineName,
    string BatchNumber, DateOnly ExpiryDate, decimal Quantity, DateTimeOffset DispensedAt, string DispensedByEmail, string? Note);

public sealed record MedPrescriptionDetail(Guid Id, string Reference, Guid FactoryId, MedWorker Worker, string Status, string? Notes, Guid? VisitId, string? VisitReference,
    string CreatedByEmail, string? PrescriberEmail, DateTimeOffset CreatedAt, DateTimeOffset? FinalizedAt, DateTimeOffset? CancelledAt, string? CancelReason,
    string? Allergies, IReadOnlyList<MedPrescriptionItemDto> Items, IReadOnlyList<MedDispensationDto> Dispensations, uint Version, MedPrescriptionCapabilities Can);

public sealed record MedPrescriptionCapabilities(bool Edit, bool Finalize, bool Cancel, bool Dispense);

public sealed record MedPrescriptionItemWrite(Guid? MedicineId, string? MedicineName, string? Dose, string? Frequency, int? DurationDays, decimal? Quantity, string? Instructions);

public sealed record MedPrescriptionWrite(Guid? FactoryId, Guid? WorkerId, Guid? VisitId, string? Notes, IReadOnlyList<MedPrescriptionItemWrite>? Items, uint? ExpectedVersion);

public sealed record MedPrescriptionFinalize(bool? AcknowledgeAllergyWarning, uint? ExpectedVersion);

public sealed record MedDispenseLine(Guid ItemId, decimal Quantity);
public sealed record MedDispenseRequest(IReadOnlyList<MedDispenseLine>? Lines, string? Note, uint? ExpectedVersion);

// ── Appointments & follow-ups ─────────────────────────────────────────────

public sealed record MedAppointmentDto(Guid Id, Guid FactoryId, MedWorker Worker, string Kind, string? Reason, string Status, DateOnly? PreferredDate, DateTimeOffset? ScheduledAt,
    int DurationMinutes, string? ClinicianEmail, bool RequestedBySelf, string RequestedByEmail, int RescheduleCount, string? CancelReason, Guid? VisitId, Guid? FollowUpId,
    DateTimeOffset CreatedAt, uint Version);

public sealed record MedAppointmentQuery(Guid? FactoryId, DateOnly? From, DateOnly? To, string? Status, Guid? WorkerId, int Page, int PageSize);

public sealed record MedAppointmentCreate(Guid? FactoryId, Guid? WorkerId, string? Kind, string? Reason, DateOnly? PreferredDate, DateTimeOffset? ScheduledAt,
    int? DurationMinutes, Guid? ClinicianUserId, Guid? FollowUpId);

public sealed record MedAppointmentSchedule(DateTimeOffset? ScheduledAt, int? DurationMinutes, Guid? ClinicianUserId, uint? ExpectedVersion);

public sealed record MedCheckInResult(MedAppointmentDto Appointment, Guid VisitId, string VisitReference);

public sealed record MedFollowUpDto(Guid Id, Guid FactoryId, MedWorker Worker, string SourceType, Guid? SourceId, string? SourceReference, DateOnly DueDate, string Reason,
    string Status, Guid? AppointmentId, Guid? CompletedVisitId, string? Note, bool Overdue, string CreatedByEmail, DateTimeOffset CreatedAt, uint Version);

/// <param name="From">First due date.</param>
/// <param name="To">Last due date.</param>
public sealed record MedFollowUpQuery(Guid? FactoryId, string? Status, bool DueOnly, Guid? WorkerId, int Page, int PageSize, DateOnly? From = null, DateOnly? To = null);

public sealed record MedFollowUpCreate(Guid? FactoryId, Guid? WorkerId, DateOnly? DueDate, string? Reason, string? SourceType, Guid? SourceId);

public sealed record MedFollowUpStatus(string? Status, string? Note);

// ── Emergencies ───────────────────────────────────────────────────────────

public sealed record MedEmergencyListItem(Guid Id, string Reference, Guid FactoryId, MedWorker? Worker, string? PersonDescription, string? LineId, string Location,
    string EmergencyType, string? Severity, string Status, DateTimeOffset ReportedAt, string ReportedByEmail, string? ResponderEmail, int? MinutesToAcknowledge);

public sealed record MedEmergencyEventDto(long Id, DateTimeOffset At, string Kind, string? FromStatus, string? ToStatus, string? Note, string ActorEmail);

public sealed record MedEmergencyDetail(MedEmergencyListItem Summary, string? Description, string? ReporterPhone, DateTimeOffset? AcknowledgedAt, DateTimeOffset? OnSceneAt,
    DateTimeOffset? ClosedAt, string? FirstAidGiven, string? ClosureNote, Guid? VisitId, string? VisitReference, Guid? ReferralId, string? ReferralReference,
    IReadOnlyList<MedEmergencyEventDto> Timeline, uint Version, MedEmergencyCapabilities Can, MedFallback Fallback);

public sealed record MedEmergencyCapabilities(bool Respond, bool OpenVisit, bool Refer, bool Occupational);

/// <summary>Manual emergency contacts and the fallback procedure, shown even when nothing else loads.</summary>
public sealed record MedFallback(string? AmbulancePhone, string? MedicalCentrePhone, string? NearestHospital, string? NearestHospitalPhone, string? Procedure);

public sealed record MedEmergencyCreate(Guid? FactoryId, Guid? WorkerId, string? PersonDescription, string? LineId, string? Location, string? EmergencyType, string? Description, string? ReporterPhone);

public sealed record MedEmergencyStatusWrite(string? Status, string? Severity, string? Note, string? FirstAidGiven, uint? ExpectedVersion);

public sealed record MedEmergencyClose(string? ClosureNote, DateOnly? FollowUpDate, string? FollowUpReason, uint? ExpectedVersion);

public sealed record MedEmergencyReferral(Guid? HospitalId, string? Urgency, string? Reason, string? Transport, string? Escort);

/// <summary>A live emergency change for the medical team: no clinical text.</summary>
public sealed record MedEmergencyPing(Guid Id, string Reference, Guid FactoryId, string Change, string Status, string? Severity, string EmergencyType, string Location, DateTimeOffset At);

public interface IMedicalPublisher
{
    Task EmergencyAsync(MedEmergencyPing ping, CancellationToken ct);
}

// ── Pharmacy ──────────────────────────────────────────────────────────────

public sealed record MedMedicineDto(Guid Id, Guid FactoryId, string Code, string GenericName, string? BrandName, string? Strength, string Form, string Category, string Unit,
    decimal MinimumStock, bool IsActive, string? Notes, decimal OnHand, DateOnly? NearestExpiry, bool LowStock, int Batches, uint Version);

public sealed record MedMedicineWrite(Guid? FactoryId, string? Code, string? GenericName, string? BrandName, string? Strength, string? Form, string? Category, string? Unit,
    decimal? MinimumStock, bool? IsActive, string? Notes, uint? ExpectedVersion);

public sealed record MedBatchDto(Guid Id, Guid MedicineId, string MedicineCode, string MedicineName, string BatchNumber, DateOnly ExpiryDate, string? Supplier, decimal? UnitCost,
    decimal ReceivedQuantity, decimal QuantityOnHand, DateOnly ReceivedOn, string ReceivedByEmail, int DaysToExpiry);

public sealed record MedReceiveStock(Guid? MedicineId, string? BatchNumber, DateOnly? ExpiryDate, decimal? Quantity, string? Supplier, decimal? UnitCost, DateOnly? ReceivedOn);

public sealed record MedAdjustStock(Guid? BatchId, string? Kind, decimal? Quantity, string? Reason);

public sealed record MedStockTransactionDto(long Id, DateTimeOffset At, Guid MedicineId, string MedicineCode, string MedicineName, string BatchNumber, string Kind,
    decimal Quantity, decimal BatchBalanceAfter, string? Reason, string? PrescriptionReference, string ActorEmail);

public sealed record MedStockAlerts(IReadOnlyList<MedMedicineDto> LowStock, IReadOnlyList<MedBatchDto> Expiring, IReadOnlyList<MedBatchDto> Expired, int ExpiryAlertDays);

// ── Checkups ──────────────────────────────────────────────────────────────

public sealed record MedCampaignDto(Guid Id, Guid FactoryId, string Title, string Kind, string? Description, DateOnly StartDate, DateOnly EndDate, string Status,
    int Scheduled, int Measured, int Reviewed, int Absent, int NeedsFollowUp, string CreatedByEmail, DateTimeOffset CreatedAt, uint Version);

public sealed record MedCampaignWrite(Guid? FactoryId, string? Title, string? Kind, string? Description, DateOnly? StartDate, DateOnly? EndDate, uint? ExpectedVersion);

public sealed record MedCheckupRecordDto(Guid Id, Guid CampaignId, string? CampaignTitle, MedWorker Worker, DateOnly ScheduledOn, string Status,
    int? SystolicBp, int? DiastolicBp, int? PulseBpm, decimal? TemperatureC, decimal? HeightCm, decimal? WeightKg, decimal? Bmi, string? VisionLeft, string? VisionRight,
    decimal? HemoglobinGdl, decimal? BloodSugarMmol, string? ExaminationFindings, DateTimeOffset? MeasuredAt, string? MeasuredByEmail,
    string? Result, string? ReviewNote, DateTimeOffset? ReviewedAt, string? ReviewedByEmail, Guid? FollowUpId, uint Version);

public sealed record MedCampaignDetail(MedCampaignDto Campaign, IReadOnlyList<MedCheckupRecordDto> Records, bool ClinicalVisible);

public sealed record MedCampaignWorkers(IReadOnlyList<Guid>? DepartmentIds, IReadOnlyList<Guid>? WorkerIds, string? LineId, DateOnly? ScheduledOn);

public sealed record MedCheckupMeasure(int? SystolicBp, int? DiastolicBp, int? PulseBpm, decimal? TemperatureC, decimal? HeightCm, decimal? WeightKg,
    string? VisionLeft, string? VisionRight, decimal? HemoglobinGdl, decimal? BloodSugarMmol, string? ExaminationFindings, uint? ExpectedVersion);

public sealed record MedCheckupReview(string? Result, string? ReviewNote, DateOnly? FollowUpDate, uint? ExpectedVersion);

// ── Referrals ─────────────────────────────────────────────────────────────

public sealed record MedHospitalDto(Guid Id, Guid FactoryId, string Name, string Kind, string? Address, string? Phone, string? EmergencyPhone, decimal? DistanceKm,
    string? Services, bool IsActive, uint Version);

public sealed record MedHospitalWrite(Guid? FactoryId, string? Name, string? Kind, string? Address, string? Phone, string? EmergencyPhone, decimal? DistanceKm, string? Services,
    bool? IsActive, uint? ExpectedVersion);

public sealed record MedReferralListItem(Guid Id, string Reference, Guid FactoryId, MedWorker Worker, string HospitalName, string Urgency, string Status,
    DateTimeOffset CreatedAt, DateTimeOffset? AppointmentAt, string ReferredByEmail);

public sealed record MedReferralDetail(MedReferralListItem Summary, Guid HospitalId, MedHospitalDto? Hospital, string Reason, string? ClinicalSummary, string? Transport, string? Escort,
    DateOnly? HospitalVisitDate, string? HospitalFindings, string? Outcome, Guid? VisitId, string? VisitReference, Guid? EmergencyId, string? EmergencyReference,
    Guid? FollowUpId, string? CoordinatorEmail, DateTimeOffset? ClosedAt, string? CancelReason, IReadOnlyList<MedDocumentListItem> Documents, uint Version,
    MedReferralCapabilities Can);

public sealed record MedReferralCapabilities(bool Coordinate, bool Cancel);

public sealed record MedReferralCreate(Guid? FactoryId, Guid? WorkerId, Guid? HospitalId, Guid? VisitId, Guid? EmergencyId, string? Urgency, string? Reason, string? ClinicalSummary);

public sealed record MedReferralUpdate(string? Status, string? Transport, string? Escort, DateTimeOffset? AppointmentAt, DateOnly? HospitalVisitDate, string? HospitalFindings,
    string? Outcome, DateOnly? FollowUpDate, string? FollowUpReason, uint? ExpectedVersion);

// ── Documents ─────────────────────────────────────────────────────────────

public sealed record MedDocumentTypeDto(string Code, string Name, string Description, string Source, bool Period, bool CanCreate);

public sealed record MedDocumentListItem(Guid Id, string Reference, Guid FactoryId, string Kind, string KindName, string Title, MedWorker? Worker, string? SourceType, Guid? SourceId,
    DateOnly? PeriodFrom, DateOnly? PeriodTo, string Status, int CurrentRevision, string CreatedByEmail, DateTimeOffset CreatedAt, string? DecidedByEmail, DateTimeOffset? DecidedAt);

public sealed record MedDocumentRevisionDto(Guid Id, int Number, string FileName, string ContentType, long SizeBytes, string Sha256, string? Note, DateTimeOffset CreatedAt, string CreatedByEmail);

public sealed record MedDocumentHistoryDto(DateTimeOffset At, string Action, string ActorEmail, string? FromState, string? ToState, string? Detail);

public sealed record MedDocumentDetail(MedDocumentListItem Document, string? DecisionNote, IReadOnlyList<MedDocumentRevisionDto> Revisions, IReadOnlyList<MedDocumentHistoryDto> History,
    uint Version, MedDocumentCapabilities Can);

public sealed record MedDocumentCapabilities(bool Regenerate, bool Submit, bool Approve);

public sealed record MedDocumentGenerate(Guid? FactoryId, string? Kind, Guid? SourceId, DateOnly? From, DateOnly? To);

public sealed record MedDocumentQuery(Guid? FactoryId, string? Kind, string? Status, Guid? WorkerId, string? SourceType, Guid? SourceId, int Page, int PageSize,
    DateOnly? From = null, DateOnly? To = null);

public sealed record MedDocumentUpload(Guid? FactoryId, Guid? WorkerId, string? SourceType, Guid? SourceId, string? Title, string FileName, byte[] Content);

public sealed record MedFile(Stream Content, string ContentType, string FileName);

// ── Awareness & complaints ────────────────────────────────────────────────

public sealed record MedAwarenessContentDto(Guid Id, Guid FactoryId, string Category, string TitleBn, string? TitleEn, string BodyBn, string? BodyEn, bool IsPublished,
    string CreatedByEmail, DateTimeOffset UpdatedAt, uint Version);

public sealed record MedAwarenessContentWrite(Guid? FactoryId, string? Category, string? TitleBn, string? TitleEn, string? BodyBn, string? BodyEn, bool? IsPublished, uint? ExpectedVersion);

public sealed record MedAwarenessCampaignDto(Guid Id, Guid FactoryId, Guid? ContentId, string? ContentTitle, string Title, string Category, DateOnly SessionDate, string? Location,
    string? Facilitator, Guid? TargetDepartmentId, string? TargetDepartment, string Status, string? Notes, int Participants, int Attended, decimal? AverageRating, uint Version);

public sealed record MedAwarenessCampaignWrite(Guid? FactoryId, Guid? ContentId, string? Title, string? Category, DateOnly? SessionDate, string? Location, string? Facilitator,
    Guid? TargetDepartmentId, string? Notes, string? Status, uint? ExpectedVersion);

public sealed record MedParticipationDto(Guid Id, MedWorker Worker, bool Attended, int? Rating, string? Feedback, DateTimeOffset RecordedAt);

public sealed record MedAwarenessCampaignDetail(MedAwarenessCampaignDto Campaign, MedAwarenessContentDto? Content, IReadOnlyList<MedParticipationDto> Participants);

public sealed record MedAttendanceWrite(IReadOnlyList<Guid>? WorkerIds, Guid? DepartmentId, bool? Attended);

public sealed record MedFeedbackWrite(int? Rating, string? Feedback);

public sealed record MedComplaintListItem(Guid Id, string Reference, Guid FactoryId, MedWorker? Worker, bool IsAnonymous, string Kind, string Subject, string Priority, string Status,
    int EscalationLevel, string? AssignedToEmail, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

public sealed record MedComplaintUpdateDto(long Id, DateTimeOffset At, string Kind, string? FromStatus, string? ToStatus, string? Note, string ActorEmail);

public sealed record MedComplaintDetail(MedComplaintListItem Summary, string Description, string SubmittedVia, string? Resolution, DateTimeOffset? ResolvedAt,
    int? FeedbackRating, string? Feedback, DateTimeOffset? ClosedAt, IReadOnlyList<MedComplaintUpdateDto> Updates, uint Version);

public sealed record MedComplaintCreate(Guid? FactoryId, Guid? WorkerId, bool? Anonymous, string? Kind, string? Subject, string? Description, string? Priority);

public sealed record MedComplaintAction(string? Action, Guid? AssigneeUserId, string? Status, string? Note, string? Resolution, uint? ExpectedVersion);

// ── Occupational health ───────────────────────────────────────────────────

public sealed record MedOccupationalListItem(Guid Id, string Reference, Guid FactoryId, MedWorker? Worker, string Kind, DateTimeOffset OccurredAt, string? Location, string? LineId,
    string? Department, string Severity, string Status, int? LostDays, int OpenActions);

public sealed record MedCorrectiveActionDto(Guid Id, string Action, string? Owner, DateOnly? DueDate, string Status, bool Overdue, DateTimeOffset? DoneAt, string? DoneByEmail, string CreatedByEmail, uint Version);

public sealed record MedOccupationalDetail(MedOccupationalListItem Summary, Guid? DepartmentId, string Description, string? BodyPart, decimal? ExposureLevel, string? ExposureUnit, string? RootCause,
    Guid? EmergencyId, string? EmergencyReference, Guid? VisitId, string? VisitReference, string ReportedByEmail, DateTimeOffset? ClosedAt,
    IReadOnlyList<MedCorrectiveActionDto> Actions, IReadOnlyList<MedDocumentListItem> Documents, uint Version);

public sealed record MedOccupationalWrite(Guid? FactoryId, Guid? WorkerId, string? Kind, DateTimeOffset? OccurredAt, string? Location, string? LineId, Guid? DepartmentId,
    string? Description, string? BodyPart, string? Severity, int? LostDays, decimal? ExposureLevel, string? ExposureUnit, string? RootCause, string? Status,
    Guid? EmergencyId, Guid? VisitId, uint? ExpectedVersion);

public sealed record MedCorrectiveActionWrite(string? Action, string? Owner, DateOnly? DueDate);

public sealed record MedTrendRow(string Period, string Key, int Count);

public sealed record MedOccupationalTrends(IReadOnlyList<MedTrendRow> ByMonthAndKind, IReadOnlyList<MedTrendRow> ByDepartment, IReadOnlyList<MedTrendRow> BySeverity,
    int LostDays, int OpenActions, int OverdueActions, int SuppressedBelow);

// ── Dashboard, reports, audit, settings, self-service ─────────────────────

public sealed record MedCount(string Key, int Count);

public sealed record MedDayCount(DateOnly Day, int Count);

public sealed record MedActivity(DateTimeOffset At, string Action, string EntityType, string EntityId, string? Reference, string ActorEmail, string? ToState);

public sealed record MedDashboard(Guid FactoryId, DateOnly Today,
    int VisitsToday, int VisitsThisMonth, int ConsultationsToday, int PendingAppointments, int AppointmentsToday, int ActiveEmergencies, int EmergenciesThisMonth,
    int FollowUpsDue, int LowStock, int ExpiringSoon, int UpcomingCheckups, int OpenReferrals, int OpenComplaints, int OpenOccupational,
    IReadOnlyList<MedDayCount> VisitsByDay, IReadOnlyList<MedCount> VisitsByOutcome, IReadOnlyList<MedCount> ReferralsByStatus,
    IReadOnlyList<MedEmergencyListItem>? Emergencies, IReadOnlyList<MedAppointmentDto>? TodaysAppointments, IReadOnlyList<MedFollowUpDto>? DueFollowUps,
    MedStockAlerts? Stock, IReadOnlyList<MedCampaignDto>? Campaigns, IReadOnlyList<MedActivity>? RecentActivity, MedFallback Fallback);

public sealed record MedReport(Guid FactoryId, string Period, DateOnly From, DateOnly To, int SuppressedBelow,
    int Visits, IReadOnlyList<MedCount> VisitsByType, IReadOnlyList<MedCount> VisitsByOutcome, IReadOnlyList<MedDayCount> VisitsByDay, IReadOnlyList<MedCount> VisitsByDepartment,
    int Appointments, IReadOnlyList<MedCount> AppointmentsByStatus,
    int Emergencies, IReadOnlyList<MedCount> EmergenciesByType, IReadOnlyList<MedCount> EmergenciesBySeverity, double? AverageMinutesToAcknowledge,
    IReadOnlyList<MedCount> MedicineUse, int LowStockItems, int ExpiredBatches,
    int CheckupsScheduled, int CheckupsMeasured, int CheckupsAbsent, IReadOnlyList<MedCount> CheckupResults,
    int Referrals, IReadOnlyList<MedCount> ReferralsByStatus, IReadOnlyList<MedCount> ReferralsByUrgency,
    int OccupationalIncidents, IReadOnlyList<MedCount> OccupationalByKind, IReadOnlyList<MedCount> OccupationalByDepartment,
    int Complaints, IReadOnlyList<MedCount> ComplaintsByKind, int AwarenessSessions, int AwarenessAttendance);

public sealed record MedAuditEntry(long Id, DateTimeOffset OccurredAt, string ActorEmail, string ActorRole, string Action, string EntityType, string EntityId,
    MedWorker? Worker, string? FromState, string? ToState, string? Detail);

public sealed record MedSettingsDto(Guid FactoryId, string? ClinicOpensAt, string? ClinicClosesAt, int AppointmentMinutes, int ExpiryAlertDays, string? AmbulancePhone,
    string? MedicalCentrePhone, Guid? NearestHospitalId, string? EmergencyFallback, DateTimeOffset? UpdatedAt, string? UpdatedByEmail, uint Version);

public sealed record MedSettingsWrite(Guid? FactoryId, string? ClinicOpensAt, string? ClinicClosesAt, int? AppointmentMinutes, int? ExpiryAlertDays, string? AmbulancePhone,
    string? MedicalCentrePhone, Guid? NearestHospitalId, string? EmergencyFallback, uint? ExpectedVersion);

public sealed record MedSelfPrescriptionItem(string MedicineName, string Dose, string Frequency, int DurationDays, string? Instructions);
public sealed record MedSelfPrescription(Guid Id, string Reference, string Status, DateTimeOffset? FinalizedAt, string? PrescriberEmail, IReadOnlyList<MedSelfPrescriptionItem> Items);

public sealed record MedSelfOverview(MedWorker? Worker, Guid? FactoryId, IReadOnlyList<MedAppointmentDto> Appointments, IReadOnlyList<MedSelfPrescription> Prescriptions,
    IReadOnlyList<MedComplaintListItem> Complaints, IReadOnlyList<MedFollowUpDto> FollowUps, IReadOnlyList<MedAwarenessContentDto> Awareness,
    IReadOnlyList<MedAwarenessCampaignDto> Sessions, MedFallback Fallback);

public sealed record MedSelfAppointment(string? Kind, string? Reason, DateOnly? PreferredDate);
public sealed record MedSelfComplaint(string? Kind, string? Subject, string? Description, bool? Anonymous);
public sealed record MedSelfEmergency(string? Location, string? EmergencyType, string? Description, string? ReporterPhone);

// ── AI administrative assistance (drafts only; never clinical decisions) ──

public sealed record MedAiStatus(bool Configured, string? Provider, string? Model, string? Reason);
public sealed record MedAiVisitSummaryRequest(Guid? VisitId, string? Language);
public sealed record MedAiAwarenessRequest(string? Topic, string? Category, string? Audience);
public sealed record MedAiDraft(string Title, string Body, IReadOnlyList<string> CheckBeforeUse, string Provider, string Model, bool AiGenerated);

// ── Services ──────────────────────────────────────────────────────────────

/// <summary>Worker medical profiles, visits, prescriptions, appointments, follow-ups and the worker's own medical page.</summary>
public interface IMedicalCareService
{
    Task<AccessResult<IReadOnlyList<MedWorker>>> SearchWorkersAsync(AccessContext caller, Guid? factoryId, string? q, CancellationToken ct);
    Task<AccessResult<IReadOnlyList<MedStaff>>> StaffAsync(AccessContext caller, Guid? factoryId, string? kind, CancellationToken ct);
    Task<AccessResult<MedOrg>> OrgAsync(AccessContext caller, Guid? factoryId, CancellationToken ct);

    Task<AccessResult<MedPage<MedProfileListItem>>> ProfilesAsync(AccessContext caller, Guid? factoryId, string? q, int page, int pageSize, CancellationToken ct);
    Task<AccessResult<MedProfileDetail>> ProfileAsync(AccessContext caller, Guid workerId, DateOnly? from, DateOnly? to, string? traceId, CancellationToken ct);
    Task<AccessResult<MedProfileDetail>> SaveProfileAsync(AccessContext caller, Guid workerId, MedProfileWrite body, string? traceId, CancellationToken ct);
    Task<AccessResult<MedConsentDto>> RecordConsentAsync(AccessContext caller, Guid workerId, MedConsentWrite body, string? traceId, CancellationToken ct);
    Task<AccessResult<MedConsentDto>> WithdrawConsentAsync(AccessContext caller, Guid consentId, string? traceId, CancellationToken ct);

    Task<AccessResult<MedPage<MedVisitListItem>>> VisitsAsync(AccessContext caller, MedVisitQuery query, CancellationToken ct);
    Task<AccessResult<MedVisitDetail>> VisitAsync(AccessContext caller, Guid id, string? traceId, CancellationToken ct);
    Task<AccessResult<MedVisitDetail>> CreateVisitAsync(AccessContext caller, MedVisitCreate body, string? traceId, CancellationToken ct);
    Task<AccessResult<MedVisitDetail>> AssessAsync(AccessContext caller, Guid id, MedAssessmentWrite body, string? traceId, CancellationToken ct);
    Task<AccessResult<MedVisitDetail>> ConsultAsync(AccessContext caller, Guid id, MedConsultationWrite body, string? traceId, CancellationToken ct);
    Task<AccessResult<MedVisitDetail>> CompleteVisitAsync(AccessContext caller, Guid id, MedVisitComplete body, string? traceId, CancellationToken ct);
    Task<AccessResult<MedVisitDetail>> CancelVisitAsync(AccessContext caller, Guid id, string? reason, string? traceId, CancellationToken ct);

    Task<AccessResult<MedPage<MedPrescriptionListItem>>> PrescriptionsAsync(AccessContext caller, Guid? factoryId, string? status, Guid? workerId, int page, int pageSize, DateOnly? from, DateOnly? to, CancellationToken ct);
    Task<AccessResult<MedPrescriptionDetail>> PrescriptionAsync(AccessContext caller, Guid id, string? traceId, CancellationToken ct);
    Task<AccessResult<MedPrescriptionDetail>> CreatePrescriptionAsync(AccessContext caller, MedPrescriptionWrite body, string? traceId, CancellationToken ct);
    Task<AccessResult<MedPrescriptionDetail>> UpdatePrescriptionAsync(AccessContext caller, Guid id, MedPrescriptionWrite body, string? traceId, CancellationToken ct);
    Task<AccessResult<MedPrescriptionDetail>> FinalizePrescriptionAsync(AccessContext caller, Guid id, MedPrescriptionFinalize body, string? traceId, CancellationToken ct);
    Task<AccessResult<MedPrescriptionDetail>> CancelPrescriptionAsync(AccessContext caller, Guid id, string? reason, string? traceId, CancellationToken ct);

    Task<AccessResult<MedPage<MedAppointmentDto>>> AppointmentsAsync(AccessContext caller, MedAppointmentQuery query, CancellationToken ct);
    Task<AccessResult<MedAppointmentDto>> CreateAppointmentAsync(AccessContext caller, MedAppointmentCreate body, string? traceId, CancellationToken ct);
    Task<AccessResult<MedAppointmentDto>> ScheduleAppointmentAsync(AccessContext caller, Guid id, MedAppointmentSchedule body, string? traceId, CancellationToken ct);
    Task<AccessResult<MedAppointmentDto>> CancelAppointmentAsync(AccessContext caller, Guid id, string? reason, string? traceId, CancellationToken ct);
    Task<AccessResult<MedAppointmentDto>> NoShowAsync(AccessContext caller, Guid id, string? traceId, CancellationToken ct);
    Task<AccessResult<MedCheckInResult>> CheckInAsync(AccessContext caller, Guid id, string? traceId, CancellationToken ct);

    Task<AccessResult<MedPage<MedFollowUpDto>>> FollowUpsAsync(AccessContext caller, MedFollowUpQuery query, CancellationToken ct);
    Task<AccessResult<MedFollowUpDto>> CreateFollowUpAsync(AccessContext caller, MedFollowUpCreate body, string? traceId, CancellationToken ct);
    Task<AccessResult<MedFollowUpDto>> SetFollowUpStatusAsync(AccessContext caller, Guid id, MedFollowUpStatus body, string? traceId, CancellationToken ct);

    Task<AccessResult<MedSelfOverview>> SelfAsync(AccessContext caller, DateOnly? from, DateOnly? to, CancellationToken ct);
    Task<AccessResult<MedAppointmentDto>> SelfRequestAppointmentAsync(AccessContext caller, MedSelfAppointment body, string? traceId, CancellationToken ct);
    Task<AccessResult<MedAppointmentDto>> SelfCancelAppointmentAsync(AccessContext caller, Guid id, string? traceId, CancellationToken ct);
}

/// <summary>Emergencies (with live notification of the medical team) and hospital referrals.</summary>
public interface IMedicalEmergencyService
{
    Task<AccessResult<MedPage<MedEmergencyListItem>>> EmergenciesAsync(AccessContext caller, Guid? factoryId, string? status, bool activeOnly, int page, int pageSize, DateOnly? from, DateOnly? to, CancellationToken ct);
    Task<AccessResult<MedEmergencyDetail>> EmergencyAsync(AccessContext caller, Guid id, CancellationToken ct);
    Task<AccessResult<MedEmergencyDetail>> ReportAsync(AccessContext caller, MedEmergencyCreate body, string? traceId, CancellationToken ct);
    Task<AccessResult<MedEmergencyDetail>> SelfReportAsync(AccessContext caller, MedSelfEmergency body, string? traceId, CancellationToken ct);
    Task<AccessResult<MedEmergencyDetail>> AcknowledgeAsync(AccessContext caller, Guid id, string? traceId, CancellationToken ct);
    Task<AccessResult<MedEmergencyDetail>> UpdateAsync(AccessContext caller, Guid id, MedEmergencyStatusWrite body, string? traceId, CancellationToken ct);
    Task<AccessResult<MedEmergencyDetail>> NoteAsync(AccessContext caller, Guid id, string? note, string? traceId, CancellationToken ct);
    Task<AccessResult<MedEmergencyDetail>> OpenVisitAsync(AccessContext caller, Guid id, string? traceId, CancellationToken ct);
    Task<AccessResult<MedEmergencyDetail>> ReferAsync(AccessContext caller, Guid id, MedEmergencyReferral body, string? traceId, CancellationToken ct);
    Task<AccessResult<MedEmergencyDetail>> CloseAsync(AccessContext caller, Guid id, MedEmergencyClose body, string? traceId, CancellationToken ct);
    Task<AccessResult<MedEmergencyDetail>> CancelAsync(AccessContext caller, Guid id, string? reason, string? traceId, CancellationToken ct);
    Task<AccessResult<MedFallback>> FallbackAsync(AccessContext caller, Guid? factoryId, CancellationToken ct);

    Task<AccessResult<IReadOnlyList<MedHospitalDto>>> HospitalsAsync(AccessContext caller, Guid? factoryId, bool includeInactive, CancellationToken ct);
    Task<AccessResult<MedHospitalDto>> SaveHospitalAsync(AccessContext caller, Guid? id, MedHospitalWrite body, string? traceId, CancellationToken ct);
    Task<AccessResult<MedPage<MedReferralListItem>>> ReferralsAsync(AccessContext caller, Guid? factoryId, string? status, Guid? workerId, int page, int pageSize, DateOnly? from, DateOnly? to, CancellationToken ct);
    Task<AccessResult<MedReferralDetail>> ReferralAsync(AccessContext caller, Guid id, string? traceId, CancellationToken ct);
    Task<AccessResult<MedReferralDetail>> CreateReferralAsync(AccessContext caller, MedReferralCreate body, string? traceId, CancellationToken ct);
    Task<AccessResult<MedReferralDetail>> UpdateReferralAsync(AccessContext caller, Guid id, MedReferralUpdate body, string? traceId, CancellationToken ct);
    Task<AccessResult<MedReferralDetail>> CancelReferralAsync(AccessContext caller, Guid id, string? reason, string? traceId, CancellationToken ct);
}

/// <summary>Medicine catalogue, batches, receiving, adjustment, dispensing (transactional, earliest expiry first) and alerts.</summary>
public interface IMedicalPharmacyService
{
    Task<AccessResult<IReadOnlyList<MedMedicineDto>>> MedicinesAsync(AccessContext caller, Guid? factoryId, string? q, string? category, bool includeInactive, CancellationToken ct);
    Task<AccessResult<MedMedicineDto>> SaveMedicineAsync(AccessContext caller, Guid? id, MedMedicineWrite body, string? traceId, CancellationToken ct);
    Task<AccessResult<IReadOnlyList<MedBatchDto>>> BatchesAsync(AccessContext caller, Guid? factoryId, Guid? medicineId, bool withStockOnly, CancellationToken ct);
    Task<AccessResult<MedBatchDto>> ReceiveAsync(AccessContext caller, MedReceiveStock body, string? traceId, CancellationToken ct);
    Task<AccessResult<MedBatchDto>> AdjustAsync(AccessContext caller, MedAdjustStock body, string? traceId, CancellationToken ct);
    Task<AccessResult<MedPage<MedStockTransactionDto>>> TransactionsAsync(AccessContext caller, Guid? factoryId, Guid? medicineId, string? kind, int page, int pageSize, DateOnly? from, DateOnly? to, CancellationToken ct);
    Task<AccessResult<MedStockAlerts>> AlertsAsync(AccessContext caller, Guid? factoryId, CancellationToken ct);
    Task<AccessResult<IReadOnlyList<MedPrescriptionDetail>>> DispensingQueueAsync(AccessContext caller, Guid? factoryId, CancellationToken ct);
    Task<AccessResult<MedPrescriptionDetail>> DispenseAsync(AccessContext caller, Guid prescriptionId, MedDispenseRequest body, string? traceId, CancellationToken ct);
    Task<AccessResult<MedPage<MedDispensationDto>>> DispensationsAsync(AccessContext caller, Guid? factoryId, DateOnly? from, DateOnly? to, int page, int pageSize, CancellationToken ct);
}

/// <summary>Health checkup campaigns, scheduling, measurements and doctor review.</summary>
public interface IMedicalCheckupService
{
    Task<AccessResult<IReadOnlyList<MedCampaignDto>>> CampaignsAsync(AccessContext caller, Guid? factoryId, string? status, DateOnly? from, DateOnly? to, CancellationToken ct);
    Task<AccessResult<MedCampaignDetail>> CampaignAsync(AccessContext caller, Guid id, CancellationToken ct);
    Task<AccessResult<MedCampaignDetail>> SaveCampaignAsync(AccessContext caller, Guid? id, MedCampaignWrite body, string? traceId, CancellationToken ct);
    Task<AccessResult<MedCampaignDetail>> SetCampaignStatusAsync(AccessContext caller, Guid id, string? status, string? traceId, CancellationToken ct);
    Task<AccessResult<MedCampaignDetail>> AddWorkersAsync(AccessContext caller, Guid id, MedCampaignWorkers body, string? traceId, CancellationToken ct);
    Task<AccessResult<MedCheckupRecordDto>> MeasureAsync(AccessContext caller, Guid recordId, MedCheckupMeasure body, string? traceId, CancellationToken ct);
    Task<AccessResult<MedCheckupRecordDto>> AbsentAsync(AccessContext caller, Guid recordId, string? traceId, CancellationToken ct);
    Task<AccessResult<MedCheckupRecordDto>> ReviewAsync(AccessContext caller, Guid recordId, MedCheckupReview body, string? traceId, CancellationToken ct);
}

/// <summary>Generated and uploaded medical documents: private storage, revisions, review and approval.</summary>
public interface IMedicalDocumentService
{
    IReadOnlyList<MedDocumentTypeDto> Types(AccessContext caller);
    Task<AccessResult<MedPage<MedDocumentListItem>>> DocumentsAsync(AccessContext caller, MedDocumentQuery query, CancellationToken ct);
    Task<AccessResult<MedDocumentDetail>> DocumentAsync(AccessContext caller, Guid id, string? traceId, CancellationToken ct);
    Task<AccessResult<MedDocumentDetail>> GenerateAsync(AccessContext caller, MedDocumentGenerate body, string? traceId, CancellationToken ct);
    Task<AccessResult<MedDocumentDetail>> UploadAsync(AccessContext caller, MedDocumentUpload body, string? traceId, CancellationToken ct);
    Task<AccessResult<MedDocumentDetail>> RegenerateAsync(AccessContext caller, Guid id, string? traceId, CancellationToken ct);
    Task<AccessResult<MedDocumentDetail>> SubmitAsync(AccessContext caller, Guid id, string? traceId, CancellationToken ct);
    Task<AccessResult<MedDocumentDetail>> DecideAsync(AccessContext caller, Guid id, bool approve, string? note, string? traceId, CancellationToken ct);
    Task<AccessResult<MedFile>> FileAsync(AccessContext caller, Guid id, int? revision, string? traceId, CancellationToken ct);
}

/// <summary>Health awareness, healthcare complaints and occupational health.</summary>
public interface IMedicalWelfareService
{
    Task<AccessResult<IReadOnlyList<MedAwarenessContentDto>>> ContentAsync(AccessContext caller, Guid? factoryId, string? category, CancellationToken ct);
    Task<AccessResult<MedAwarenessContentDto>> SaveContentAsync(AccessContext caller, Guid? id, MedAwarenessContentWrite body, string? traceId, CancellationToken ct);
    Task<AccessResult<IReadOnlyList<MedAwarenessCampaignDto>>> AwarenessCampaignsAsync(AccessContext caller, Guid? factoryId, DateOnly? from, DateOnly? to, CancellationToken ct);
    Task<AccessResult<MedAwarenessCampaignDetail>> AwarenessCampaignAsync(AccessContext caller, Guid id, CancellationToken ct);
    Task<AccessResult<MedAwarenessCampaignDetail>> SaveAwarenessCampaignAsync(AccessContext caller, Guid? id, MedAwarenessCampaignWrite body, string? traceId, CancellationToken ct);
    Task<AccessResult<MedAwarenessCampaignDetail>> RecordAttendanceAsync(AccessContext caller, Guid id, MedAttendanceWrite body, string? traceId, CancellationToken ct);
    Task<AccessResult<MedAwarenessCampaignDetail>> RecordFeedbackAsync(AccessContext caller, Guid participationId, MedFeedbackWrite body, string? traceId, CancellationToken ct);
    Task<AccessResult<MedAwarenessCampaignDto>> SelfFeedbackAsync(AccessContext caller, Guid campaignId, MedFeedbackWrite body, string? traceId, CancellationToken ct);

    Task<AccessResult<MedPage<MedComplaintListItem>>> ComplaintsAsync(AccessContext caller, Guid? factoryId, string? status, string? kind, int page, int pageSize, DateOnly? from, DateOnly? to, CancellationToken ct);
    Task<AccessResult<MedComplaintDetail>> ComplaintAsync(AccessContext caller, Guid id, CancellationToken ct);
    Task<AccessResult<MedComplaintDetail>> CreateComplaintAsync(AccessContext caller, MedComplaintCreate body, string? traceId, CancellationToken ct);
    Task<AccessResult<MedComplaintDetail>> ActOnComplaintAsync(AccessContext caller, Guid id, MedComplaintAction body, string? traceId, CancellationToken ct);
    Task<AccessResult<MedComplaintListItem>> SelfComplaintAsync(AccessContext caller, MedSelfComplaint body, string? traceId, CancellationToken ct);
    Task<AccessResult<MedComplaintListItem>> SelfComplaintFeedbackAsync(AccessContext caller, Guid id, MedFeedbackWrite body, string? traceId, CancellationToken ct);

    Task<AccessResult<MedPage<MedOccupationalListItem>>> OccupationalAsync(AccessContext caller, Guid? factoryId, string? kind, string? status, int page, int pageSize, DateOnly? from, DateOnly? to, CancellationToken ct);
    Task<AccessResult<MedOccupationalDetail>> OccupationalIncidentAsync(AccessContext caller, Guid id, CancellationToken ct);
    Task<AccessResult<MedOccupationalDetail>> SaveOccupationalAsync(AccessContext caller, Guid? id, MedOccupationalWrite body, string? traceId, CancellationToken ct);
    Task<AccessResult<MedOccupationalDetail>> AddCorrectiveActionAsync(AccessContext caller, Guid id, MedCorrectiveActionWrite body, string? traceId, CancellationToken ct);
    Task<AccessResult<MedOccupationalDetail>> CompleteCorrectiveActionAsync(AccessContext caller, Guid actionId, string? traceId, CancellationToken ct);
    Task<AccessResult<MedOccupationalTrends>> OccupationalTrendsAsync(AccessContext caller, Guid? factoryId, int months, CancellationToken ct);
}

/// <summary>Dashboard, anonymised reports, the medical access log, settings and administrative AI drafts.</summary>
public interface IMedicalInsightService
{
    Task<AccessResult<MedDashboard>> DashboardAsync(AccessContext caller, Guid? factoryId, CancellationToken ct);
    Task<AccessResult<MedReport>> ReportAsync(AccessContext caller, Guid? factoryId, string? period, DateOnly? date, CancellationToken ct);
    Task<AccessResult<MedPage<MedAuditEntry>>> AuditAsync(AccessContext caller, Guid? factoryId, Guid? workerId, string? action, int page, int pageSize, DateOnly? from, DateOnly? to, CancellationToken ct);
    Task<AccessResult<MedSettingsDto>> SettingsAsync(AccessContext caller, Guid? factoryId, CancellationToken ct);
    Task<AccessResult<MedSettingsDto>> SaveSettingsAsync(AccessContext caller, MedSettingsWrite body, string? traceId, CancellationToken ct);
    MedAiStatus AiStatus();
    Task<AccessResult<MedAiDraft>> DraftVisitSummaryAsync(AccessContext caller, MedAiVisitSummaryRequest body, string? traceId, CancellationToken ct);
    Task<AccessResult<MedAiDraft>> DraftAwarenessAsync(AccessContext caller, MedAiAwarenessRequest body, string? traceId, CancellationToken ct);
}
