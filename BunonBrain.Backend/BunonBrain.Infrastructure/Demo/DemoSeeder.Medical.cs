using BunonBrain.Application.Abstractions.Interfaces;
using BunonBrain.Application.Access;
using BunonBrain.Application.Demo;
using BunonBrain.Application.Dtos.Access;
using BunonBrain.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BunonBrain.Infrastructure.Demo;

/// <summary>
/// The demo's medical centre: hospitals, settings, the medicine store, a day of
/// clinic work (visits, prescriptions, dispensing, a referral, appointments),
/// emergencies, a checkup campaign, awareness sessions, complaints and
/// occupational incidents. Every record goes through the medical services as
/// the medical demo accounts, so it obeys the same rules, permissions and
/// access log as anything a reviewer does afterwards. Each part looks up what
/// already exists first, so a re-run adds nothing twice.
/// </summary>
public sealed partial class DemoSeeder
{
    private sealed record MedActors(AccessContext Admin, AccessContext Doctor, AccessContext Officer, AccessContext Nurse, AccessContext Store,
        AccessContext Welfare, AccessContext Safety, AccessContext Coordinator, AccessContext Worker);

    private async Task SeedMedicalAsync(Org org, People people, CancellationToken ct)
    {
        await Optional("medical: hospitals and settings", () => SeedMedicalSetupAsync(org, ct));
        await Optional("medical: medicine store", () => SeedMedicineStoreAsync(org, ct));
        await Optional("medical: clinic", () => SeedClinicAsync(org, people, ct));
        await Optional("medical: emergencies", () => SeedEmergenciesAsync(org, people, ct));
        await Optional("medical: checkups", () => SeedCheckupsAsync(org, people, ct));
        await Optional("medical: awareness", () => SeedAwarenessAsync(org, people, ct));
        await Optional("medical: complaints", () => SeedComplaintsAsync(org, people, ct));
        await Optional("medical: occupational health", () => SeedOccupationalAsync(org, people, ct));
    }

    private static async Task<MedActors> MedActorsAsync(IServiceProvider sp, CancellationToken ct)
    {
        var loader = sp.GetRequiredService<IAccessSnapshotLoader>();
        async Task<AccessContext> For(string role) =>
            AccessContext.FromSnapshot(await loader.LoadAsync(DemoIdentities.ForRole(role)!.UserId, ct)
                ?? throw new InvalidOperationException($"Demo account for {role} is missing."));
        // Three medical roles: the doctor also acts as medical officer, the nurse keeps the
        // medicine store, and the medical admin handles welfare, safety and referrals.
        var admin = await For(SystemRoles.MedicalAdmin);
        var doctor = await For(SystemRoles.Doctor);
        var nurse = await For(SystemRoles.Nurse);
        return new MedActors(admin, doctor, doctor, nurse, nurse, admin, admin, admin, await For(SystemRoles.Worker));
    }

    /// <summary>The sewing operators other than the demo worker account's own profile, in a stable order.</summary>
    private static async Task<(Guid Linked, List<W> Others)> MedWorkersAsync(BunonBrainDbContext db, People people, CancellationToken ct)
    {
        var account = DemoIdentities.ForRole(SystemRoles.Worker)!.UserId;
        var linked = await db.Workers.AsNoTracking().Where(w => w.UserId == account).Select(w => w.Id).FirstAsync(ct);
        var others = people.Workers.Where(w => w.Designation == "Sewing Operator" && w.Id != linked).ToList();
        return (linked, others);
    }

    // ── Hospitals and settings ──────────────────────────────────────────────

