using BunonBrain.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BunonBrain.Infrastructure.Persistence.Configurations;

// Medical & worker healthcare tables (prefix med_). Every table carries
// FactoryId with a restricting FK to factories; person records point at the
// existing workers table. Nothing cascades onto a worker or a factory.
// History tables are made append-only by triggers in the AddMedicalModule
// migration (assessments, emergency events, stock ledger, dispensations,
// complaint updates, document revisions, the medical audit log).

internal static class Med
{
    public static string In(params string[] values) => string.Join(",", values.Select(v => $"'{v}'"));

    public static void Factory<T>(EntityTypeBuilder<T> b) where T : class =>
        b.HasOne<Domain.Entities.Factory>().WithMany().HasForeignKey("FactoryId").OnDelete(DeleteBehavior.Restrict);

    public static void Worker<T>(EntityTypeBuilder<T> b, bool required = true) where T : class =>
        b.HasOne<WorkerProfile>().WithMany().HasForeignKey("WorkerId").IsRequired(required).OnDelete(DeleteBehavior.Restrict);
}

public class MedicalProfileConfiguration : IEntityTypeConfiguration<MedicalProfile>
{
    public void Configure(EntityTypeBuilder<MedicalProfile> b)
    {
        b.ToTable("med_profiles", t => t.HasCheckConstraint("CK_med_profiles_blood_group",
            $"\"BloodGroup\" IS NULL OR \"BloodGroup\" IN ({Med.In("A+", "A-", "B+", "B-", "AB+", "AB-", "O+", "O-")})"));
        b.HasKey(x => x.Id);
        b.Property(x => x.BloodGroup).HasMaxLength(3);
        b.Property(x => x.Allergies).HasMaxLength(2000);
        b.Property(x => x.ChronicConditions).HasMaxLength(2000);
        b.Property(x => x.CurrentMedications).HasMaxLength(2000);
        b.Property(x => x.PastHistory).HasMaxLength(4000);
        b.Property(x => x.Disabilities).HasMaxLength(1000);
        b.Property(x => x.Notes).HasMaxLength(2000);
        b.Property(x => x.UpdatedByEmail).HasMaxLength(256).IsRequired();
        b.Property(x => x.Version).IsRowVersion();
        b.HasIndex(x => x.WorkerId).IsUnique();
        b.HasIndex(x => x.FactoryId);
        Med.Factory(b); Med.Worker(b);
    }
}

public class MedicalConsentConfiguration : IEntityTypeConfiguration<MedicalConsent>
{
    public void Configure(EntityTypeBuilder<MedicalConsent> b)
    {
        b.ToTable("med_consents", t => t.HasCheckConstraint("CK_med_consents_kind", $"\"Kind\" IN ({Med.In("TREATMENT", "DATA_SHARING", "REFERRAL_SHARING", "CHECKUP")})"));
        b.HasKey(x => x.Id);
        b.Property(x => x.Kind).HasMaxLength(24).IsRequired();
        b.Property(x => x.Note).HasMaxLength(500);
        b.Property(x => x.RecordedByEmail).HasMaxLength(256).IsRequired();
        b.Property(x => x.WithdrawnByEmail).HasMaxLength(256);
        b.HasIndex(x => new { x.WorkerId, x.Kind });
        Med.Factory(b); Med.Worker(b);
    }
}

