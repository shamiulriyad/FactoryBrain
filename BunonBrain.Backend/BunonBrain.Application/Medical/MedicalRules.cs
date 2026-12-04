using BunonBrain.Application.Access;

namespace BunonBrain.Application.Medical;

/// <summary>
/// Statuses, allowed transitions, validation and the medical document catalogue.
/// Pure logic shared by the services and the unit tests.
/// </summary>
public static class MedicalRules
{
    // ── Vocabularies ───────────────────────────────────────────────────────
    public static readonly string[] BloodGroups = { "A+", "A-", "B+", "B-", "AB+", "AB-", "O+", "O-" };
    public static readonly string[] ConsentKinds = { "TREATMENT", "DATA_SHARING", "REFERRAL_SHARING", "CHECKUP" };
    public static readonly string[] VisitTypes = { "WALK_IN", "APPOINTMENT", "EMERGENCY", "FOLLOW_UP", "CHECKUP" };
    public static readonly string[] VisitOutcomes = { "RETURNED_TO_WORK", "REST_AT_CENTRE", "SENT_HOME", "REFERRED", "OTHER" };
    public static readonly string[] Triage = { "ROUTINE", "URGENT", "EMERGENCY" };
    public static readonly string[] AppointmentKinds = { "CONSULTATION", "FOLLOW_UP", "CHECKUP", "ASSISTANCE" };
    public static readonly string[] EmergencyTypes = { "INJURY", "FAINTING", "BURN", "CHEMICAL", "BREATHING", "CHEST_PAIN", "ELECTRIC_SHOCK", "BLEEDING", "HEAT_STROKE", "OTHER" };
    public static readonly string[] Severities = { "MINOR", "MODERATE", "SEVERE", "CRITICAL" };
    public static readonly string[] MedicineForms = { "TABLET", "CAPSULE", "SYRUP", "SUSPENSION", "INJECTION", "OINTMENT", "CREAM", "DROPS", "INHALER", "SACHET", "SOLUTION", "DRESSING", "OTHER" };
    public static readonly string[] AdjustKinds = { "ADJUST_IN", "ADJUST_OUT", "EXPIRED_WRITE_OFF" };
    public static readonly string[] CampaignKinds = { "GENERAL", "BP_SCREENING", "EYE", "ANAEMIA", "WOMEN_HEALTH", "DENTAL", "HEARING", "OTHER" };
    public static readonly string[] CheckupResults = { "NORMAL", "NEEDS_FOLLOW_UP", "REFER" };
    public static readonly string[] HospitalKinds = { "GOVERNMENT", "PRIVATE", "NGO", "SPECIALIST" };
    public static readonly string[] Urgencies = { "ROUTINE", "URGENT", "EMERGENCY" };
    public static readonly string[] FollowUpSources = { "VISIT", "CHECKUP", "EMERGENCY", "REFERRAL", "OCCUPATIONAL", "OTHER" };
    public static readonly string[] AwarenessCategories = { "HYGIENE", "NUTRITION", "HEAT_STRESS", "POSTURE", "RESPIRATORY", "WOMENS_HEALTH", "MENTAL_WELLBEING", "FIRST_AID", "OTHER" };
    public static readonly string[] OccupationalKinds = { "INJURY", "ACCIDENT", "HEAT_EXPOSURE", "CHEMICAL_EXPOSURE", "NOISE_EXPOSURE", "DUST_EXPOSURE", "REPETITIVE_STRAIN", "NEAR_MISS" };
    public static readonly string[] OccupationalSeverities = { "MINOR", "MODERATE", "SEVERE" };
    public static readonly string[] OccupationalStatuses = { "REPORTED", "INVESTIGATING", "ACTION_PLANNED", "CLOSED" };
    public static readonly string[] ComplaintKinds = { "SERVICE_COMPLAINT", "MEDICAL_ASSISTANCE", "WELFARE_ASSISTANCE", "FEEDBACK" };

    public static bool Is(string? value, IEnumerable<string> allowed) => value is not null && allowed.Contains(value, StringComparer.Ordinal);

