using BunonBrain.Application.Access;
using BunonBrain.Application.Medical;
using P = BunonBrain.Application.Access.Permissions;
using R = BunonBrain.Application.Access.SystemRoles;

namespace BunonBrain.Api.Tests;

/// <summary>Pure rules of the medical module: state machines, calculations, suppression and per-type document access.</summary>
public sealed class MedicalUnitTests
{
    private static AccessContext As(string role) =>
        new(Guid.NewGuid(), $"{role.ToLowerInvariant()}@x", new[] { role }, AccessCatalog.Role(role)!.Permissions, new[] { Guid.NewGuid() }, Array.Empty<string>());

    [Fact]
    public void A_visit_is_cancelled_only_before_the_consultation_and_completed_while_open()
    {
        Assert.True(MedicalRules.CanCancelVisit("REGISTERED"));
        Assert.True(MedicalRules.CanCancelVisit("ASSESSED"));
        Assert.False(MedicalRules.CanCancelVisit("IN_CONSULTATION"));
        Assert.True(MedicalRules.CanComplete("IN_CONSULTATION"));
        Assert.False(MedicalRules.CanComplete("COMPLETED"));
        Assert.False(MedicalRules.CanAssess("CANCELLED"));
    }

    [Fact]
    public void Dispensing_status_follows_the_catalogue_lines()
    {
        Assert.True(MedicalRules.CanDispense("FINALIZED"));
        Assert.True(MedicalRules.CanDispense("PARTIALLY_DISPENSED"));
        Assert.False(MedicalRules.CanDispense("DRAFT"));
        Assert.False(MedicalRules.CanDispense("CANCELLED"));
        Assert.Equal("DISPENSED", MedicalRules.AfterDispense(new[] { (10m, 10m, true), (5m, 0m, false) }));
        Assert.Equal("PARTIALLY_DISPENSED", MedicalRules.AfterDispense(new[] { (10m, 4m, true), (6m, 6m, true) }));
    }

    [Fact]
    public void The_allergy_warning_matches_medicine_words_case_insensitively()
    {
        Assert.NotEmpty(MedicalRules.AllergyMatches("Allergic to penicillin (rash)", new[] { "Amoxicillin", "Penicillin V 250mg" }));
        Assert.Empty(MedicalRules.AllergyMatches("Dust", new[] { "Paracetamol 500mg" }));
        Assert.Empty(MedicalRules.AllergyMatches(null, new[] { "Paracetamol" }));
    }

    [Fact]
    public void Appointment_slots_overlap_only_when_they_share_time()
    {
        var t = new DateTimeOffset(2026, 12, 5, 9, 0, 0, TimeSpan.FromHours(6));
        Assert.True(MedicalRules.Overlaps(t, 15, t.AddMinutes(10), 15));
        Assert.False(MedicalRules.Overlaps(t, 15, t.AddMinutes(15), 15));
    }

    [Fact]
    public void Emergencies_move_forward_only_and_closing_is_a_separate_step()
    {
        Assert.True(MedicalRules.CanMoveEmergency("REPORTED", "ACKNOWLEDGED"));
        Assert.True(MedicalRules.CanMoveEmergency("ON_SCENE", "TRANSFERRED"));
        Assert.False(MedicalRules.CanMoveEmergency("ON_SCENE", "REPORTED"));
        Assert.False(MedicalRules.CanMoveEmergency("TREATED_ON_SITE", "CLOSED"));
        Assert.True(MedicalRules.IsActiveEmergency("TRANSFERRED"));
        Assert.False(MedicalRules.IsActiveEmergency("CLOSED"));
    }

    [Fact]
    public void A_referral_closes_only_after_the_worker_is_back()
    {
        Assert.True(MedicalRules.CanMoveReferral("REQUESTED", "ARRANGED"));
        Assert.True(MedicalRules.CanMoveReferral("RETURNED", "CLOSED"));
        Assert.False(MedicalRules.CanMoveReferral("AT_HOSPITAL", "CLOSED"));
        Assert.False(MedicalRules.CanMoveReferral("CLOSED", "REQUESTED"));
        Assert.False(MedicalRules.IsOpenReferral("CANCELLED"));
    }