public class MedicalVisitConfiguration : IEntityTypeConfiguration<MedicalVisit>
{
    public void Configure(EntityTypeBuilder<MedicalVisit> b)
    {
        b.ToTable("med_visits", t =>
        {
            t.HasCheckConstraint("CK_med_visits_type", $"\"VisitType\" IN ({Med.In("WALK_IN", "APPOINTMENT", "EMERGENCY", "FOLLOW_UP", "CHECKUP")})");
            t.HasCheckConstraint("CK_med_visits_status", $"\"Status\" IN ({Med.In("REGISTERED", "ASSESSED", "IN_CONSULTATION", "COMPLETED", "CANCELLED")})");
            t.HasCheckConstraint("CK_med_visits_outcome", $"\"Outcome\" IS NULL OR \"Outcome\" IN ({Med.In("RETURNED_TO_WORK", "REST_AT_CENTRE", "SENT_HOME", "REFERRED", "OTHER")})");
            // A completed visit always carries the clinician's diagnosis and outcome.
            t.HasCheckConstraint("CK_med_visits_completed", "\"Status\" <> 'COMPLETED' OR (\"Diagnosis\" IS NOT NULL AND \"Outcome\" IS NOT NULL AND \"ClinicianEmail\" IS NOT NULL)");
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.Reference).HasMaxLength(24).IsRequired();
        b.Property(x => x.VisitType).HasMaxLength(16).IsRequired();
        b.Property(x => x.Status).HasMaxLength(20).IsRequired();
        b.Property(x => x.ChiefComplaint).HasMaxLength(1000).IsRequired();
        b.Property(x => x.ClinicalNotes).HasMaxLength(4000);
        b.Property(x => x.Diagnosis).HasMaxLength(1000);
        b.Property(x => x.TreatmentPlan).HasMaxLength(4000);
        b.Property(x => x.Outcome).HasMaxLength(20);
        b.Property(x => x.RegisteredByEmail).HasMaxLength(256).IsRequired();
        b.Property(x => x.ClinicianEmail).HasMaxLength(256);
        b.Property(x => x.CancelReason).HasMaxLength(500);
        b.Property(x => x.Version).IsRowVersion();
        b.HasIndex(x => x.Reference).IsUnique();
        b.HasIndex(x => new { x.FactoryId, x.ArrivedAt });
        b.HasIndex(x => new { x.FactoryId, x.Status });
        b.HasIndex(x => new { x.WorkerId, x.ArrivedAt });
        Med.Factory(b); Med.Worker(b);
    }
}

public class ClinicalAssessmentConfiguration : IEntityTypeConfiguration<ClinicalAssessment>
{
    public void Configure(EntityTypeBuilder<ClinicalAssessment> b)
    {
        b.ToTable("med_assessments", t =>
        {
            t.HasCheckConstraint("CK_med_assessments_triage", $"\"Triage\" IN ({Med.In("ROUTINE", "URGENT", "EMERGENCY")})");
            t.HasCheckConstraint("CK_med_assessments_ranges",
                "(\"TemperatureC\" IS NULL OR \"TemperatureC\" BETWEEN 30 AND 45) AND (\"PulseBpm\" IS NULL OR \"PulseBpm\" BETWEEN 20 AND 250) " +
                "AND (\"SystolicBp\" IS NULL OR \"SystolicBp\" BETWEEN 50 AND 260) AND (\"DiastolicBp\" IS NULL OR \"DiastolicBp\" BETWEEN 30 AND 160) " +
                "AND (\"SpO2\" IS NULL OR \"SpO2\" BETWEEN 50 AND 100) AND (\"PainScore\" IS NULL OR \"PainScore\" BETWEEN 0 AND 10)");
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.TemperatureC).HasPrecision(4, 1);
        b.Property(x => x.WeightKg).HasPrecision(5, 1);
        b.Property(x => x.HeightCm).HasPrecision(5, 1);
        b.Property(x => x.Triage).HasMaxLength(12).IsRequired();
        b.Property(x => x.Notes).HasMaxLength(2000);
        b.Property(x => x.RecordedByEmail).HasMaxLength(256).IsRequired();
        b.HasIndex(x => new { x.VisitId, x.RecordedAt });
        b.HasOne<MedicalVisit>().WithMany().HasForeignKey(x => x.VisitId).OnDelete(DeleteBehavior.Restrict);
        Med.Factory(b); Med.Worker(b);
    }
}

public class PrescriptionConfiguration : IEntityTypeConfiguration<Prescription>
{
    public void Configure(EntityTypeBuilder<Prescription> b)
    {
        b.ToTable("med_prescriptions", t =>
        {
            t.HasCheckConstraint("CK_med_prescriptions_status", $"\"Status\" IN ({Med.In("DRAFT", "FINALIZED", "PARTIALLY_DISPENSED", "DISPENSED", "CANCELLED")})");
            // Only a prescription signed by a prescriber leaves draft.
            t.HasCheckConstraint("CK_med_prescriptions_signed", "\"Status\" IN ('DRAFT','CANCELLED') OR (\"PrescriberEmail\" IS NOT NULL AND \"FinalizedAt\" IS NOT NULL)");
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.Reference).HasMaxLength(24).IsRequired();
        b.Property(x => x.Status).HasMaxLength(24).IsRequired();
        b.Property(x => x.Notes).HasMaxLength(2000);
        b.Property(x => x.CreatedByEmail).HasMaxLength(256).IsRequired();
        b.Property(x => x.PrescriberEmail).HasMaxLength(256);
        b.Property(x => x.CancelReason).HasMaxLength(500);
        b.Property(x => x.Version).IsRowVersion();
        b.HasIndex(x => x.Reference).IsUnique();
        b.HasIndex(x => new { x.FactoryId, x.Status, x.CreatedAt });
        b.HasIndex(x => x.WorkerId);
        b.HasIndex(x => x.VisitId);
        b.HasOne<MedicalVisit>().WithMany().HasForeignKey(x => x.VisitId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.Items).WithOne().HasForeignKey(i => i.PrescriptionId).OnDelete(DeleteBehavior.Cascade);
        Med.Factory(b); Med.Worker(b);
    }
}

public class PrescriptionItemConfiguration : IEntityTypeConfiguration<PrescriptionItem>
{
    public void Configure(EntityTypeBuilder<PrescriptionItem> b)
    {
        b.ToTable("med_prescription_items", t =>
        {
            t.HasCheckConstraint("CK_med_prescription_items_quantity", "\"Quantity\" > 0 AND \"DurationDays\" BETWEEN 1 AND 365");
            t.HasCheckConstraint("CK_med_prescription_items_dispensed", "\"DispensedQuantity\" >= 0 AND \"DispensedQuantity\" <= \"Quantity\"");
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.MedicineName).HasMaxLength(200).IsRequired();
        b.Property(x => x.Dose).HasMaxLength(60).IsRequired();
        b.Property(x => x.Frequency).HasMaxLength(60).IsRequired();
        b.Property(x => x.Quantity).HasPrecision(12, 2);
        b.Property(x => x.DispensedQuantity).HasPrecision(12, 2);
        b.Property(x => x.Instructions).HasMaxLength(500);
        b.HasIndex(x => new { x.PrescriptionId, x.Position }).IsUnique();
        b.HasOne<Medicine>().WithMany().HasForeignKey(x => x.MedicineId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class MedicalAppointmentConfiguration : IEntityTypeConfiguration<MedicalAppointment>
{
    public void Configure(EntityTypeBuilder<MedicalAppointment> b)
    {
        b.ToTable("med_appointments", t =>
        {
            t.HasCheckConstraint("CK_med_appointments_kind", $"\"Kind\" IN ({Med.In("CONSULTATION", "FOLLOW_UP", "CHECKUP", "ASSISTANCE")})");
            t.HasCheckConstraint("CK_med_appointments_status", $"\"Status\" IN ({Med.In("REQUESTED", "SCHEDULED", "CHECKED_IN", "COMPLETED", "CANCELLED", "NO_SHOW")})");
            t.HasCheckConstraint("CK_med_appointments_scheduled", "\"Status\" IN ('REQUESTED','CANCELLED') OR \"ScheduledAt\" IS NOT NULL");
            t.HasCheckConstraint("CK_med_appointments_duration", "\"DurationMinutes\" BETWEEN 5 AND 240");
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.Kind).HasMaxLength(16).IsRequired();
        b.Property(x => x.Reason).HasMaxLength(500).IsRequired();
        b.Property(x => x.Status).HasMaxLength(16).IsRequired();
        b.Property(x => x.ClinicianEmail).HasMaxLength(256);
        b.Property(x => x.RequestedByEmail).HasMaxLength(256).IsRequired();
        b.Property(x => x.CancelReason).HasMaxLength(500);
        b.Property(x => x.Version).IsRowVersion();
        b.HasIndex(x => new { x.FactoryId, x.ScheduledAt });
        b.HasIndex(x => new { x.FactoryId, x.Status });
        b.HasIndex(x => x.WorkerId);
        Med.Factory(b); Med.Worker(b);
    }
}

public class EmergencyIncidentConfiguration : IEntityTypeConfiguration<EmergencyIncident>
{
    public void Configure(EntityTypeBuilder<EmergencyIncident> b)
    {
        b.ToTable("med_emergencies", t =>
        {
            t.HasCheckConstraint("CK_med_emergencies_type", $"\"EmergencyType\" IN ({Med.In("INJURY", "FAINTING", "BURN", "CHEMICAL", "BREATHING", "CHEST_PAIN", "ELECTRIC_SHOCK", "BLEEDING", "HEAT_STROKE", "OTHER")})");
            t.HasCheckConstraint("CK_med_emergencies_severity", $"\"Severity\" IS NULL OR \"Severity\" IN ({Med.In("MINOR", "MODERATE", "SEVERE", "CRITICAL")})");
            t.HasCheckConstraint("CK_med_emergencies_status", $"\"Status\" IN ({Med.In("REPORTED", "ACKNOWLEDGED", "RESPONDING", "ON_SCENE", "TREATED_ON_SITE", "TRANSFERRED", "CLOSED", "CANCELLED")})");
            t.HasCheckConstraint("CK_med_emergencies_person", "\"WorkerId\" IS NOT NULL OR \"PersonDescription\" IS NOT NULL");
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.Reference).HasMaxLength(24).IsRequired();
        b.Property(x => x.PersonDescription).HasMaxLength(200);
        b.Property(x => x.LineId).HasMaxLength(64);
        b.Property(x => x.Location).HasMaxLength(200).IsRequired();
        b.Property(x => x.EmergencyType).HasMaxLength(20).IsRequired();
        b.Property(x => x.Description).HasMaxLength(1000);
        b.Property(x => x.Severity).HasMaxLength(12);
        b.Property(x => x.Status).HasMaxLength(20).IsRequired();
        b.Property(x => x.ReportedByEmail).HasMaxLength(256).IsRequired();
        b.Property(x => x.ReporterPhone).HasMaxLength(32);
        b.Property(x => x.ResponderEmail).HasMaxLength(256);
        b.Property(x => x.FirstAidGiven).HasMaxLength(2000);
        b.Property(x => x.ClosureNote).HasMaxLength(1000);
        b.Property(x => x.Version).IsRowVersion();
        b.HasIndex(x => x.Reference).IsUnique();
        b.HasIndex(x => new { x.FactoryId, x.Status, x.ReportedAt });
        Med.Factory(b); Med.Worker(b, required: false);
    }
}

public class EmergencyEventConfiguration : IEntityTypeConfiguration<EmergencyEvent>
{
    public void Configure(EntityTypeBuilder<EmergencyEvent> b)
    {
        b.ToTable("med_emergency_events");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).UseIdentityAlwaysColumn();
        b.Property(x => x.Kind).HasMaxLength(16).IsRequired();
        b.Property(x => x.FromStatus).HasMaxLength(20);
        b.Property(x => x.ToStatus).HasMaxLength(20);
        b.Property(x => x.Note).HasMaxLength(1000);
        b.Property(x => x.ActorEmail).HasMaxLength(256).IsRequired();
        b.HasIndex(x => new { x.EmergencyId, x.At });
        b.HasOne<EmergencyIncident>().WithMany().HasForeignKey(x => x.EmergencyId).OnDelete(DeleteBehavior.Restrict);
        Med.Factory(b);
    }
}

public class MedicineConfiguration : IEntityTypeConfiguration<Medicine>
{
    public void Configure(EntityTypeBuilder<Medicine> b)
    {
        b.ToTable("med_medicines", t =>
        {
            t.HasCheckConstraint("CK_med_medicines_form", $"\"Form\" IN ({Med.In("TABLET", "CAPSULE", "SYRUP", "SUSPENSION", "INJECTION", "OINTMENT", "CREAM", "DROPS", "INHALER", "SACHET", "SOLUTION", "DRESSING", "OTHER")})");
            t.HasCheckConstraint("CK_med_medicines_minimum", "\"MinimumStock\" >= 0");
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.Code).HasMaxLength(24).IsRequired();
        b.Property(x => x.GenericName).HasMaxLength(120).IsRequired();
        b.Property(x => x.BrandName).HasMaxLength(120);
        b.Property(x => x.Strength).HasMaxLength(40);
        b.Property(x => x.Form).HasMaxLength(12).IsRequired();
        b.Property(x => x.Category).HasMaxLength(60).IsRequired();
        b.Property(x => x.Unit).HasMaxLength(20).IsRequired();
        b.Property(x => x.MinimumStock).HasPrecision(12, 2);
        b.Property(x => x.Notes).HasMaxLength(500);
        b.Property(x => x.Version).IsRowVersion();
        b.HasIndex(x => new { x.FactoryId, x.Code }).IsUnique();
        Med.Factory(b);
    }
}

public class MedicineBatchConfiguration : IEntityTypeConfiguration<MedicineBatch>
{
    public void Configure(EntityTypeBuilder<MedicineBatch> b)
    {
        b.ToTable("med_medicine_batches", t =>
        {
            // Stock can never go negative, whatever the application does.
            t.HasCheckConstraint("CK_med_medicine_batches_quantities", "\"ReceivedQuantity\" > 0 AND \"QuantityOnHand\" >= 0");
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.BatchNumber).HasMaxLength(40).IsRequired();
        b.Property(x => x.Supplier).HasMaxLength(120);
        b.Property(x => x.UnitCost).HasPrecision(12, 2);
        b.Property(x => x.ReceivedQuantity).HasPrecision(12, 2);
        b.Property(x => x.QuantityOnHand).HasPrecision(12, 2);
        b.Property(x => x.ReceivedByEmail).HasMaxLength(256).IsRequired();
        b.Property(x => x.Version).IsRowVersion();
        b.HasIndex(x => new { x.MedicineId, x.BatchNumber }).IsUnique();
        b.HasIndex(x => new { x.FactoryId, x.ExpiryDate });
        b.HasOne<Medicine>().WithMany().HasForeignKey(x => x.MedicineId).OnDelete(DeleteBehavior.Restrict);
        Med.Factory(b);
    }
}

public class MedicalStockTransactionConfiguration : IEntityTypeConfiguration<MedicalStockTransaction>
{
    public void Configure(EntityTypeBuilder<MedicalStockTransaction> b)
    {
        b.ToTable("med_stock_transactions", t =>
        {
            t.HasCheckConstraint("CK_med_stock_transactions_kind", $"\"Kind\" IN ({Med.In("RECEIPT", "DISPENSE", "ADJUST_IN", "ADJUST_OUT", "EXPIRED_WRITE_OFF")})");
            t.HasCheckConstraint("CK_med_stock_transactions_sign",
                "(\"Kind\" IN ('RECEIPT','ADJUST_IN') AND \"Quantity\" > 0) OR (\"Kind\" IN ('DISPENSE','ADJUST_OUT','EXPIRED_WRITE_OFF') AND \"Quantity\" < 0)");
            t.HasCheckConstraint("CK_med_stock_transactions_balance", "\"BatchBalanceAfter\" >= 0");
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).UseIdentityAlwaysColumn();
        b.Property(x => x.Kind).HasMaxLength(20).IsRequired();
        b.Property(x => x.Quantity).HasPrecision(12, 2);
        b.Property(x => x.BatchBalanceAfter).HasPrecision(12, 2);
        b.Property(x => x.Reason).HasMaxLength(500);
        b.Property(x => x.ActorEmail).HasMaxLength(256).IsRequired();
        b.HasIndex(x => new { x.FactoryId, x.At });
        b.HasIndex(x => new { x.MedicineId, x.At });
        b.HasOne<Medicine>().WithMany().HasForeignKey(x => x.MedicineId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<MedicineBatch>().WithMany().HasForeignKey(x => x.BatchId).OnDelete(DeleteBehavior.Restrict);
        Med.Factory(b);
    }
}

public class MedicineDispensationConfiguration : IEntityTypeConfiguration<MedicineDispensation>
{
    public void Configure(EntityTypeBuilder<MedicineDispensation> b)
    {
        b.ToTable("med_dispensations", t => t.HasCheckConstraint("CK_med_dispensations_quantity", "\"Quantity\" > 0"));
        b.HasKey(x => x.Id);
        b.Property(x => x.Quantity).HasPrecision(12, 2);
        b.Property(x => x.DispensedByEmail).HasMaxLength(256).IsRequired();
        b.Property(x => x.Note).HasMaxLength(500);
        b.HasIndex(x => new { x.FactoryId, x.DispensedAt });
        b.HasIndex(x => x.PrescriptionId);
        b.HasOne<Prescription>().WithMany().HasForeignKey(x => x.PrescriptionId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<PrescriptionItem>().WithMany().HasForeignKey(x => x.PrescriptionItemId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Medicine>().WithMany().HasForeignKey(x => x.MedicineId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<MedicineBatch>().WithMany().HasForeignKey(x => x.BatchId).OnDelete(DeleteBehavior.Restrict);
        Med.Factory(b); Med.Worker(b);
    }
}

public class HealthCheckupCampaignConfiguration : IEntityTypeConfiguration<HealthCheckupCampaign>
{
    public void Configure(EntityTypeBuilder<HealthCheckupCampaign> b)
    {
        b.ToTable("med_checkup_campaigns", t =>
        {
            t.HasCheckConstraint("CK_med_checkup_campaigns_kind", $"\"Kind\" IN ({Med.In("GENERAL", "BP_SCREENING", "EYE", "ANAEMIA", "WOMEN_HEALTH", "DENTAL", "HEARING", "OTHER")})");
            t.HasCheckConstraint("CK_med_checkup_campaigns_status", $"\"Status\" IN ({Med.In("PLANNED", "IN_PROGRESS", "COMPLETED", "CANCELLED")})");
            t.HasCheckConstraint("CK_med_checkup_campaigns_dates", "\"EndDate\" >= \"StartDate\"");
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.Title).HasMaxLength(160).IsRequired();
        b.Property(x => x.Kind).HasMaxLength(16).IsRequired();
        b.Property(x => x.Description).HasMaxLength(2000);
        b.Property(x => x.Status).HasMaxLength(16).IsRequired();
        b.Property(x => x.CreatedByEmail).HasMaxLength(256).IsRequired();
        b.Property(x => x.Version).IsRowVersion();
        b.HasIndex(x => new { x.FactoryId, x.StartDate });
        Med.Factory(b);
    }
}

public class HealthCheckupRecordConfiguration : IEntityTypeConfiguration<HealthCheckupRecord>
{
    public void Configure(EntityTypeBuilder<HealthCheckupRecord> b)
    {
        b.ToTable("med_checkup_records", t =>
        {
            t.HasCheckConstraint("CK_med_checkup_records_status", $"\"Status\" IN ({Med.In("SCHEDULED", "MEASURED", "REVIEWED", "ABSENT")})");
            t.HasCheckConstraint("CK_med_checkup_records_result", $"\"Result\" IS NULL OR \"Result\" IN ({Med.In("NORMAL", "NEEDS_FOLLOW_UP", "REFER")})");
            t.HasCheckConstraint("CK_med_checkup_records_reviewed", "\"Status\" <> 'REVIEWED' OR (\"Result\" IS NOT NULL AND \"ReviewedByEmail\" IS NOT NULL)");
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.Status).HasMaxLength(12).IsRequired();
        b.Property(x => x.TemperatureC).HasPrecision(4, 1);
        b.Property(x => x.HeightCm).HasPrecision(5, 1);
        b.Property(x => x.WeightKg).HasPrecision(5, 1);
        b.Property(x => x.Bmi).HasPrecision(4, 1);
        b.Property(x => x.VisionLeft).HasMaxLength(12);
        b.Property(x => x.VisionRight).HasMaxLength(12);
        b.Property(x => x.HemoglobinGdl).HasPrecision(4, 1);
        b.Property(x => x.BloodSugarMmol).HasPrecision(4, 1);
        b.Property(x => x.ExaminationFindings).HasMaxLength(2000);
        b.Property(x => x.MeasuredByEmail).HasMaxLength(256);
        b.Property(x => x.Result).HasMaxLength(16);
        b.Property(x => x.ReviewNote).HasMaxLength(2000);
        b.Property(x => x.ReviewedByEmail).HasMaxLength(256);
        b.Property(x => x.Version).IsRowVersion();
        b.HasIndex(x => new { x.CampaignId, x.WorkerId }).IsUnique();
        b.HasIndex(x => new { x.FactoryId, x.ScheduledOn });
        b.HasOne<HealthCheckupCampaign>().WithMany().HasForeignKey(x => x.CampaignId).OnDelete(DeleteBehavior.Restrict);
        Med.Factory(b); Med.Worker(b);
    }
}

public class MedicalFollowUpConfiguration : IEntityTypeConfiguration<MedicalFollowUp>
{
    public void Configure(EntityTypeBuilder<MedicalFollowUp> b)
    {
        b.ToTable("med_follow_ups", t =>
        {
            t.HasCheckConstraint("CK_med_follow_ups_source", $"\"SourceType\" IN ({Med.In("VISIT", "CHECKUP", "EMERGENCY", "REFERRAL", "OCCUPATIONAL", "OTHER")})");
            t.HasCheckConstraint("CK_med_follow_ups_status", $"\"Status\" IN ({Med.In("PENDING", "SCHEDULED", "DONE", "MISSED", "CANCELLED")})");
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.SourceType).HasMaxLength(16).IsRequired();
        b.Property(x => x.Reason).HasMaxLength(500).IsRequired();
        b.Property(x => x.Status).HasMaxLength(12).IsRequired();
        b.Property(x => x.Note).HasMaxLength(500);
        b.Property(x => x.CreatedByEmail).HasMaxLength(256).IsRequired();
        b.Property(x => x.Version).IsRowVersion();
        b.HasIndex(x => new { x.FactoryId, x.Status, x.DueDate });
        b.HasIndex(x => x.WorkerId);
        Med.Factory(b); Med.Worker(b);
    }
}

public class HospitalConfiguration : IEntityTypeConfiguration<Hospital>
{
    public void Configure(EntityTypeBuilder<Hospital> b)
    {
        b.ToTable("med_hospitals", t => t.HasCheckConstraint("CK_med_hospitals_kind", $"\"Kind\" IN ({Med.In("GOVERNMENT", "PRIVATE", "NGO", "SPECIALIST")})"));
        b.HasKey(x => x.Id);
        b.Property(x => x.Name).HasMaxLength(160).IsRequired();
        b.Property(x => x.Kind).HasMaxLength(12).IsRequired();
        b.Property(x => x.Address).HasMaxLength(300);
        b.Property(x => x.Phone).HasMaxLength(40);
        b.Property(x => x.EmergencyPhone).HasMaxLength(40);
        b.Property(x => x.DistanceKm).HasPrecision(6, 1);
        b.Property(x => x.Services).HasMaxLength(500);
        b.Property(x => x.Version).IsRowVersion();
        b.HasIndex(x => new { x.FactoryId, x.Name }).IsUnique();
        Med.Factory(b);
    }
}

public class HospitalReferralConfiguration : IEntityTypeConfiguration<HospitalReferral>
{
    public void Configure(EntityTypeBuilder<HospitalReferral> b)
    {
        b.ToTable("med_referrals", t =>
        {
            t.HasCheckConstraint("CK_med_referrals_urgency", $"\"Urgency\" IN ({Med.In("ROUTINE", "URGENT", "EMERGENCY")})");
            t.HasCheckConstraint("CK_med_referrals_status", $"\"Status\" IN ({Med.In("REQUESTED", "ARRANGED", "AT_HOSPITAL", "ADMITTED", "RETURNED", "CLOSED", "CANCELLED")})");
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.Reference).HasMaxLength(24).IsRequired();
        b.Property(x => x.Urgency).HasMaxLength(12).IsRequired();
        b.Property(x => x.Reason).HasMaxLength(1000).IsRequired();
        b.Property(x => x.ClinicalSummary).HasMaxLength(4000);
        b.Property(x => x.Status).HasMaxLength(12).IsRequired();
        b.Property(x => x.Transport).HasMaxLength(120);
        b.Property(x => x.Escort).HasMaxLength(120);
        b.Property(x => x.HospitalFindings).HasMaxLength(4000);
        b.Property(x => x.Outcome).HasMaxLength(1000);
        b.Property(x => x.ReferredByEmail).HasMaxLength(256).IsRequired();
        b.Property(x => x.CoordinatorEmail).HasMaxLength(256);
        b.Property(x => x.CancelReason).HasMaxLength(500);
        b.Property(x => x.Version).IsRowVersion();
        b.HasIndex(x => x.Reference).IsUnique();
        b.HasIndex(x => new { x.FactoryId, x.Status, x.CreatedAt });
        b.HasIndex(x => x.WorkerId);
        b.HasOne<Hospital>().WithMany().HasForeignKey(x => x.HospitalId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<MedicalVisit>().WithMany().HasForeignKey(x => x.VisitId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<EmergencyIncident>().WithMany().HasForeignKey(x => x.EmergencyId).OnDelete(DeleteBehavior.Restrict);
        Med.Factory(b); Med.Worker(b);
    }
}

public class MedicalDocumentConfiguration : IEntityTypeConfiguration<MedicalDocument>
{
    public void Configure(EntityTypeBuilder<MedicalDocument> b)
    {
        b.ToTable("med_documents", t =>
        {
            t.HasCheckConstraint("CK_med_documents_status", $"\"Status\" IN ({Med.In("DRAFT", "SUBMITTED", "APPROVED", "REJECTED")})");
            t.HasCheckConstraint("CK_med_documents_decided", "\"Status\" NOT IN ('APPROVED','REJECTED') OR (\"DecidedByEmail\" IS NOT NULL AND \"DecidedAt\" IS NOT NULL)");
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.Reference).HasMaxLength(24).IsRequired();
        b.Property(x => x.Kind).HasMaxLength(32).IsRequired();
        b.Property(x => x.Title).HasMaxLength(200).IsRequired();
        b.Property(x => x.SourceType).HasMaxLength(16);
        b.Property(x => x.Status).HasMaxLength(12).IsRequired();
        b.Property(x => x.CreatedByEmail).HasMaxLength(256).IsRequired();
        b.Property(x => x.DecidedByEmail).HasMaxLength(256);
        b.Property(x => x.DecisionNote).HasMaxLength(1000);
        b.Property(x => x.Version).IsRowVersion();
        b.HasIndex(x => x.Reference).IsUnique();
        b.HasIndex(x => new { x.FactoryId, x.Kind, x.CreatedAt });
        b.HasIndex(x => x.WorkerId);
        b.HasIndex(x => new { x.SourceType, x.SourceId });
        Med.Factory(b); Med.Worker(b, required: false);
    }
}

public class MedicalDocumentRevisionConfiguration : IEntityTypeConfiguration<MedicalDocumentRevision>
{
    public void Configure(EntityTypeBuilder<MedicalDocumentRevision> b)
    {
        b.ToTable("med_document_revisions");
        b.HasKey(x => x.Id);
        b.Property(x => x.StorageKey).HasMaxLength(300).IsRequired();
        b.Property(x => x.ContentType).HasMaxLength(120).IsRequired();
        b.Property(x => x.FileName).HasMaxLength(255).IsRequired();
        b.Property(x => x.Sha256).HasMaxLength(64).IsRequired();
        b.Property(x => x.Note).HasMaxLength(500);
        b.Property(x => x.CreatedByEmail).HasMaxLength(256).IsRequired();
        b.HasIndex(x => new { x.DocumentId, x.Number }).IsUnique();
        b.HasOne<MedicalDocument>().WithMany().HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.Restrict);
        Med.Factory(b);
    }
}

public class HealthAwarenessContentConfiguration : IEntityTypeConfiguration<HealthAwarenessContent>
{
    public static readonly string[] Categories = { "HYGIENE", "NUTRITION", "HEAT_STRESS", "POSTURE", "RESPIRATORY", "WOMENS_HEALTH", "MENTAL_WELLBEING", "FIRST_AID", "OTHER" };

    public void Configure(EntityTypeBuilder<HealthAwarenessContent> b)
    {
        b.ToTable("med_awareness_content", t => t.HasCheckConstraint("CK_med_awareness_content_category", $"\"Category\" IN ({Med.In(Categories)})"));
        b.HasKey(x => x.Id);
        b.Property(x => x.Category).HasMaxLength(20).IsRequired();
        b.Property(x => x.TitleBn).HasMaxLength(200).IsRequired();
        b.Property(x => x.TitleEn).HasMaxLength(200);
        b.Property(x => x.BodyBn).HasMaxLength(8000).IsRequired();
        b.Property(x => x.BodyEn).HasMaxLength(8000);
        b.Property(x => x.CreatedByEmail).HasMaxLength(256).IsRequired();
        b.Property(x => x.Version).IsRowVersion();
        b.HasIndex(x => new { x.FactoryId, x.Category });
        Med.Factory(b);
    }
}

public class HealthAwarenessCampaignConfiguration : IEntityTypeConfiguration<HealthAwarenessCampaign>
{
    public void Configure(EntityTypeBuilder<HealthAwarenessCampaign> b)
    {
        b.ToTable("med_awareness_campaigns", t =>
        {
            t.HasCheckConstraint("CK_med_awareness_campaigns_category", $"\"Category\" IN ({Med.In(HealthAwarenessContentConfiguration.Categories)})");
            t.HasCheckConstraint("CK_med_awareness_campaigns_status", $"\"Status\" IN ({Med.In("PLANNED", "HELD", "CANCELLED")})");
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.Title).HasMaxLength(200).IsRequired();
        b.Property(x => x.Category).HasMaxLength(20).IsRequired();
        b.Property(x => x.Location).HasMaxLength(120);
        b.Property(x => x.Facilitator).HasMaxLength(120);
        b.Property(x => x.Status).HasMaxLength(12).IsRequired();
        b.Property(x => x.Notes).HasMaxLength(2000);
        b.Property(x => x.CreatedByEmail).HasMaxLength(256).IsRequired();
        b.Property(x => x.Version).IsRowVersion();
        b.HasIndex(x => new { x.FactoryId, x.SessionDate });
        b.HasOne<HealthAwarenessContent>().WithMany().HasForeignKey(x => x.ContentId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Department>().WithMany().HasForeignKey(x => x.TargetDepartmentId).OnDelete(DeleteBehavior.Restrict);
        Med.Factory(b);
    }
}

public class AwarenessParticipationConfiguration : IEntityTypeConfiguration<AwarenessParticipation>
{
    public void Configure(EntityTypeBuilder<AwarenessParticipation> b)
    {
        b.ToTable("med_awareness_participation", t => t.HasCheckConstraint("CK_med_awareness_participation_rating", "\"Rating\" IS NULL OR \"Rating\" BETWEEN 1 AND 5"));
        b.HasKey(x => x.Id);
        b.Property(x => x.Feedback).HasMaxLength(1000);
        b.Property(x => x.RecordedByEmail).HasMaxLength(256).IsRequired();
        b.HasIndex(x => new { x.CampaignId, x.WorkerId }).IsUnique();
        b.HasOne<HealthAwarenessCampaign>().WithMany().HasForeignKey(x => x.CampaignId).OnDelete(DeleteBehavior.Restrict);
        Med.Factory(b); Med.Worker(b);
    }
}

public class OccupationalHealthIncidentConfiguration : IEntityTypeConfiguration<OccupationalHealthIncident>
{
    public void Configure(EntityTypeBuilder<OccupationalHealthIncident> b)
    {
        b.ToTable("med_occupational_incidents", t =>
        {
            t.HasCheckConstraint("CK_med_occupational_incidents_kind", $"\"Kind\" IN ({Med.In("INJURY", "ACCIDENT", "HEAT_EXPOSURE", "CHEMICAL_EXPOSURE", "NOISE_EXPOSURE", "DUST_EXPOSURE", "REPETITIVE_STRAIN", "NEAR_MISS")})");
            t.HasCheckConstraint("CK_med_occupational_incidents_severity", $"\"Severity\" IN ({Med.In("MINOR", "MODERATE", "SEVERE")})");
            t.HasCheckConstraint("CK_med_occupational_incidents_status", $"\"Status\" IN ({Med.In("REPORTED", "INVESTIGATING", "ACTION_PLANNED", "CLOSED")})");
            t.HasCheckConstraint("CK_med_occupational_incidents_lost_days", "\"LostDays\" IS NULL OR \"LostDays\" >= 0");
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.Reference).HasMaxLength(24).IsRequired();
        b.Property(x => x.Kind).HasMaxLength(20).IsRequired();
        b.Property(x => x.Location).HasMaxLength(200);
        b.Property(x => x.LineId).HasMaxLength(64);
        b.Property(x => x.Description).HasMaxLength(2000).IsRequired();
        b.Property(x => x.BodyPart).HasMaxLength(80);
        b.Property(x => x.Severity).HasMaxLength(12).IsRequired();
        b.Property(x => x.ExposureLevel).HasPrecision(10, 2);
        b.Property(x => x.ExposureUnit).HasMaxLength(16);
        b.Property(x => x.RootCause).HasMaxLength(2000);
        b.Property(x => x.Status).HasMaxLength(16).IsRequired();
        b.Property(x => x.ReportedByEmail).HasMaxLength(256).IsRequired();
        b.Property(x => x.Version).IsRowVersion();
        b.HasIndex(x => x.Reference).IsUnique();
        b.HasIndex(x => new { x.FactoryId, x.OccurredAt });
        b.HasOne<Department>().WithMany().HasForeignKey(x => x.DepartmentId).OnDelete(DeleteBehavior.Restrict);
        Med.Factory(b); Med.Worker(b, required: false);
    }
}

public class OccupationalCorrectiveActionConfiguration : IEntityTypeConfiguration<OccupationalCorrectiveAction>
{
    public void Configure(EntityTypeBuilder<OccupationalCorrectiveAction> b)
    {
        b.ToTable("med_corrective_actions", t => t.HasCheckConstraint("CK_med_corrective_actions_status", "\"Status\" IN ('OPEN','DONE')"));
        b.HasKey(x => x.Id);
        b.Property(x => x.Action).HasMaxLength(500).IsRequired();
        b.Property(x => x.Owner).HasMaxLength(120);
        b.Property(x => x.Status).HasMaxLength(8).IsRequired();
        b.Property(x => x.DoneByEmail).HasMaxLength(256);
        b.Property(x => x.CreatedByEmail).HasMaxLength(256).IsRequired();
        b.Property(x => x.Version).IsRowVersion();
        b.HasIndex(x => x.IncidentId);
        b.HasOne<OccupationalHealthIncident>().WithMany().HasForeignKey(x => x.IncidentId).OnDelete(DeleteBehavior.Restrict);
        Med.Factory(b);
    }
}

public class HealthcareComplaintConfiguration : IEntityTypeConfiguration<HealthcareComplaint>
{
    public void Configure(EntityTypeBuilder<HealthcareComplaint> b)
    {
        b.ToTable("med_complaints", t =>
        {
            t.HasCheckConstraint("CK_med_complaints_kind", $"\"Kind\" IN ({Med.In("SERVICE_COMPLAINT", "MEDICAL_ASSISTANCE", "WELFARE_ASSISTANCE", "FEEDBACK")})");
            t.HasCheckConstraint("CK_med_complaints_status", $"\"Status\" IN ({Med.In("SUBMITTED", "ASSIGNED", "INVESTIGATING", "RESOLVED", "CLOSED")})");
            t.HasCheckConstraint("CK_med_complaints_priority", "\"Priority\" IN ('NORMAL','HIGH')");
            t.HasCheckConstraint("CK_med_complaints_via", "\"SubmittedVia\" IN ('SELF','STAFF')");
            // An anonymous complaint keeps no trace of who sent it.
            t.HasCheckConstraint("CK_med_complaints_anonymous", "NOT \"IsAnonymous\" OR (\"WorkerId\" IS NULL AND \"SubmittedByUserId\" IS NULL)");
            t.HasCheckConstraint("CK_med_complaints_rating", "\"FeedbackRating\" IS NULL OR \"FeedbackRating\" BETWEEN 1 AND 5");
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.Reference).HasMaxLength(24).IsRequired();
        b.Property(x => x.Kind).HasMaxLength(20).IsRequired();
        b.Property(x => x.Subject).HasMaxLength(200).IsRequired();
        b.Property(x => x.Description).HasMaxLength(4000).IsRequired();
        b.Property(x => x.Priority).HasMaxLength(8).IsRequired();
        b.Property(x => x.Status).HasMaxLength(16).IsRequired();
        b.Property(x => x.AssignedToEmail).HasMaxLength(256);
        b.Property(x => x.Resolution).HasMaxLength(2000);
        b.Property(x => x.Feedback).HasMaxLength(1000);
        b.Property(x => x.SubmittedVia).HasMaxLength(8).IsRequired();
        b.Property(x => x.Version).IsRowVersion();
        b.HasIndex(x => x.Reference).IsUnique();
        b.HasIndex(x => new { x.FactoryId, x.Status, x.CreatedAt });
        b.HasIndex(x => x.WorkerId);
        Med.Factory(b); Med.Worker(b, required: false);
    }
}

public class ComplaintUpdateConfiguration : IEntityTypeConfiguration<ComplaintUpdate>
{
    public void Configure(EntityTypeBuilder<ComplaintUpdate> b)
    {
        b.ToTable("med_complaint_updates");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).UseIdentityAlwaysColumn();
        b.Property(x => x.Kind).HasMaxLength(12).IsRequired();
        b.Property(x => x.FromStatus).HasMaxLength(16);
        b.Property(x => x.ToStatus).HasMaxLength(16);
        b.Property(x => x.Note).HasMaxLength(2000);
        b.Property(x => x.ActorEmail).HasMaxLength(256).IsRequired();
        b.HasIndex(x => new { x.ComplaintId, x.At });
        b.HasOne<HealthcareComplaint>().WithMany().HasForeignKey(x => x.ComplaintId).OnDelete(DeleteBehavior.Restrict);
        Med.Factory(b);
    }
}

public class MedicalSettingsConfiguration : IEntityTypeConfiguration<MedicalSettings>
{
    public void Configure(EntityTypeBuilder<MedicalSettings> b)
    {
        b.ToTable("med_settings", t =>
        {
            t.HasCheckConstraint("CK_med_settings_minutes", "\"AppointmentMinutes\" BETWEEN 5 AND 120");
            t.HasCheckConstraint("CK_med_settings_expiry_days", "\"ExpiryAlertDays\" BETWEEN 1 AND 365");
        });
        b.HasKey(x => x.FactoryId);
        b.Property(x => x.AmbulancePhone).HasMaxLength(40);
        b.Property(x => x.MedicalCentrePhone).HasMaxLength(40);
        b.Property(x => x.EmergencyFallback).HasMaxLength(4000);
        b.Property(x => x.UpdatedByEmail).HasMaxLength(256);
        b.Property(x => x.Version).IsRowVersion();
        b.HasOne<Hospital>().WithMany().HasForeignKey(x => x.NearestHospitalId).OnDelete(DeleteBehavior.Restrict);
        Med.Factory(b);
    }
}

public class MedicalAuditLogConfiguration : IEntityTypeConfiguration<MedicalAuditLog>
{
    public void Configure(EntityTypeBuilder<MedicalAuditLog> b)
    {
        b.ToTable("med_audit_log");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).UseIdentityAlwaysColumn();
        b.Property(x => x.ActorEmail).HasMaxLength(256).IsRequired();
        b.Property(x => x.ActorRole).HasMaxLength(64).IsRequired();
        b.Property(x => x.Action).HasMaxLength(64).IsRequired();
        b.Property(x => x.EntityType).HasMaxLength(32).IsRequired();
        b.Property(x => x.EntityId).HasMaxLength(64).IsRequired();
        b.Property(x => x.FromState).HasMaxLength(32);
        b.Property(x => x.ToState).HasMaxLength(32);
        b.Property(x => x.Detail).HasMaxLength(500);
        b.Property(x => x.TraceId).HasMaxLength(128);
        b.HasIndex(x => new { x.FactoryId, x.OccurredAt });
        b.HasIndex(x => new { x.WorkerId, x.OccurredAt });
        b.HasIndex(x => new { x.EntityType, x.EntityId });
        Med.Factory(b);
    }
}