    private async Task SeedMedicalSetupAsync(Org org, CancellationToken ct)
    {
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var db = sp.GetRequiredService<BunonBrainDbContext>();
        var a = await MedActorsAsync(sp, ct);
        var emergency = sp.GetRequiredService<IMedicalEmergencyService>();
        var insight = sp.GetRequiredService<IMedicalInsightService>();

        // Fictional hospitals around the demo factory; the phone numbers are placeholders.
        var hospitals = new (string Name, string Kind, string Address, string Phone, decimal Km, string Services)[]
        {
            ("Konabari General Hospital", "PRIVATE", "Konabari, Gazipur", "+880 1700-000201", 2.5m, "Emergency, general medicine, surgery, X-ray, pathology"),
            ("Gazipur Sadar Public Hospital", "GOVERNMENT", "Gazipur Sadar, Gazipur", "+880 1700-000202", 14m, "Emergency, medicine, obstetrics, orthopaedics"),
            ("Shapla Burn & Trauma Centre", "SPECIALIST", "Tongi, Gazipur", "+880 1700-000203", 18m, "Burn unit, trauma, plastic surgery"),
            ("Nari Shasthya NGO Clinic", "NGO", "Kashimpur, Gazipur", "+880 1700-000204", 6m, "Women's health, antenatal care, family planning"),
        };
        var have = (await db.Hospitals.AsNoTracking().Where(h => h.FactoryId == org.FactoryId).Select(h => h.Name).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        foreach (var h in hospitals.Where(h => !have.Contains(h.Name)))
            Ok(await emergency.SaveHospitalAsync(a.Coordinator, null, new(org.FactoryId, h.Name, h.Kind, h.Address, h.Phone, h.Phone, h.Km, h.Services, true, null), null, ct), $"hospital {h.Name}");

        if (await db.MedicalSettings.AnyAsync(s => s.FactoryId == org.FactoryId, ct)) return;
        var nearest = await db.Hospitals.AsNoTracking().Where(h => h.FactoryId == org.FactoryId && h.Name == hospitals[0].Name).Select(h => h.Id).FirstAsync(ct);
        const string fallback =
            "১. আক্রান্ত ব্যক্তির কাছে থাকুন, আশেপাশের মেশিন বন্ধ করুন।\n" +
            "২. মেডিকেল সেন্টারে ফোন করুন: +880 1700-000100 (২৪ ঘণ্টা)।\n" +
            "৩. গুরুতর হলে অ্যাম্বুলেন্স: ৯৯৯।\n" +
            "৪. ফ্লোর সুপারভাইজারকে জানান; প্রাথমিক চিকিৎসা বাক্স প্রতিটি ফ্লোরের প্রবেশপথে।\n\n" +
            "1. Stay with the person and stop nearby machines.\n" +
            "2. Call the medical centre: +880 1700-000100 (24 hours).\n" +
            "3. If serious, call an ambulance: 999.\n" +
            "4. Tell the floor supervisor; first-aid boxes are at every floor entrance.";
        Ok(await insight.SaveSettingsAsync(a.Admin, new(org.FactoryId, "08:00", "20:00", 15, 60, "999", "+880 1700-000100", nearest, fallback, null), null, ct), "medical settings");
    }

    // ── Medicine store ──────────────────────────────────────────────────────

    private async Task SeedMedicineStoreAsync(Org org, CancellationToken ct)
    {
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var db = sp.GetRequiredService<BunonBrainDbContext>();
        var a = await MedActorsAsync(sp, ct);
        var pharmacy = sp.GetRequiredService<IMedicalPharmacyService>();
        if (await db.Medicines.AnyAsync(m => m.FactoryId == org.FactoryId, ct)) return;

        // (code, generic, brand, strength, form, category, unit, minimum, batch, days to expiry, quantity, unit cost)
        var medicines = new (string Code, string Generic, string? Brand, string Strength, string Form, string Category, string Unit, decimal Min,
            string Batch, int Expiry, decimal Qty, decimal Cost)[]
        {
            ("PCM-500", "Paracetamol", "Napa", "500 mg", "TABLET", "Analgesic", "tablet", 200, "NP-2611", 420, 1000, 1.2m),
            ("ORS-SAC", "Oral rehydration salts", "Orsaline-N", "10.25 g", "SACHET", "Rehydration", "sachet", 100, "OR-2608", 300, 400, 6m),
            ("OMP-20", "Omeprazole", "Seclo", "20 mg", "CAPSULE", "Antacid", "capsule", 100, "SC-2601", 45, 150, 5m),
            ("ANT-SUS", "Aluminium hydroxide + magnesium hydroxide", null, "200 ml", "SUSPENSION", "Antacid", "bottle", 20, "AH-2605", 240, 30, 65m),
            ("CTZ-10", "Cetirizine", "Alatrol", "10 mg", "TABLET", "Antihistamine", "tablet", 100, "AL-2609", 365, 60, 2m),
            ("IBU-400", "Ibuprofen", null, "400 mg", "TABLET", "Analgesic", "tablet", 100, "IB-2610", 400, 300, 1.5m),
            ("FEF-200", "Ferrous fumarate + folic acid", null, "200 mg", "TABLET", "Supplement", "tablet", 200, "FF-2612", 500, 600, 0.8m),
            ("MTZ-400", "Metronidazole", null, "400 mg", "TABLET", "Antibiotic", "tablet", 100, "MZ-2607", 330, 250, 1.1m),
            ("SAL-INH", "Salbutamol inhaler", null, "100 mcg/dose", "INHALER", "Respiratory", "inhaler", 5, "SB-2604", 270, 8, 280m),
            ("PVI-10", "Povidone-iodine", null, "10%", "SOLUTION", "Antiseptic", "bottle", 10, "PV-2611", 600, 24, 90m),
            ("SSD-1", "Silver sulfadiazine cream", null, "1%", "CREAM", "Burns", "tube", 10, "SD-2606", 380, 20, 120m),
            ("GAU-10", "Sterile gauze dressing", null, "10 x 10 cm", "DRESSING", "First aid", "pcs", 100, "GZ-2612", 720, 300, 4m),
        };
        var receivedOn = _today.AddDays(-20);
        foreach (var m in medicines)
        {
            var med = Ok(await pharmacy.SaveMedicineAsync(a.Store, null, new(org.FactoryId, m.Code, m.Generic, m.Brand, m.Strength, m.Form, m.Category, m.Unit, m.Min, true, null, null), null, ct), $"medicine {m.Code}");
            Ok(await pharmacy.ReceiveAsync(a.Store, new(med.Id, m.Batch, _today.AddDays(m.Expiry), m.Qty, "Gazipur Pharma Distributors", m.Cost, receivedOn), null, ct), $"batch {m.Batch}");
        }
        // One damaged pack written off, so the ledger shows more than receipts.
        var ors = await db.MedicineBatches.AsNoTracking().Where(b => b.BatchNumber == "OR-2608" && b.FactoryId == org.FactoryId).Select(b => b.Id).FirstAsync(ct);
        Ok(await pharmacy.AdjustAsync(a.Store, new(ors, "ADJUST_OUT", 10, "Sachets torn in a damp carton"), null, ct), "ORS adjustment");
    }

    // ── Clinic: profiles, visits, prescriptions, dispensing, referral, appointments ──

    private async Task SeedClinicAsync(Org org, People people, CancellationToken ct)
    {
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var db = sp.GetRequiredService<BunonBrainDbContext>();
        if (await db.MedicalVisits.AnyAsync(v => v.FactoryId == org.FactoryId, ct)) return;
        var a = await MedActorsAsync(sp, ct);
        var care = sp.GetRequiredService<IMedicalCareService>();
        var pharmacy = sp.GetRequiredService<IMedicalPharmacyService>();
        var emergency = sp.GetRequiredService<IMedicalEmergencyService>();
        var (linked, ops) = await MedWorkersAsync(db, people, ct);
        var meds = await db.Medicines.AsNoTracking().Where(m => m.FactoryId == org.FactoryId).ToDictionaryAsync(m => m.Code, m => m.Id, ct);

        // Medical profiles (the nurse records what the worker tells at the first visit).
        var profiles = new (Guid Worker, string Blood, string? Allergies, string? Chronic, string? Medications)[]
        {
            (linked, "B+", null, null, null),
            (ops[1].Id, "O+", "Penicillin (rash)", null, null),
            (ops[2].Id, "A+", null, "Iron-deficiency anaemia", "Ferrous fumarate + folic acid, 1 tablet daily"),
            (ops[3].Id, "AB+", null, null, null),
            (ops[4].Id, "O-", "Dust", "Mild asthma since childhood", "Salbutamol inhaler when needed"),
            (ops[5].Id, "B-", null, "Lower back pain", null),
        };
        foreach (var p in profiles)
            Ok(await care.SaveProfileAsync(a.Nurse, p.Worker, new(p.Blood, p.Allergies, p.Chronic, p.Medications, null, null, null, null), null, ct), "medical profile");
        Ok(await care.RecordConsentAsync(a.Nurse, linked, new("TREATMENT", true, "Explained in Bangla; the worker agreed to treatment at the medical centre."), null, ct), "consent");
        Ok(await care.RecordConsentAsync(a.Nurse, ops[4].Id, new("REFERRAL_SHARING", true, "Agreed that the referral summary is shared with the hospital."), null, ct), "consent");

        async Task<Guid> Visit(Guid worker, string type, string complaint, MedAssessmentWrite? vitals)
        {
            var v = Ok(await care.CreateVisitAsync(a.Nurse, new(org.FactoryId, worker, type, complaint, null, null, null), null, ct), "visit");
            if (vitals is not null) Ok(await care.AssessAsync(a.Nurse, v.Id, vitals, null, ct), "assessment");
            return v.Id;
        }
        MedPrescriptionItemWrite Item(string code, string dose, string frequency, int days, decimal qty, string? how) => new(meds[code], null, dose, frequency, days, qty, how);

        // 1. The demo worker: fever, treated and sent home with medicine and a follow-up.
        var v1 = await Visit(linked, "WALK_IN", "Fever and headache since last night",
            new(38.2m, 96, 118, 76, 18, 98, null, null, 3, "ROUTINE", "Alert, mild dehydration."));
        Ok(await care.CompleteVisitAsync(a.Doctor, v1, new("Fever for 1 day, no cough, no rash. Throat mildly red.", "Viral fever",
            "Rest at home today, plenty of fluids, paracetamol for fever.", "SENT_HOME", NextWorkingDay(_today).AddDays(2), "Review the fever", null), null, ct), "visit 1");
        var rx1 = Ok(await care.CreatePrescriptionAsync(a.Doctor, new(org.FactoryId, null, v1, "Return if the fever lasts more than 3 days.",
            new[] { Item("PCM-500", "1 tablet", "1+1+1 after meals", 3, 9, "Only if the temperature is high"), Item("ORS-SAC", "1 sachet in 500 ml water", "after each loose stool or as needed", 2, 4, null) }, null), null, ct), "prescription 1");
        rx1 = Ok(await care.FinalizePrescriptionAsync(a.Doctor, rx1.Id, new(null, null), null, ct), "finalise 1");
        Ok(await pharmacy.DispenseAsync(a.Store, rx1.Id, new(rx1.Items.Select(i => new MedDispenseLine(i.Id, i.Quantity)).ToList(), "Explained the doses in Bangla.", null), null, ct), "dispense 1");

        // 2. Dyspepsia: prescription finalised and waiting in the dispensing queue.
        var v2 = await Visit(ops[1].Id, "WALK_IN", "Burning pain in the upper stomach after lunch",
            new(36.8m, 78, 112, 72, null, 99, null, null, 4, "ROUTINE", null));
        Ok(await care.CompleteVisitAsync(a.Doctor, v2, new(null, "Dyspepsia", "Small regular meals, avoid oily food, omeprazole before breakfast.", "RETURNED_TO_WORK", null, null, null), null, ct), "visit 2");
        var rx2 = Ok(await care.CreatePrescriptionAsync(a.Doctor, new(org.FactoryId, null, v2, null,
            new[] { Item("OMP-20", "1 capsule", "1+0+0 before breakfast", 7, 7, null) }, null), null, ct), "prescription 2");
        Ok(await care.FinalizePrescriptionAsync(a.Doctor, rx2.Id, new(null, null), null, ct), "finalise 2");

        // 3. Dizziness in a worker with anaemia: the doctor is with her now.
        var v3 = await Visit(ops[2].Id, "WALK_IN", "Dizziness and tiredness at the machine",
            new(36.6m, 102, 100, 64, 18, 98, 46m, 152m, null, "URGENT", "Pale; skipped breakfast."));
        Ok(await care.ConsultAsync(a.Doctor, v3, new("Known anaemia; has not taken iron for two weeks.", null, null, null), null, ct), "visit 3 consultation");

        // 4. A small cut, dressed, back to work (also an occupational injury below).
        var v4 = await Visit(ops[3].Id, "WALK_IN", "Cut on the left index finger from scissors",
            new(null, 80, null, null, null, null, null, null, 2, "ROUTINE", "1 cm superficial cut, bleeding stopped with pressure."));
        Ok(await care.CompleteVisitAsync(a.Doctor, v4, new(null, "Superficial laceration, left index finger", "Cleaned with povidone-iodine and dressed. Keep dry for 2 days.",
            "RETURNED_TO_WORK", null, null, null), null, ct), "visit 4");

        // 5. Asthma not settling: referred; the coordinator has arranged transport.
        var v5 = await Visit(ops[4].Id, "WALK_IN", "Chest tightness and wheeze since the morning",
            new(37.1m, 112, 126, 80, 28, 92, null, null, 5, "URGENT", "Audible wheeze, speaking in short sentences."));
        Ok(await care.CompleteVisitAsync(a.Officer, v5, new("Two puffs of salbutamol given twice at the centre, partial relief only.", "Acute asthma exacerbation, not settling",
            "Refer for nebulisation and assessment.", "REFERRED", null, null, null), null, ct), "visit 5");
        var hospital = await db.Hospitals.AsNoTracking().Where(h => h.FactoryId == org.FactoryId && h.Name == "Konabari General Hospital").Select(h => h.Id).FirstAsync(ct);
        var referral = Ok(await emergency.CreateReferralAsync(a.Officer, new(org.FactoryId, null, hospital, v5, null, "URGENT",
            "Asthma not responding to salbutamol at the factory medical centre.", "SpO2 92%, RR 28, pulse 112. Salbutamol 4 puffs given."), null, ct), "referral");
        Ok(await emergency.UpdateReferralAsync(a.Coordinator, referral.Summary.Id, new("ARRANGED", "Factory ambulance", "Shahana Pervin (nurse)",
            null, null, null, null, null, null, null), null, ct), "referral arranged");

        // 6. Waiting to be seen.
        await Visit(ops[5].Id, "WALK_IN", "Lower back pain after the long shift", null);

        // Appointments: one booked with the doctor, one requested by the demo worker.
        Ok(await care.CreateAppointmentAsync(a.Nurse, new(org.FactoryId, ops[6].Id, "CONSULTATION", "Recurring headaches for two weeks", null,
            Utc(NextWorkingDay(_today), 10, 0), 15, a.Doctor.UserId, null), null, ct), "appointment");
        Ok(await care.SelfRequestAppointmentAsync(a.Worker, new("CONSULTATION", "চোখ জ্বালা করে, সেলাইয়ের সময় ঝাপসা দেখি (eye strain while sewing)", NextWorkingDay(_today)), null, ct), "self appointment");
    }

    // ── Emergencies ─────────────────────────────────────────────────────────

    private async Task SeedEmergenciesAsync(Org org, People people, CancellationToken ct)
    {
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var db = sp.GetRequiredService<BunonBrainDbContext>();
        if (await db.EmergencyIncidents.AnyAsync(e => e.FactoryId == org.FactoryId, ct)) return;
        var a = await MedActorsAsync(sp, ct);
        var em = sp.GetRequiredService<IMedicalEmergencyService>();
        var (_, ops) = await MedWorkersAsync(db, people, ct);

        // A fainting on line 1: attended, treated on the floor, closed.
        var e1 = Ok(await em.ReportAsync(a.Safety, new(org.FactoryId, ops[7].Id, null, Lines[0], "Sewing floor, line 1, machine 7", "FAINTING",
            "Felt dizzy and fell from the chair at the machine.", null), null, ct), "emergency 1");
        var id1 = e1.Summary.Id;
        Ok(await em.AcknowledgeAsync(a.Nurse, id1, null, ct), "acknowledge 1");
        Ok(await em.UpdateAsync(a.Nurse, id1, new("ON_SCENE", "MINOR", "Conscious, talking, pulse 88.", "Laid flat with legs raised; ORS given.", null), null, ct), "on scene 1");
        Ok(await em.UpdateAsync(a.Nurse, id1, new("TREATED_ON_SITE", null, "Recovered after 20 minutes of rest.", null, null), null, ct), "treated 1");
        Ok(await em.CloseAsync(a.Nurse, id1, new("Recovered after rest and ORS; went back to work. Advised not to skip breakfast.", null, null, null), null, ct), "close 1");

        // A burn at the ironing table: first aid, then referred to the burn centre.
        var e2 = Ok(await em.ReportAsync(a.Safety, new(org.FactoryId, ops[8].Id, null, null, "Finishing floor, ironing table 3", "BURN",
            "Steam iron burn on the right forearm.", null), null, ct), "emergency 2");
        var id2 = e2.Summary.Id;
        Ok(await em.AcknowledgeAsync(a.Nurse, id2, null, ct), "acknowledge 2");
        Ok(await em.UpdateAsync(a.Nurse, id2, new("ON_SCENE", "MODERATE", "Blistering burn about 6 x 4 cm.", "Cooled under running water for 20 minutes, covered with a sterile dressing.", null), null, ct), "on scene 2");
        var burns = await db.Hospitals.AsNoTracking().Where(h => h.FactoryId == org.FactoryId && h.Name == "Shapla Burn & Trauma Centre").Select(h => h.Id).FirstAsync(ct);
        Ok(await em.ReferAsync(a.Nurse, id2, new(burns, "URGENT", "Partial-thickness burn on the right forearm for dressing and assessment.", "Factory ambulance", "Line supervisor"), null, ct), "refer 2");

        // An injured visitor on the cutting floor: just acknowledged, still active.
        var e3 = Ok(await em.ReportAsync(a.Safety, new(org.FactoryId, null, "Buyer's visitor, male, about 40", null, "Cutting floor, near the store door", "INJURY",
            "Hand cut on a fabric cutter blade.", "+880 1700-000301"), null, ct), "emergency 3");
        Ok(await em.AcknowledgeAsync(a.Nurse, e3.Summary.Id, null, ct), "acknowledge 3");
    }

    // ── Checkups ────────────────────────────────────────────────────────────

    private async Task SeedCheckupsAsync(Org org, People people, CancellationToken ct)
    {
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var db = sp.GetRequiredService<BunonBrainDbContext>();
        if (await db.CheckupCampaigns.AnyAsync(c => c.FactoryId == org.FactoryId, ct)) return;
        var a = await MedActorsAsync(sp, ct);
        var checkups = sp.GetRequiredService<IMedicalCheckupService>();

        var bp = Ok(await checkups.SaveCampaignAsync(a.Admin, null, new(org.FactoryId, "Blood pressure screening, sewing line 1", "BP_SCREENING",
            "Blood pressure, pulse, weight and height for every operator on line 1.", _today, _today.AddDays(14), null), null, ct), "BP campaign");
        var id = bp.Campaign.Id;
        Ok(await checkups.AddWorkersAsync(a.Admin, id, new(null, null, Lines[0], _today), null, ct), "BP campaign workers");
        var detail = Ok(await checkups.SetCampaignStatusAsync(a.Admin, id, "IN_PROGRESS", null, ct), "BP campaign start");

        var records = detail.Records.OrderBy(r => r.Worker.WorkerCode, StringComparer.Ordinal).ToList();
        var measured = new List<Guid>();
        for (var i = 0; i < Math.Min(6, records.Count); i++)
        {
            var sys = 108 + i * 6; var dia = 70 + i * 3;
            Ok(await checkups.MeasureAsync(a.Nurse, records[i].Id, new(sys, dia, 72 + i * 2, 36.6m, 150m + i * 2, 48m + i * 3, null, null, null, null,
                i == 5 ? "BP high on two readings, 10 minutes apart." : null, null), null, ct), "measure");
            measured.Add(records[i].Id);
        }
        if (records.Count > 6) Ok(await checkups.AbsentAsync(a.Nurse, records[6].Id, null, ct), "absent");
        for (var i = 0; i < Math.Min(3, measured.Count); i++)
            Ok(await checkups.ReviewAsync(a.Doctor, measured[i], new("NORMAL", "Within normal limits.", null, null), null, ct), "review");
        if (measured.Count == 6)
            Ok(await checkups.ReviewAsync(a.Doctor, measured[5], new("NEEDS_FOLLOW_UP", "Raised BP (138/85). Recheck in one week; less salt.", _today.AddDays(7), null), null, ct), "review follow-up");

        // The next one, still being planned.
        var next = _today.AddDays(30);
        Ok(await checkups.SaveCampaignAsync(a.Admin, null, new(org.FactoryId, "Anaemia screening for women workers", "ANAEMIA",
            "Haemoglobin check with iron and folic acid for those below 11 g/dL.", next, next.AddDays(10), null), null, ct), "anaemia campaign");
    }

    // ── Awareness ───────────────────────────────────────────────────────────

    private async Task SeedAwarenessAsync(Org org, People people, CancellationToken ct)
    {
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var db = sp.GetRequiredService<BunonBrainDbContext>();
        if (await db.AwarenessContent.AnyAsync(c => c.FactoryId == org.FactoryId, ct)) return;
        var a = await MedActorsAsync(sp, ct);
        var welfare = sp.GetRequiredService<IMedicalWelfareService>();

        // Bangla first; English for managers and auditors.
        var content = new (string Cat, string TitleBn, string BodyBn, string TitleEn, string BodyEn, bool Published)[]
        {
            ("HEAT_STRESS", "গরমে পানি পান করুন",
                "প্রতি ঘণ্টায় অন্তত এক গ্লাস পানি পান করুন। মাথা ঘোরা, অতিরিক্ত ঘাম বা বমি ভাব হলে সাথে সাথে সুপারভাইজার বা মেডিকেল সেন্টারে জানান।",
                "Drink water in the heat", "Drink at least one glass of water every hour. Tell your supervisor or the medical centre at once if you feel dizzy, sweat heavily or feel sick.", true),
            ("HYGIENE", "সঠিকভাবে হাত ধোয়া",
                "খাবারের আগে ও টয়লেট ব্যবহারের পরে সাবান দিয়ে অন্তত ২০ সেকেন্ড হাত ধুয়ে নিন।",
                "Washing hands properly", "Wash your hands with soap for at least 20 seconds before eating and after using the toilet.", true),
            ("WOMENS_HEALTH", "রক্তস্বল্পতা প্রতিরোধ",
                "আয়রনসমৃদ্ধ খাবার (শাক, ডাল, ডিম, কলিজা) নিয়মিত খান। দুর্বলতা বা মাথা ঘোরা থাকলে মেডিকেল সেন্টারে হিমোগ্লোবিন পরীক্ষা করান।",
                "Preventing anaemia", "Eat iron-rich food (greens, lentils, eggs, liver) regularly. If you feel weak or dizzy, get your haemoglobin checked at the medical centre.", true),
            ("POSTURE", "সেলাইয়ের সময় সঠিক ভঙ্গি",
                "পিঠ সোজা রেখে বসুন, পা মেঝেতে রাখুন। প্রতি ঘণ্টায় এক মিনিট দাঁড়িয়ে হাত ও কাঁধ নাড়ান।",
                "Sitting right at the machine", "Sit with your back straight and feet on the floor. Every hour, stand for a minute and move your arms and shoulders.", true),
            ("FIRST_AID", "আগুনে পোড়ার প্রাথমিক চিকিৎসা",
                "পোড়া জায়গায় ২০ মিনিট ঠান্ডা চলমান পানি দিন। বরফ, টুথপেস্ট বা তেল লাগাবেন না। পরিষ্কার কাপড়ে ঢেকে মেডিকেল সেন্টারে আসুন।",
                "First aid for burns", "Cool the burn under running water for 20 minutes. No ice, toothpaste or oil. Cover it with a clean cloth and come to the medical centre.", false),
        };
        var ids = new Dictionary<string, Guid>(StringComparer.Ordinal);
        foreach (var c in content)
            ids[c.Cat] = Ok(await welfare.SaveContentAsync(a.Welfare, null, new(org.FactoryId, c.Cat, c.TitleBn, c.TitleEn, c.BodyBn, c.BodyEn, c.Published, null), null, ct), $"content {c.Cat}").Id;

        // Held today on the sewing floor, with attendance and feedback.
        var held = Ok(await welfare.SaveAwarenessCampaignAsync(a.Welfare, null, new(org.FactoryId, ids["HEAT_STRESS"], "গরমে সুস্থ থাকুন (Staying well in the heat)", "HEAT_STRESS",
            _today, "Sewing floor canteen", "Shahana Pervin (nurse)", org.Departments["SEW"], null, "HELD", null), null, ct), "session held");
        var attended = Ok(await welfare.RecordAttendanceAsync(a.Welfare, held.Campaign.Id, new(null, org.Departments["SEW"], true), null, ct), "attendance");
        var (linked, _) = await MedWorkersAsync(db, people, ct);
        var ratings = new (int Rating, string Text)[] { (5, "খুব কাজের কথা, পানির বোতল রাখব।"), (4, "Useful; please do it again in summer."), (5, "ভালো লেগেছে।") };
        var others = attended.Participants.Where(p => p.Worker.Id != linked).Take(ratings.Length).ToList();
        for (var i = 0; i < others.Count; i++)
            Ok(await welfare.RecordFeedbackAsync(a.Welfare, others[i].Id, new(ratings[i].Rating, ratings[i].Text), null, ct), "session feedback");

        // Planned for the finishing floor.
        Ok(await welfare.SaveAwarenessCampaignAsync(a.Welfare, null, new(org.FactoryId, ids["HYGIENE"], "হাত ধোয়া ও খাবারের পরিচ্ছন্নতা (Hand washing)", "HYGIENE",
            NextWorkingDay(NextWorkingDay(_today)), "Finishing floor", "Rumana Afroz (welfare)", org.Departments["FIN"], null, null, null), null, ct), "session planned");
    }

    // ── Complaints and requests ─────────────────────────────────────────────

    private async Task SeedComplaintsAsync(Org org, People people, CancellationToken ct)
    {
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var db = sp.GetRequiredService<BunonBrainDbContext>();
        if (await db.HealthcareComplaints.AnyAsync(c => c.FactoryId == org.FactoryId, ct)) return;
        var a = await MedActorsAsync(sp, ct);
        var welfare = sp.GetRequiredService<IMedicalWelfareService>();
        var (_, ops) = await MedWorkersAsync(db, people, ct);

        // From the demo worker, being looked into.
        var own = Ok(await welfare.SelfComplaintAsync(a.Worker, new("SERVICE_COMPLAINT", "দুপুরের বিরতিতে অনেকক্ষণ অপেক্ষা",
            "দুপুরের বিরতিতে মেডিকেল সেন্টারে অনেকক্ষণ অপেক্ষা করতে হয়, বিরতি শেষ হয়ে যায়। (Long wait at the medical centre in the lunch break.)", false), null, ct), "own complaint");
        Ok(await welfare.ActOnComplaintAsync(a.Welfare, own.Id, new("ASSIGN", a.Welfare.UserId, null, "I'll check the lunch-time queue with the nurse.", null, null), null, ct), "assign");
        Ok(await welfare.ActOnComplaintAsync(a.Welfare, own.Id, new("STATUS", null, "INVESTIGATING", "Counting visits 13:00–14:00 this week.", null, null), null, ct), "investigate");

        // Welfare help recorded for a worker, resolved.
        var help = Ok(await welfare.CreateComplaintAsync(a.Welfare, new(org.FactoryId, ops[9].Id, false, "WELFARE_ASSISTANCE", "Help with her mother's hospital bill",
            "Mother admitted with pneumonia; the family can't pay the hospital bill.", "HIGH"), null, ct), "welfare request");
        Ok(await welfare.ActOnComplaintAsync(a.Welfare, help.Summary.Id, new("STATUS", null, "RESOLVED", null,
            "Support from the factory welfare fund approved by HR; paid to the hospital directly.", null), null, ct), "resolve");

        // Anonymous thanks.
        Ok(await welfare.SelfComplaintAsync(a.Worker, new("FEEDBACK", "নার্স আপাকে ধন্যবাদ", "জ্বরের সময় নার্স আপা খুব যত্ন নিয়েছেন। (Thanks to the nurse for her care.)", true), null, ct), "feedback");
    }

    // ── Occupational health ─────────────────────────────────────────────────

    private async Task SeedOccupationalAsync(Org org, People people, CancellationToken ct)
    {
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var db = sp.GetRequiredService<BunonBrainDbContext>();
        if (await db.OccupationalIncidents.AnyAsync(o => o.FactoryId == org.FactoryId, ct)) return;
        var a = await MedActorsAsync(sp, ct);
        var welfare = sp.GetRequiredService<IMedicalWelfareService>();
        var (_, ops) = await MedWorkersAsync(db, people, ct);

        // Heat in the ironing section, with corrective actions (one done).
        var heat = Ok(await welfare.SaveOccupationalAsync(a.Safety, null, new(org.FactoryId, null, "HEAT_EXPOSURE", Utc(_today.AddDays(-3), 14, 30), "Finishing floor, ironing section",
            null, org.Departments["FIN"], "Afternoon temperature in the ironing section reached 34.5 °C; two ironmen reported dizziness.", null, "MINOR", 0, 34.5m, "°C",
            "Exhaust fans 2 and 3 not working.", "ACTION_PLANNED", null, null, null), null, ct), "heat exposure");
        var hid = heat.Summary.Id;
        Ok(await welfare.AddCorrectiveActionAsync(a.Safety, hid, new("Repair exhaust fans 2 and 3", "Maintenance (Jahangir Alam)", _today.AddDays(3)), null, ct), "action 1");
        var withWater = Ok(await welfare.AddCorrectiveActionAsync(a.Safety, hid, new("Put a drinking-water point at the ironing section", "Admin", _today.AddDays(7)), null, ct), "action 2");
        var water = withWater.Actions.First(x => x.Action.StartsWith("Put a drinking-water", StringComparison.Ordinal));
        Ok(await welfare.CompleteCorrectiveActionAsync(a.Safety, water.Id, null, ct), "action 2 done");

        // The scissors cut seen at the clinic, under investigation.
        var visit = await db.MedicalVisits.AsNoTracking().Where(v => v.FactoryId == org.FactoryId && v.WorkerId == ops[3].Id).Select(v => (Guid?)v.Id).FirstOrDefaultAsync(ct);
        Ok(await welfare.SaveOccupationalAsync(a.Safety, null, new(org.FactoryId, ops[3].Id, "INJURY", _now.AddHours(-2), "Sewing floor, line 1", Lines[0], org.Departments["SEW"],
            "Cut on the left index finger while trimming threads with scissors.", "Left index finger", "MINOR", 0, null, null,
            "Blunt scissors needed extra force.", "INVESTIGATING", null, visit, null), null, ct), "injury");

        // A near miss on the cutting floor, just reported.
        Ok(await welfare.SaveOccupationalAsync(a.Safety, null, new(org.FactoryId, null, "NEAR_MISS", _now.AddHours(-26), "Cutting floor, table 2", null, org.Departments["CUT"],
            "Straight-knife cutter left running without the blade guard during the break.", null, "MINOR", 0, null, null, null, null, null, null, null), null, ct), "near miss");
    }
}