    [Fact]
    public void Campaign_complaint_and_occupational_transitions()
    {
        Assert.True(MedicalRules.CanMoveCampaign("PLANNED", "IN_PROGRESS"));
        Assert.False(MedicalRules.CanMoveCampaign("COMPLETED", "IN_PROGRESS"));
        Assert.True(MedicalRules.CanMoveComplaint("RESOLVED", "CLOSED"));
        Assert.True(MedicalRules.CanMoveComplaint("RESOLVED", "INVESTIGATING"));
        Assert.False(MedicalRules.CanMoveComplaint("CLOSED", "SUBMITTED"));
        Assert.True(MedicalRules.CanMoveOccupational("CLOSED", "INVESTIGATING"));
        Assert.False(MedicalRules.CanMoveOccupational("REPORTED", "REPORTED_AGAIN"));
    }

    [Fact]
    public void Bmi_and_vital_sign_ranges()
    {
        Assert.Equal(23.0m, MedicalRules.Bmi(165m, 62.5m));
        Assert.Null(MedicalRules.Bmi(null, 60m));
        Assert.Null(MedicalRules.Bmi(20m, 60m));
        Assert.Null(MedicalRules.CheckVitals(37.0m, 80, 120, 80, 98, 2));
        Assert.NotNull(MedicalRules.CheckVitals(47m, null, null, null, null, null));
        Assert.NotNull(MedicalRules.CheckVitals(null, null, 110, 120, null, null));
        Assert.NotNull(MedicalRules.CheckVitals(null, null, null, null, null, 11));
    }

    [Fact]
    public void Small_groups_are_suppressed_in_anonymised_reports()
    {
        var r = MedicalRules.Suppress(new[] { ("Cutting", 12), ("Sewing", 2), ("Finishing", 1), ("Store", 1) });
        Assert.Contains(("Cutting", 12), r);
        Assert.DoesNotContain(r, x => x.Key == "Sewing");
        Assert.Contains(r, x => x.Key.StartsWith("Other", StringComparison.Ordinal) && x.Count == 4);
        // The leftover bucket is itself dropped when it is small.
        Assert.Equal(new[] { ("A", 5) }, MedicalRules.Suppress(new[] { ("A", 5), ("B", 1) }));
        Assert.Equal("MV-000042", MedicalRules.Reference("MV", 42));
    }

    [Fact]
    public void Every_document_type_has_creators_and_readers_and_clinical_types_stay_clinical()
    {
        Assert.Equal(12, MedicalRules.DocumentTypes.Count);
        Assert.All(MedicalRules.DocumentTypes, t => { Assert.NotEmpty(t.CreateWith); Assert.NotEmpty(t.ReadWith); });
        var consult = MedicalRules.DocumentTypeOf("CONSULTATION_SUMMARY")!;
        Assert.True(MedicalRules.CanReadDocument(As(R.Doctor), consult));
        Assert.True(MedicalRules.CanReadDocument(As(R.Nurse), consult));
        Assert.False(MedicalRules.CanReadDocument(As(R.ComplianceOfficer), consult));
        Assert.False(MedicalRules.CanReadDocument(As(R.FactoryAdmin), consult));
        Assert.False(MedicalRules.CanReadDocument(As(R.SuperAdmin), consult));
        Assert.False(MedicalRules.CanReadDocument(As(R.HrOfficer), consult));
        var distribution = MedicalRules.DocumentTypeOf("DISTRIBUTION_REGISTER")!;
        Assert.True(MedicalRules.CanCreateDocument(As(R.Nurse), distribution));
        Assert.False(MedicalRules.CanCreateDocument(As(R.MedicalAdmin), distribution));
        var accident = MedicalRules.DocumentTypeOf("ACCIDENT_REPORT")!;
        Assert.True(MedicalRules.CanCreateDocument(As(R.MedicalAdmin), accident));
        Assert.Null(MedicalRules.DocumentTypeOf("NOPE"));
    }

    [Fact]
    public void Administrators_hold_no_clinical_permission()
    {
        foreach (var role in new[] { R.SuperAdmin, R.FactoryAdmin })
        {
            var c = As(role);
            Assert.False(c.Has(P.MedicalRecordsView));
            Assert.False(c.Has(P.MedicalPrescribe));
            Assert.False(c.Has(P.MedicalAuditView));
            Assert.True(c.Has(P.MedicalView));
        }
    }
}