    public static string? Norm(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim().ToUpperInvariant();

    // ── Visits ─────────────────────────────────────────────────────────────
    public static readonly string[] OpenVisitStatuses = { "REGISTERED", "ASSESSED", "IN_CONSULTATION" };

    /// <summary>An assessment can be added while the visit is open; the first one moves REGISTERED to ASSESSED.</summary>
    public static bool CanAssess(string status) => status is "REGISTERED" or "ASSESSED" or "IN_CONSULTATION";
    public static bool CanConsult(string status) => status is "REGISTERED" or "ASSESSED" or "IN_CONSULTATION";
    public static bool CanComplete(string status) => status is "REGISTERED" or "ASSESSED" or "IN_CONSULTATION";
    /// <summary>Once a clinician has started the consultation, only completion ends the visit.</summary>
    public static bool CanCancelVisit(string status) => status is "REGISTERED" or "ASSESSED";

    // ── Prescriptions ──────────────────────────────────────────────────────
    public static bool CanDispense(string status) => status is "FINALIZED" or "PARTIALLY_DISPENSED";

    /// <summary>The status after a dispensing: every line fully dispensed → DISPENSED, else PARTIALLY_DISPENSED.</summary>
    public static string AfterDispense(IEnumerable<(decimal Quantity, decimal Dispensed, bool InCatalogue)> lines)
    {
        var stocked = lines.Where(l => l.InCatalogue).ToList();
        return stocked.All(l => l.Dispensed >= l.Quantity) ? "DISPENSED" : "PARTIALLY_DISPENSED";
    }

    /// <summary>
    /// Allergy warning: the worker's recorded allergy text mentions a word of the
    /// medicine's name (case-insensitive, words of 4+ letters). A safety prompt for
    /// the prescriber, not a clinical rule: the prescriber decides.
    /// </summary>
    public static IReadOnlyList<string> AllergyMatches(string? allergies, IEnumerable<string> medicineNames)
    {
        if (string.IsNullOrWhiteSpace(allergies)) return Array.Empty<string>();
        var text = allergies.ToLowerInvariant();
        var hits = new List<string>();
        foreach (var name in medicineNames)
        {
            var words = name.ToLowerInvariant().Split(new[] { ' ', '-', '/', '(', ')', ',', '+' }, StringSplitOptions.RemoveEmptyEntries)
                .Where(w => w.Length >= 4 && w.All(char.IsLetter));
            if (words.Any(w => text.Contains(w))) hits.Add(name);
        }
        return hits.Distinct().ToList();
    }

    // ── Appointments ───────────────────────────────────────────────────────
    public static bool CanSchedule(string status) => status is "REQUESTED" or "SCHEDULED";
    public static bool CanCancelAppointment(string status) => status is "REQUESTED" or "SCHEDULED";
    public static bool CanCheckIn(string status) => status is "SCHEDULED" or "REQUESTED";

    public static bool Overlaps(DateTimeOffset aStart, int aMinutes, DateTimeOffset bStart, int bMinutes) =>
        aStart < bStart.AddMinutes(bMinutes) && bStart < aStart.AddMinutes(aMinutes);

    // ── Emergencies ────────────────────────────────────────────────────────
    public static readonly string[] ActiveEmergencyStatuses = { "REPORTED", "ACKNOWLEDGED", "RESPONDING", "ON_SCENE", "TREATED_ON_SITE", "TRANSFERRED" };

    private static readonly Dictionary<string, string[]> EmergencyNext = new()
    {
        ["REPORTED"] = new[] { "ACKNOWLEDGED", "RESPONDING", "ON_SCENE" },
        ["ACKNOWLEDGED"] = new[] { "RESPONDING", "ON_SCENE" },
        ["RESPONDING"] = new[] { "ON_SCENE", "TREATED_ON_SITE", "TRANSFERRED" },
        ["ON_SCENE"] = new[] { "TREATED_ON_SITE", "TRANSFERRED" },
        ["TREATED_ON_SITE"] = new[] { "TRANSFERRED" },
        ["TRANSFERRED"] = Array.Empty<string>(),
    };

    public static bool CanMoveEmergency(string from, string to) => EmergencyNext.TryGetValue(from, out var next) && next.Contains(to);
    public static bool IsActiveEmergency(string status) => ActiveEmergencyStatuses.Contains(status);

    // ── Referrals ──────────────────────────────────────────────────────────
    private static readonly Dictionary<string, string[]> ReferralNext = new()
    {
        ["REQUESTED"] = new[] { "ARRANGED", "AT_HOSPITAL" },
        ["ARRANGED"] = new[] { "AT_HOSPITAL" },
        ["AT_HOSPITAL"] = new[] { "ADMITTED", "RETURNED" },
        ["ADMITTED"] = new[] { "RETURNED" },
        ["RETURNED"] = new[] { "CLOSED" },
    };

    public static bool CanMoveReferral(string from, string to) => from == to || ReferralNext.TryGetValue(from, out var next) && next.Contains(to);
    public static bool IsOpenReferral(string status) => status is not ("CLOSED" or "CANCELLED");

    // ── Checkups ───────────────────────────────────────────────────────────
    private static readonly Dictionary<string, string[]> CampaignNext = new()
    {
        ["PLANNED"] = new[] { "IN_PROGRESS", "CANCELLED" },
        ["IN_PROGRESS"] = new[] { "COMPLETED", "CANCELLED" },
    };

    public static bool CanMoveCampaign(string from, string to) => CampaignNext.TryGetValue(from, out var next) && next.Contains(to);

    /// <summary>Body-mass index from height (cm) and weight (kg), one decimal; null when either is missing or implausible.</summary>
    public static decimal? Bmi(decimal? heightCm, decimal? weightKg)
    {
        if (heightCm is not { } h || weightKg is not { } w || h < 50 || h > 250 || w < 10 || w > 300) return null;
        var m = h / 100m;
        return Math.Round(w / (m * m), 1, MidpointRounding.AwayFromZero);
    }

    /// <summary>Range checks for vital signs; returns the first problem or null.</summary>
    public static string? CheckVitals(decimal? temperatureC, int? pulse, int? systolic, int? diastolic, int? spo2, int? painScore, int? respiratoryRate = null, decimal? weightKg = null, decimal? heightCm = null)
    {
        if (temperatureC is { } t && (t < 30 || t > 45)) return "Temperature must be between 30 and 45 °C.";
        if (pulse is { } p && (p < 20 || p > 250)) return "Pulse must be between 20 and 250 per minute.";
        if (systolic is { } s && (s < 50 || s > 260)) return "Systolic blood pressure must be between 50 and 260 mmHg.";
        if (diastolic is { } d && (d < 30 || d > 160)) return "Diastolic blood pressure must be between 30 and 160 mmHg.";
        if (systolic is { } s2 && diastolic is { } d2 && d2 >= s2) return "Diastolic pressure must be lower than systolic.";
        if (spo2 is { } o && (o < 50 || o > 100)) return "SpO₂ must be between 50 and 100 %.";
        if (painScore is { } pain && (pain < 0 || pain > 10)) return "Pain score must be between 0 and 10.";
        if (respiratoryRate is { } r && (r < 4 || r > 80)) return "Respiratory rate must be between 4 and 80 per minute.";
        if (weightKg is { } w && (w < 10 || w > 300)) return "Weight must be between 10 and 300 kg.";
        if (heightCm is { } h && (h < 50 || h > 250)) return "Height must be between 50 and 250 cm.";
        return null;
    }

    // ── Complaints ─────────────────────────────────────────────────────────
    private static readonly Dictionary<string, string[]> ComplaintNext = new()
    {
        ["SUBMITTED"] = new[] { "ASSIGNED", "INVESTIGATING", "RESOLVED" },
        ["ASSIGNED"] = new[] { "INVESTIGATING", "RESOLVED" },
        ["INVESTIGATING"] = new[] { "RESOLVED" },
        ["RESOLVED"] = new[] { "CLOSED", "INVESTIGATING" },
    };

    public static bool CanMoveComplaint(string from, string to) => ComplaintNext.TryGetValue(from, out var next) && next.Contains(to);

    // ── Occupational ───────────────────────────────────────────────────────
    private static readonly Dictionary<string, string[]> OccupationalNext = new()
    {
        ["REPORTED"] = new[] { "INVESTIGATING", "ACTION_PLANNED", "CLOSED" },
        ["INVESTIGATING"] = new[] { "ACTION_PLANNED", "CLOSED" },
        ["ACTION_PLANNED"] = new[] { "CLOSED", "INVESTIGATING" },
        ["CLOSED"] = new[] { "INVESTIGATING" },
    };

    public static bool CanMoveOccupational(string from, string to) => from == to || OccupationalNext.TryGetValue(from, out var next) && next.Contains(to);

    // ── Anonymised reporting ───────────────────────────────────────────────

    /// <summary>Groups smaller than this are reported as 0 with the key "Other (small groups)" so no individual can be singled out.</summary>
    public const int SuppressBelow = 3;

    /// <summary>Folds groups below <see cref="SuppressBelow"/> into one "Other (small groups)" bucket (itself dropped when it is also small).</summary>
    public static List<(string Key, int Count)> Suppress(IEnumerable<(string Key, int Count)> groups)
    {
        var list = groups.ToList();
        var kept = list.Where(g => g.Count >= SuppressBelow).OrderByDescending(g => g.Count).ToList();
        var small = list.Where(g => g.Count < SuppressBelow).Sum(g => g.Count);
        if (small >= SuppressBelow) kept.Add(("Other (small groups)", small));
        return kept;
    }

    // ── References ─────────────────────────────────────────────────────────
    public static string Reference(string prefix, long number) => $"{prefix}-{number:D6}";

    // ── Medical documents ──────────────────────────────────────────────────

    /// <summary>One medical document type: what it is built from and who may create and read it.</summary>
    public sealed record DocumentType(string Code, string Name, string Description, string Source, bool Period, string[] CreateWith, string[] ReadWith);

    private static readonly string[] Clinical = { Permissions.MedicalRecordsView };

    public static readonly IReadOnlyList<DocumentType> DocumentTypes = new[]
    {
        new DocumentType("VISIT_REGISTER", "Medical visit register", "Every visit of a period: reference, worker, type, triage, outcome and clinician.", "PERIOD", true,
            new[] { Permissions.MedicalRecordsManage, Permissions.MedicalDocumentsApprove }, Clinical),
        new DocumentType("CONSULTATION_SUMMARY", "Consultation summary", "One visit: complaint, assessment, diagnosis, treatment, prescriptions and follow-up.", "VISIT", false,
            new[] { Permissions.MedicalRecordsManage, Permissions.MedicalClinicalDecide }, Clinical),
        new DocumentType("PRESCRIPTION", "Prescription", "A finalised prescription with the prescriber's name, for printing and the worker's file.", "PRESCRIPTION", false,
            new[] { Permissions.MedicalPrescribe, Permissions.MedicalRecordsManage, Permissions.MedicalPharmacyDispense }, new[] { Permissions.MedicalRecordsView, Permissions.MedicalPharmacyDispense }),
        new DocumentType("FIRST_AID_REGISTER", "First-aid register", "Emergencies of a period with first aid given, responder and outcome.", "PERIOD", true,
            new[] { Permissions.MedicalEmergencyRespond, Permissions.MedicalDocumentsApprove }, new[] { Permissions.MedicalRecordsView, Permissions.MedicalEmergencyRespond }),
        new DocumentType("ACCIDENT_REPORT", "Accident report", "One workplace injury or accident: what happened, root cause and corrective actions.", "OCCUPATIONAL", false,
            new[] { Permissions.MedicalOccupationalManage }, new[] { Permissions.MedicalOccupationalManage, Permissions.MedicalRecordsView }),
        new DocumentType("REFERRAL_FORM", "Hospital referral form", "The referral letter for the hospital: worker, reason, clinical summary, urgency, transport.", "REFERRAL", false,
            new[] { Permissions.MedicalClinicalDecide, Permissions.MedicalReferralsManage }, new[] { Permissions.MedicalRecordsView, Permissions.MedicalReferralsManage }),
        new DocumentType("CHECKUP_REPORT", "Health checkup report", "One checkup campaign: participation, measurements and review results.", "CAMPAIGN", false,
            new[] { Permissions.MedicalCheckupsManage, Permissions.MedicalClinicalDecide }, Clinical),
        new DocumentType("DISTRIBUTION_REGISTER", "Medicine distribution register", "Medicine dispensed in a period: prescription, worker, medicine, batch and quantity.", "PERIOD", true,
            new[] { Permissions.MedicalPharmacyDispense }, new[] { Permissions.MedicalPharmacyDispense, Permissions.MedicalRecordsView }),
        new DocumentType("MONTHLY_REPORT", "Monthly medical report", "Anonymised statistics of a month: visits, emergencies, medicine use, checkups, referrals, occupational health.", "PERIOD", true,
            new[] { Permissions.MedicalDocumentsApprove, Permissions.MedicalRecordsManage }, new[] { Permissions.MedicalRecordsView, Permissions.MedicalDocumentsApprove }),
        new DocumentType("FOLLOWUP_REGISTER", "Follow-up register", "Follow-ups due in a period with their status.", "PERIOD", true,
            new[] { Permissions.MedicalRecordsManage, Permissions.MedicalDocumentsApprove }, Clinical),
        new DocumentType("CAMPAIGN_REPORT", "Awareness campaign report", "One awareness session: topic, attendance and feedback.", "AWARENESS", false,
            new[] { Permissions.MedicalAwarenessManage }, new[] { Permissions.MedicalAwarenessManage, Permissions.MedicalRecordsView }),
        new DocumentType("ATTACHMENT", "Attachment", "An uploaded file: hospital discharge paper, test report, external prescription.", "UPLOAD", false,
            new[] { Permissions.MedicalRecordsManage, Permissions.MedicalReferralsManage }, new[] { Permissions.MedicalRecordsView, Permissions.MedicalReferralsManage }),
    };

    public static DocumentType? DocumentTypeOf(string? code) => DocumentTypes.FirstOrDefault(t => t.Code == code);

    public static bool CanCreateDocument(AccessContext c, DocumentType t) => t.CreateWith.Any(c.Has);
    public static bool CanReadDocument(AccessContext c, DocumentType t) => t.ReadWith.Any(c.Has);
}
