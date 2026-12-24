using BunonBrain.Api.Authorization;
using BunonBrain.Api.Middleware;
using BunonBrain.Application.Abstractions.Interfaces;
using BunonBrain.Application.Access;
using BunonBrain.Application.Dtos.Access;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using P = BunonBrain.Application.Access.Permissions;

namespace BunonBrain.Api.Controllers;

/// <summary>Shared bits of the medical controllers (<c>/api/medical</c>). See MEDICAL.md.</summary>
public abstract class MedicalControllerBase : ControllerBase
{
    protected string Trace => HttpContext.TraceIdentifier;
    protected IActionResult BadId() => AccessResults.Problem(this, StatusCodes.Status404NotFound, "Not found", "not_found", "No such record.");

    /// <summary>Medical responses are never cached by a browser or proxy.</summary>
    protected IActionResult R<T>(AccessResult<T> r, Func<T, string>? location = null)
    {
        Response.Headers["Cache-Control"] = "private, no-store";
        return location is null ? AccessResults.From(this, r) : AccessResults.From(this, r, location);
    }

    protected async Task<IActionResult> WithId<T>(string id, Func<Guid, Task<AccessResult<T>>> f) => Guid.TryParse(id, out var g) ? R(await f(g)) : BadId();
}

/// <summary>Worker medical profiles, visits, prescriptions, appointments, follow-ups and the worker's own health page.</summary>
[ApiController]
[Route("api/medical")]
public class MedicalCareController : MedicalControllerBase
{
    private readonly IMedicalCareService _svc;
    public MedicalCareController(IMedicalCareService svc) { _svc = svc; }

    [HttpGet("workers")]
    [RequirePermission(P.MedicalRecordsView, P.MedicalAppointmentsManage, P.MedicalEmergencyReport, P.MedicalComplaintsManage, P.MedicalOccupationalManage,
        P.MedicalCheckupsManage, P.MedicalAwarenessManage, P.MedicalReferralsManage)]
    public async Task<IActionResult> Workers([FromQuery] Guid? factoryId, [FromQuery] string? q, CancellationToken ct) =>
        R(await _svc.SearchWorkersAsync(this.Caller(), factoryId, q, ct));

    [HttpGet("org")]
    [RequirePermission(P.MedicalView, P.MedicalEmergencyReport)]
    public async Task<IActionResult> Org([FromQuery] Guid? factoryId, CancellationToken ct) => R(await _svc.OrgAsync(this.Caller(), factoryId, ct));

    [HttpGet("staff")]
    [RequirePermission(P.MedicalRecordsView, P.MedicalAppointmentsManage, P.MedicalComplaintsManage, P.MedicalReferralsManage)]
    public async Task<IActionResult> Staff([FromQuery] Guid? factoryId, [FromQuery] string? kind, CancellationToken ct) =>
        R(await _svc.StaffAsync(this.Caller(), factoryId, kind, ct));

    // Profiles
    [HttpGet("profiles")]
    [RequirePermission(P.MedicalRecordsView)]
    public async Task<IActionResult> Profiles([FromQuery] Guid? factoryId, [FromQuery] string? q, [FromQuery] int? page, [FromQuery] int? pageSize, CancellationToken ct) =>
        R(await _svc.ProfilesAsync(this.Caller(), factoryId, q, page ?? 1, pageSize ?? 25, ct));

    [HttpGet("profiles/{workerId}")]
    [RequirePermission(P.MedicalRecordsView)]
    public Task<IActionResult> Profile([FromRoute] string workerId, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, CancellationToken ct) =>
        WithId(workerId, g => _svc.ProfileAsync(this.Caller(), g, from, to, Trace, ct));

    [HttpPut("profiles/{workerId}")]
    [RequirePermission(P.MedicalRecordsManage)]
    public Task<IActionResult> SaveProfile([FromRoute] string workerId, [FromBody] MedProfileWrite body, CancellationToken ct) =>
        WithId(workerId, g => _svc.SaveProfileAsync(this.Caller(), g, body, Trace, ct));

    [HttpPost("profiles/{workerId}/consents")]
    [RequirePermission(P.MedicalRecordsManage)]
    public Task<IActionResult> Consent([FromRoute] string workerId, [FromBody] MedConsentWrite body, CancellationToken ct) =>
        WithId(workerId, g => _svc.RecordConsentAsync(this.Caller(), g, body, Trace, ct));

    [HttpPost("consents/{id}/withdraw")]
    [RequirePermission(P.MedicalRecordsManage)]
    public Task<IActionResult> WithdrawConsent([FromRoute] string id, CancellationToken ct) => WithId(id, g => _svc.WithdrawConsentAsync(this.Caller(), g, Trace, ct));

    // Visits
    [HttpGet("visits")]
    [RequirePermission(P.MedicalRecordsView)]
    public async Task<IActionResult> Visits([FromQuery] Guid? factoryId, [FromQuery] string? status, [FromQuery] string? q, [FromQuery] Guid? workerId,
        [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, [FromQuery] int? page, [FromQuery] int? pageSize, CancellationToken ct) =>
        R(await _svc.VisitsAsync(this.Caller(), new MedVisitQuery(factoryId, status, q, workerId, from, to, page ?? 1, pageSize ?? 25), ct));

    [HttpGet("visits/{id}")]
    [RequirePermission(P.MedicalRecordsView)]
    public Task<IActionResult> Visit([FromRoute] string id, CancellationToken ct) => WithId(id, g => _svc.VisitAsync(this.Caller(), g, Trace, ct));

    [HttpPost("visits")]
    [RequirePermission(P.MedicalRecordsManage)]
    public async Task<IActionResult> CreateVisit([FromBody] MedVisitCreate body, CancellationToken ct) =>
        R(await _svc.CreateVisitAsync(this.Caller(), body, Trace, ct), v => $"/api/medical/visits/{v.Id}");

    [HttpPost("visits/{id}/assessments")]
    [RequirePermission(P.MedicalRecordsManage)]
    public Task<IActionResult> Assess([FromRoute] string id, [FromBody] MedAssessmentWrite body, CancellationToken ct) => WithId(id, g => _svc.AssessAsync(this.Caller(), g, body, Trace, ct));

    [HttpPut("visits/{id}/consultation")]
    [RequirePermission(P.MedicalClinicalDecide)]
    public Task<IActionResult> Consult([FromRoute] string id, [FromBody] MedConsultationWrite body, CancellationToken ct) => WithId(id, g => _svc.ConsultAsync(this.Caller(), g, body, Trace, ct));

    [HttpPost("visits/{id}/complete")]
    [RequirePermission(P.MedicalClinicalDecide)]
    public Task<IActionResult> Complete([FromRoute] string id, [FromBody] MedVisitComplete body, CancellationToken ct) => WithId(id, g => _svc.CompleteVisitAsync(this.Caller(), g, body, Trace, ct));

    [HttpPost("visits/{id}/cancel")]
    [RequirePermission(P.MedicalRecordsManage)]
    public Task<IActionResult> CancelVisit([FromRoute] string id, [FromBody] MedReasonBody? body, CancellationToken ct) => WithId(id, g => _svc.CancelVisitAsync(this.Caller(), g, body?.Reason, Trace, ct));

    // Prescriptions
    [HttpGet("prescriptions")]
    [RequirePermission(P.MedicalRecordsView, P.MedicalPharmacyDispense)]
    public async Task<IActionResult> Prescriptions([FromQuery] Guid? factoryId, [FromQuery] string? status, [FromQuery] Guid? workerId, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, [FromQuery] int? page, [FromQuery] int? pageSize, CancellationToken ct) =>
        R(await _svc.PrescriptionsAsync(this.Caller(), factoryId, status, workerId, page ?? 1, pageSize ?? 25, from, to, ct));

    [HttpGet("prescriptions/{id}")]
    [RequirePermission(P.MedicalRecordsView, P.MedicalPharmacyDispense)]
    public Task<IActionResult> Prescription([FromRoute] string id, CancellationToken ct) => WithId(id, g => _svc.PrescriptionAsync(this.Caller(), g, Trace, ct));

    [HttpPost("prescriptions")]
    [RequirePermission(P.MedicalRecordsManage, P.MedicalPrescribe)]
    public async Task<IActionResult> CreatePrescription([FromBody] MedPrescriptionWrite body, CancellationToken ct) =>
        R(await _svc.CreatePrescriptionAsync(this.Caller(), body, Trace, ct), p => $"/api/medical/prescriptions/{p.Id}");

    [HttpPut("prescriptions/{id}")]
    [RequirePermission(P.MedicalRecordsManage, P.MedicalPrescribe)]
    public Task<IActionResult> UpdatePrescription([FromRoute] string id, [FromBody] MedPrescriptionWrite body, CancellationToken ct) =>
        WithId(id, g => _svc.UpdatePrescriptionAsync(this.Caller(), g, body, Trace, ct));

    [HttpPost("prescriptions/{id}/finalize")]
    [RequirePermission(P.MedicalPrescribe)]
    public Task<IActionResult> Finalize([FromRoute] string id, [FromBody] MedPrescriptionFinalize? body, CancellationToken ct) =>
        WithId(id, g => _svc.FinalizePrescriptionAsync(this.Caller(), g, body ?? new MedPrescriptionFinalize(null, null), Trace, ct));

    [HttpPost("prescriptions/{id}/cancel")]
    [RequirePermission(P.MedicalPrescribe)]
    public Task<IActionResult> CancelPrescription([FromRoute] string id, [FromBody] MedReasonBody? body, CancellationToken ct) =>
        WithId(id, g => _svc.CancelPrescriptionAsync(this.Caller(), g, body?.Reason, Trace, ct));

    // Appointments
    [HttpGet("appointments")]
    [RequirePermission(P.MedicalAppointmentsManage, P.MedicalRecordsView)]
    public async Task<IActionResult> Appointments([FromQuery] Guid? factoryId, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, [FromQuery] string? status, [FromQuery] Guid? workerId,
        [FromQuery] int? page, [FromQuery] int? pageSize, CancellationToken ct) =>
        R(await _svc.AppointmentsAsync(this.Caller(), new MedAppointmentQuery(factoryId, from, to, status, workerId, page ?? 1, pageSize ?? 50), ct));

    [HttpPost("appointments")]
    [RequirePermission(P.MedicalAppointmentsManage)]
    public async Task<IActionResult> CreateAppointment([FromBody] MedAppointmentCreate body, CancellationToken ct) => R(await _svc.CreateAppointmentAsync(this.Caller(), body, Trace, ct));

    [HttpPost("appointments/{id}/schedule")]
    [RequirePermission(P.MedicalAppointmentsManage)]
    public Task<IActionResult> Schedule([FromRoute] string id, [FromBody] MedAppointmentSchedule body, CancellationToken ct) => WithId(id, g => _svc.ScheduleAppointmentAsync(this.Caller(), g, body, Trace, ct));

    [HttpPost("appointments/{id}/cancel")]
    [RequirePermission(P.MedicalAppointmentsManage)]
    public Task<IActionResult> CancelAppointment([FromRoute] string id, [FromBody] MedReasonBody? body, CancellationToken ct) =>
        WithId(id, g => _svc.CancelAppointmentAsync(this.Caller(), g, body?.Reason, Trace, ct));

    [HttpPost("appointments/{id}/no-show")]
    [RequirePermission(P.MedicalAppointmentsManage)]
    public Task<IActionResult> NoShow([FromRoute] string id, CancellationToken ct) => WithId(id, g => _svc.NoShowAsync(this.Caller(), g, Trace, ct));

    [HttpPost("appointments/{id}/check-in")]
    [RequirePermission(P.MedicalAppointmentsManage)]
    public Task<IActionResult> CheckIn([FromRoute] string id, CancellationToken ct) => WithId(id, g => _svc.CheckInAsync(this.Caller(), g, Trace, ct));

    // Follow-ups
    [HttpGet("follow-ups")]
    [RequirePermission(P.MedicalRecordsView, P.MedicalAppointmentsManage)]
    public async Task<IActionResult> FollowUps([FromQuery] Guid? factoryId, [FromQuery] string? status, [FromQuery] bool? dueOnly, [FromQuery] Guid? workerId,
        [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, [FromQuery] int? page, [FromQuery] int? pageSize, CancellationToken ct) =>
        R(await _svc.FollowUpsAsync(this.Caller(), new MedFollowUpQuery(factoryId, status, dueOnly ?? false, workerId, page ?? 1, pageSize ?? 50, from, to), ct));

    [HttpPost("follow-ups")]
    [RequirePermission(P.MedicalRecordsManage)]
    public async Task<IActionResult> CreateFollowUp([FromBody] MedFollowUpCreate body, CancellationToken ct) => R(await _svc.CreateFollowUpAsync(this.Caller(), body, Trace, ct));

    [HttpPost("follow-ups/{id}/status")]
    [RequirePermission(P.MedicalRecordsManage)]
    public Task<IActionResult> FollowUpStatus([FromRoute] string id, [FromBody] MedFollowUpStatus body, CancellationToken ct) => WithId(id, g => _svc.SetFollowUpStatusAsync(this.Caller(), g, body, Trace, ct));

    // The worker's own health page.
    [HttpGet("me")]
    [RequirePermission(P.SelfView)]
    public async Task<IActionResult> Me([FromQuery] DateOnly? from, [FromQuery] DateOnly? to, CancellationToken ct) => R(await _svc.SelfAsync(this.Caller(), from, to, ct));

    [HttpPost("me/appointments")]
    [RequirePermission(P.SelfView)]
    public async Task<IActionResult> MyAppointment([FromBody] MedSelfAppointment body, CancellationToken ct) => R(await _svc.SelfRequestAppointmentAsync(this.Caller(), body, Trace, ct));

    [HttpPost("me/appointments/{id}/cancel")]
    [RequirePermission(P.SelfView)]
    public Task<IActionResult> CancelMyAppointment([FromRoute] string id, CancellationToken ct) => WithId(id, g => _svc.SelfCancelAppointmentAsync(this.Caller(), g, Trace, ct));
}

/// <summary>Emergencies (live to the medical team over <c>/hubs/medical</c>), the hospital directory and referrals.</summary>
[ApiController]
[Route("api/medical")]
public class MedicalEmergencyController : MedicalControllerBase
{
    private readonly IMedicalEmergencyService _svc;
    public MedicalEmergencyController(IMedicalEmergencyService svc) { _svc = svc; }

    [HttpGet("emergencies")]
    [RequirePermission(P.MedicalEmergencyReport, P.MedicalEmergencyRespond)]
    public async Task<IActionResult> Emergencies([FromQuery] Guid? factoryId, [FromQuery] string? status, [FromQuery] bool? active, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, [FromQuery] int? page, [FromQuery] int? pageSize, CancellationToken ct) =>
        R(await _svc.EmergenciesAsync(this.Caller(), factoryId, status, active ?? false, page ?? 1, pageSize ?? 25, from, to, ct));

    [HttpGet("emergencies/{id}")]
    [RequirePermission(P.MedicalEmergencyReport, P.MedicalEmergencyRespond)]
    public Task<IActionResult> Emergency([FromRoute] string id, CancellationToken ct) => WithId(id, g => _svc.EmergencyAsync(this.Caller(), g, ct));

    [HttpPost("emergencies")]
    [RequirePermission(P.MedicalEmergencyReport)]
    public async Task<IActionResult> Report([FromBody] MedEmergencyCreate body, CancellationToken ct) =>
        R(await _svc.ReportAsync(this.Caller(), body, Trace, ct), e => $"/api/medical/emergencies/{e.Summary.Id}");

    [HttpPost("emergencies/{id}/acknowledge")]
    [RequirePermission(P.MedicalEmergencyRespond)]
    public Task<IActionResult> Acknowledge([FromRoute] string id, CancellationToken ct) => WithId(id, g => _svc.AcknowledgeAsync(this.Caller(), g, Trace, ct));

    [HttpPost("emergencies/{id}/update")]
    [RequirePermission(P.MedicalEmergencyRespond)]
    public Task<IActionResult> Update([FromRoute] string id, [FromBody] MedEmergencyStatusWrite body, CancellationToken ct) => WithId(id, g => _svc.UpdateAsync(this.Caller(), g, body, Trace, ct));

    [HttpPost("emergencies/{id}/notes")]
    [RequirePermission(P.MedicalEmergencyRespond)]
    public Task<IActionResult> Note([FromRoute] string id, [FromBody] MedNoteBody body, CancellationToken ct) => WithId(id, g => _svc.NoteAsync(this.Caller(), g, body?.Note, Trace, ct));

    [HttpPost("emergencies/{id}/visit")]
    [RequirePermission(P.MedicalEmergencyRespond)]
    public Task<IActionResult> OpenVisit([FromRoute] string id, CancellationToken ct) => WithId(id, g => _svc.OpenVisitAsync(this.Caller(), g, Trace, ct));

    [HttpPost("emergencies/{id}/refer")]
    [RequirePermission(P.MedicalEmergencyRespond)]
    public Task<IActionResult> Refer([FromRoute] string id, [FromBody] MedEmergencyReferral body, CancellationToken ct) => WithId(id, g => _svc.ReferAsync(this.Caller(), g, body, Trace, ct));

    [HttpPost("emergencies/{id}/close")]
    [RequirePermission(P.MedicalEmergencyRespond)]
    public Task<IActionResult> Close([FromRoute] string id, [FromBody] MedEmergencyClose body, CancellationToken ct) => WithId(id, g => _svc.CloseAsync(this.Caller(), g, body, Trace, ct));

    [HttpPost("emergencies/{id}/cancel")]
    [RequirePermission(P.MedicalEmergencyRespond)]
    public Task<IActionResult> Cancel([FromRoute] string id, [FromBody] MedReasonBody? body, CancellationToken ct) => WithId(id, g => _svc.CancelAsync(this.Caller(), g, body?.Reason, Trace, ct));

    /// <summary>The manual procedure and phone numbers, for when the system or the network is down.</summary>
    [HttpGet("emergency-fallback")]
    [RequirePermission(P.MedicalEmergencyReport, P.MedicalEmergencyRespond, P.MedicalView, P.SelfView)]
    public async Task<IActionResult> Fallback([FromQuery] Guid? factoryId, CancellationToken ct) => R(await _svc.FallbackAsync(this.Caller(), factoryId, ct));

    [HttpPost("me/emergency")]
    [RequirePermission(P.SelfView)]
    public async Task<IActionResult> MyEmergency([FromBody] MedSelfEmergency body, CancellationToken ct) => R(await _svc.SelfReportAsync(this.Caller(), body, Trace, ct));

    // Hospitals
    [HttpGet("hospitals")]
    [RequirePermission(P.MedicalReferralsManage, P.MedicalClinicalDecide, P.MedicalEmergencyRespond, P.MedicalSettingsManage)]
    public async Task<IActionResult> Hospitals([FromQuery] Guid? factoryId, [FromQuery] bool? includeInactive, CancellationToken ct) =>
        R(await _svc.HospitalsAsync(this.Caller(), factoryId, includeInactive ?? false, ct));

    [HttpPost("hospitals")]
    [RequirePermission(P.MedicalReferralsManage, P.MedicalSettingsManage)]
    public async Task<IActionResult> CreateHospital([FromBody] MedHospitalWrite body, CancellationToken ct) => R(await _svc.SaveHospitalAsync(this.Caller(), null, body, Trace, ct));

    [HttpPut("hospitals/{id}")]
    [RequirePermission(P.MedicalReferralsManage, P.MedicalSettingsManage)]
    public Task<IActionResult> UpdateHospital([FromRoute] string id, [FromBody] MedHospitalWrite body, CancellationToken ct) => WithId(id, g => _svc.SaveHospitalAsync(this.Caller(), g, body, Trace, ct));

    // Referrals
    [HttpGet("referrals")]
    [RequirePermission(P.MedicalReferralsManage, P.MedicalRecordsView)]
    public async Task<IActionResult> Referrals([FromQuery] Guid? factoryId, [FromQuery] string? status, [FromQuery] Guid? workerId, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, [FromQuery] int? page, [FromQuery] int? pageSize, CancellationToken ct) =>
        R(await _svc.ReferralsAsync(this.Caller(), factoryId, status, workerId, page ?? 1, pageSize ?? 25, from, to, ct));

    [HttpGet("referrals/{id}")]
    [RequirePermission(P.MedicalReferralsManage, P.MedicalRecordsView)]
    public Task<IActionResult> Referral([FromRoute] string id, CancellationToken ct) => WithId(id, g => _svc.ReferralAsync(this.Caller(), g, Trace, ct));

    [HttpPost("referrals")]
    [RequirePermission(P.MedicalClinicalDecide)]
    public async Task<IActionResult> CreateReferral([FromBody] MedReferralCreate body, CancellationToken ct) =>
        R(await _svc.CreateReferralAsync(this.Caller(), body, Trace, ct), r => $"/api/medical/referrals/{r.Summary.Id}");

    [HttpPost("referrals/{id}/update")]
    [RequirePermission(P.MedicalReferralsManage, P.MedicalClinicalDecide)]
    public Task<IActionResult> UpdateReferral([FromRoute] string id, [FromBody] MedReferralUpdate body, CancellationToken ct) => WithId(id, g => _svc.UpdateReferralAsync(this.Caller(), g, body, Trace, ct));

    [HttpPost("referrals/{id}/cancel")]
    [RequirePermission(P.MedicalReferralsManage, P.MedicalClinicalDecide)]
    public Task<IActionResult> CancelReferral([FromRoute] string id, [FromBody] MedReasonBody? body, CancellationToken ct) => WithId(id, g => _svc.CancelReferralAsync(this.Caller(), g, body?.Reason, Trace, ct));
}

/// <summary>Medicine catalogue, batch stock, the stock ledger, alerts and dispensing.</summary>
[ApiController]
[Route("api/medical/pharmacy")]
public class MedicalPharmacyController : MedicalControllerBase
{
    private readonly IMedicalPharmacyService _svc;
    public MedicalPharmacyController(IMedicalPharmacyService svc) { _svc = svc; }

    [HttpGet("medicines")]
    [RequirePermission(P.MedicalPharmacyView, P.MedicalPrescribe)]
    public async Task<IActionResult> Medicines([FromQuery] Guid? factoryId, [FromQuery] string? q, [FromQuery] string? category, [FromQuery] bool? includeInactive, CancellationToken ct) =>
        R(await _svc.MedicinesAsync(this.Caller(), factoryId, q, category, includeInactive ?? false, ct));

    [HttpPost("medicines")]
    [RequirePermission(P.MedicalPharmacyManage)]
    public async Task<IActionResult> CreateMedicine([FromBody] MedMedicineWrite body, CancellationToken ct) => R(await _svc.SaveMedicineAsync(this.Caller(), null, body, Trace, ct));

    [HttpPut("medicines/{id}")]
    [RequirePermission(P.MedicalPharmacyManage)]
    public Task<IActionResult> UpdateMedicine([FromRoute] string id, [FromBody] MedMedicineWrite body, CancellationToken ct) => WithId(id, g => _svc.SaveMedicineAsync(this.Caller(), g, body, Trace, ct));

    [HttpGet("batches")]
    [RequirePermission(P.MedicalPharmacyView)]
    public async Task<IActionResult> Batches([FromQuery] Guid? factoryId, [FromQuery] Guid? medicineId, [FromQuery] bool? inStock, CancellationToken ct) =>
        R(await _svc.BatchesAsync(this.Caller(), factoryId, medicineId, inStock ?? false, ct));

    [HttpPost("receipts")]
    [RequirePermission(P.MedicalPharmacyManage)]
    public async Task<IActionResult> Receive([FromBody] MedReceiveStock body, CancellationToken ct) => R(await _svc.ReceiveAsync(this.Caller(), body, Trace, ct));

    [HttpPost("adjustments")]
    [RequirePermission(P.MedicalPharmacyManage)]
    public async Task<IActionResult> Adjust([FromBody] MedAdjustStock body, CancellationToken ct) => R(await _svc.AdjustAsync(this.Caller(), body, Trace, ct));

    [HttpGet("transactions")]
    [RequirePermission(P.MedicalPharmacyView)]
    public async Task<IActionResult> Transactions([FromQuery] Guid? factoryId, [FromQuery] Guid? medicineId, [FromQuery] string? kind, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, [FromQuery] int? page, [FromQuery] int? pageSize, CancellationToken ct) =>
        R(await _svc.TransactionsAsync(this.Caller(), factoryId, medicineId, kind, page ?? 1, pageSize ?? 50, from, to, ct));

    [HttpGet("alerts")]
    [RequirePermission(P.MedicalPharmacyView)]
    public async Task<IActionResult> Alerts([FromQuery] Guid? factoryId, CancellationToken ct) => R(await _svc.AlertsAsync(this.Caller(), factoryId, ct));

    [HttpGet("queue")]
    [RequirePermission(P.MedicalPharmacyDispense)]
    public async Task<IActionResult> Queue([FromQuery] Guid? factoryId, CancellationToken ct) => R(await _svc.DispensingQueueAsync(this.Caller(), factoryId, ct));

    [HttpPost("dispense/{prescriptionId}")]
    [RequirePermission(P.MedicalPharmacyDispense)]
    public Task<IActionResult> Dispense([FromRoute] string prescriptionId, [FromBody] MedDispenseRequest body, CancellationToken ct) =>
        WithId(prescriptionId, g => _svc.DispenseAsync(this.Caller(), g, body, Trace, ct));

    [HttpGet("dispensations")]
    [RequirePermission(P.MedicalPharmacyDispense)]
    public async Task<IActionResult> Dispensations([FromQuery] Guid? factoryId, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, [FromQuery] int? page, [FromQuery] int? pageSize, CancellationToken ct) =>
        R(await _svc.DispensationsAsync(this.Caller(), factoryId, from, to, page ?? 1, pageSize ?? 50, ct));
}

/// <summary>Health checkup campaigns.</summary>
[ApiController]
[Route("api/medical/checkups")]
public class MedicalCheckupController : MedicalControllerBase
{
    private readonly IMedicalCheckupService _svc;
    public MedicalCheckupController(IMedicalCheckupService svc) { _svc = svc; }

    [HttpGet("campaigns")]
    [RequirePermission(P.MedicalCheckupsManage, P.MedicalRecordsView)]
    public async Task<IActionResult> Campaigns([FromQuery] Guid? factoryId, [FromQuery] string? status, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, CancellationToken ct) =>
        R(await _svc.CampaignsAsync(this.Caller(), factoryId, status, from, to, ct));

    [HttpGet("campaigns/{id}")]
    [RequirePermission(P.MedicalCheckupsManage, P.MedicalRecordsView)]
    public Task<IActionResult> Campaign([FromRoute] string id, CancellationToken ct) => WithId(id, g => _svc.CampaignAsync(this.Caller(), g, ct));

    [HttpPost("campaigns")]
    [RequirePermission(P.MedicalCheckupsManage)]
    public async Task<IActionResult> CreateCampaign([FromBody] MedCampaignWrite body, CancellationToken ct) =>
        R(await _svc.SaveCampaignAsync(this.Caller(), null, body, Trace, ct), c => $"/api/medical/checkups/campaigns/{c.Campaign.Id}");

    [HttpPut("campaigns/{id}")]
    [RequirePermission(P.MedicalCheckupsManage)]
    public Task<IActionResult> UpdateCampaign([FromRoute] string id, [FromBody] MedCampaignWrite body, CancellationToken ct) => WithId(id, g => _svc.SaveCampaignAsync(this.Caller(), g, body, Trace, ct));

    [HttpPost("campaigns/{id}/status")]
    [RequirePermission(P.MedicalCheckupsManage)]
    public Task<IActionResult> CampaignStatus([FromRoute] string id, [FromBody] MedStatusBody body, CancellationToken ct) => WithId(id, g => _svc.SetCampaignStatusAsync(this.Caller(), g, body?.Status, Trace, ct));

    [HttpPost("campaigns/{id}/workers")]
    [RequirePermission(P.MedicalCheckupsManage)]
    public Task<IActionResult> AddWorkers([FromRoute] string id, [FromBody] MedCampaignWorkers body, CancellationToken ct) => WithId(id, g => _svc.AddWorkersAsync(this.Caller(), g, body, Trace, ct));

    [HttpPost("records/{id}/measure")]
    [RequirePermission(P.MedicalCheckupsManage)]
    public Task<IActionResult> Measure([FromRoute] string id, [FromBody] MedCheckupMeasure body, CancellationToken ct) => WithId(id, g => _svc.MeasureAsync(this.Caller(), g, body, Trace, ct));

    [HttpPost("records/{id}/absent")]
    [RequirePermission(P.MedicalCheckupsManage)]
    public Task<IActionResult> Absent([FromRoute] string id, CancellationToken ct) => WithId(id, g => _svc.AbsentAsync(this.Caller(), g, Trace, ct));

    [HttpPost("records/{id}/review")]
    [RequirePermission(P.MedicalClinicalDecide)]
    public Task<IActionResult> Review([FromRoute] string id, [FromBody] MedCheckupReview body, CancellationToken ct) => WithId(id, g => _svc.ReviewAsync(this.Caller(), g, body, Trace, ct));
}

/// <summary>Private medical documents (generated PDFs and uploads) with revisions and approval.</summary>
[ApiController]
[Route("api/medical/documents")]
public class MedicalDocumentsController : MedicalControllerBase
{
    private const long MaxRequestBytes = 16L * 1024 * 1024;
    private readonly IMedicalDocumentService _svc;
    public MedicalDocumentsController(IMedicalDocumentService svc) { _svc = svc; }

    [HttpGet("types")]
    [RequirePermission(P.MedicalRecordsView, P.MedicalPharmacyDispense, P.MedicalEmergencyRespond, P.MedicalOccupationalManage, P.MedicalReferralsManage,
        P.MedicalAwarenessManage, P.MedicalDocumentsApprove)]
    public IActionResult Types() { Response.Headers["Cache-Control"] = "private, no-store"; return Ok(_svc.Types(this.Caller())); }

    [HttpGet]
    [RequirePermission(P.MedicalRecordsView, P.MedicalPharmacyDispense, P.MedicalEmergencyRespond, P.MedicalOccupationalManage, P.MedicalReferralsManage,
        P.MedicalAwarenessManage, P.MedicalDocumentsApprove)]
    public async Task<IActionResult> List([FromQuery] Guid? factoryId, [FromQuery] string? kind, [FromQuery] string? status, [FromQuery] Guid? workerId, [FromQuery] string? sourceType,
        [FromQuery] Guid? sourceId, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, [FromQuery] int? page, [FromQuery] int? pageSize, CancellationToken ct) =>
        R(await _svc.DocumentsAsync(this.Caller(), new MedDocumentQuery(factoryId, kind, status, workerId, sourceType, sourceId, page ?? 1, pageSize ?? 25, from, to), ct));

    [HttpGet("{id}")]
    [RequirePermission(P.MedicalRecordsView, P.MedicalPharmacyDispense, P.MedicalEmergencyRespond, P.MedicalOccupationalManage, P.MedicalReferralsManage,
        P.MedicalAwarenessManage, P.MedicalDocumentsApprove)]
    public Task<IActionResult> Get([FromRoute] string id, CancellationToken ct) => WithId(id, g => _svc.DocumentAsync(this.Caller(), g, Trace, ct));

    [HttpPost("generate")]
    [RequirePermission(P.MedicalRecordsManage, P.MedicalClinicalDecide, P.MedicalPrescribe, P.MedicalPharmacyDispense, P.MedicalEmergencyRespond, P.MedicalOccupationalManage,
        P.MedicalReferralsManage, P.MedicalCheckupsManage, P.MedicalAwarenessManage, P.MedicalDocumentsApprove)]
    [EnableRateLimiting(RateLimitPolicies.QcUpload)]
    public async Task<IActionResult> Generate([FromBody] MedDocumentGenerate body, CancellationToken ct) =>
        R(await _svc.GenerateAsync(this.Caller(), body, Trace, ct), d => $"/api/medical/documents/{d.Document.Id}");

    [HttpPost("upload")]
    [RequirePermission(P.MedicalRecordsManage, P.MedicalReferralsManage)]
    [EnableRateLimiting(RateLimitPolicies.QcUpload)]
    [RequestSizeLimit(MaxRequestBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxRequestBytes)]
    public async Task<IActionResult> Upload([FromForm] MedicalUploadForm form, CancellationToken ct)
    {
        if (form.File is null || form.File.Length == 0) return AccessResults.Problem(this, 400, "Invalid request", "file_required", "Choose a file to upload.");
        using var ms = new MemoryStream((int)Math.Min(form.File.Length, int.MaxValue));
        await form.File.CopyToAsync(ms, ct);
        return R(await _svc.UploadAsync(this.Caller(), new MedDocumentUpload(form.FactoryId, form.WorkerId, form.SourceType, form.SourceId, form.Title, form.File.FileName, ms.ToArray()), Trace, ct),
            d => $"/api/medical/documents/{d.Document.Id}");
    }

    [HttpPost("{id}/regenerate")]
    [RequirePermission(P.MedicalRecordsManage, P.MedicalClinicalDecide, P.MedicalPrescribe, P.MedicalPharmacyDispense, P.MedicalEmergencyRespond, P.MedicalOccupationalManage,
        P.MedicalReferralsManage, P.MedicalCheckupsManage, P.MedicalAwarenessManage, P.MedicalDocumentsApprove)]
    public Task<IActionResult> Regenerate([FromRoute] string id, CancellationToken ct) => WithId(id, g => _svc.RegenerateAsync(this.Caller(), g, Trace, ct));

    [HttpPost("{id}/submit")]
    [RequirePermission(P.MedicalRecordsManage, P.MedicalClinicalDecide, P.MedicalPrescribe, P.MedicalPharmacyDispense, P.MedicalEmergencyRespond, P.MedicalOccupationalManage,
        P.MedicalReferralsManage, P.MedicalCheckupsManage, P.MedicalAwarenessManage, P.MedicalDocumentsApprove)]
    public Task<IActionResult> Submit([FromRoute] string id, CancellationToken ct) => WithId(id, g => _svc.SubmitAsync(this.Caller(), g, Trace, ct));

    [HttpPost("{id}/approve")]
    [RequirePermission(P.MedicalDocumentsApprove)]
    public Task<IActionResult> Approve([FromRoute] string id, [FromBody] MedNoteBody? body, CancellationToken ct) => WithId(id, g => _svc.DecideAsync(this.Caller(), g, true, body?.Note, Trace, ct));

    [HttpPost("{id}/reject")]
    [RequirePermission(P.MedicalDocumentsApprove)]
    public Task<IActionResult> Reject([FromRoute] string id, [FromBody] MedNoteBody? body, CancellationToken ct) => WithId(id, g => _svc.DecideAsync(this.Caller(), g, false, body?.Note, Trace, ct));

    [HttpGet("{id}/file")]
    [RequirePermission(P.MedicalRecordsView, P.MedicalPharmacyDispense, P.MedicalEmergencyRespond, P.MedicalOccupationalManage, P.MedicalReferralsManage,
        P.MedicalAwarenessManage, P.MedicalDocumentsApprove)]
    public async Task<IActionResult> File([FromRoute] string id, [FromQuery] int? revision, CancellationToken ct)
    {
        if (!Guid.TryParse(id, out var g)) return BadId();
        var r = await _svc.FileAsync(this.Caller(), g, revision, Trace, ct);
        if (r.Outcome != AccessOutcome.Ok) return R(r);
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        Response.Headers["Content-Security-Policy"] = "default-src 'none'; img-src 'self' data:; style-src 'unsafe-inline'; sandbox";
        Response.Headers["Cache-Control"] = "private, no-store";
        Response.Headers["Content-Disposition"] = new System.Net.Mime.ContentDisposition { FileName = r.Value!.FileName, Inline = true }.ToString();
        return File(r.Value.Content, r.Value.ContentType);
    }
}

public sealed class MedicalUploadForm
{
    public IFormFile? File { get; set; }
    public Guid? FactoryId { get; set; }
    public Guid? WorkerId { get; set; }
    public string? SourceType { get; set; }
    public Guid? SourceId { get; set; }
    public string? Title { get; set; }
}

public sealed record MedStatusBody(string? Status);

/// <summary>Health awareness, healthcare complaints / welfare requests and occupational health.</summary>
[ApiController]
[Route("api/medical")]
public class MedicalWelfareController : MedicalControllerBase
{
    private readonly IMedicalWelfareService _svc;
    public MedicalWelfareController(IMedicalWelfareService svc) { _svc = svc; }

    // Awareness
    [HttpGet("awareness/content")]
    [RequirePermission(P.MedicalAwarenessManage)]
    public async Task<IActionResult> Content([FromQuery] Guid? factoryId, [FromQuery] string? category, CancellationToken ct) => R(await _svc.ContentAsync(this.Caller(), factoryId, category, ct));

    [HttpPost("awareness/content")]
    [RequirePermission(P.MedicalAwarenessManage)]
    public async Task<IActionResult> CreateContent([FromBody] MedAwarenessContentWrite body, CancellationToken ct) => R(await _svc.SaveContentAsync(this.Caller(), null, body, Trace, ct));

    [HttpPut("awareness/content/{id}")]
    [RequirePermission(P.MedicalAwarenessManage)]
    public Task<IActionResult> UpdateContent([FromRoute] string id, [FromBody] MedAwarenessContentWrite body, CancellationToken ct) => WithId(id, g => _svc.SaveContentAsync(this.Caller(), g, body, Trace, ct));

    [HttpGet("awareness/sessions")]
    [RequirePermission(P.MedicalAwarenessManage)]
    public async Task<IActionResult> Sessions([FromQuery] Guid? factoryId, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, CancellationToken ct) =>
        R(await _svc.AwarenessCampaignsAsync(this.Caller(), factoryId, from, to, ct));

    [HttpGet("awareness/sessions/{id}")]
    [RequirePermission(P.MedicalAwarenessManage)]
    public Task<IActionResult> Session([FromRoute] string id, CancellationToken ct) => WithId(id, g => _svc.AwarenessCampaignAsync(this.Caller(), g, ct));

    [HttpPost("awareness/sessions")]
    [RequirePermission(P.MedicalAwarenessManage)]
    public async Task<IActionResult> CreateSession([FromBody] MedAwarenessCampaignWrite body, CancellationToken ct) => R(await _svc.SaveAwarenessCampaignAsync(this.Caller(), null, body, Trace, ct));

    [HttpPut("awareness/sessions/{id}")]
    [RequirePermission(P.MedicalAwarenessManage)]
    public Task<IActionResult> UpdateSession([FromRoute] string id, [FromBody] MedAwarenessCampaignWrite body, CancellationToken ct) =>
        WithId(id, g => _svc.SaveAwarenessCampaignAsync(this.Caller(), g, body, Trace, ct));

    [HttpPost("awareness/sessions/{id}/attendance")]
    [RequirePermission(P.MedicalAwarenessManage)]
    public Task<IActionResult> Attendance([FromRoute] string id, [FromBody] MedAttendanceWrite body, CancellationToken ct) => WithId(id, g => _svc.RecordAttendanceAsync(this.Caller(), g, body, Trace, ct));

    [HttpPost("awareness/participation/{id}/feedback")]
    [RequirePermission(P.MedicalAwarenessManage)]
    public Task<IActionResult> Feedback([FromRoute] string id, [FromBody] MedFeedbackWrite body, CancellationToken ct) => WithId(id, g => _svc.RecordFeedbackAsync(this.Caller(), g, body, Trace, ct));

    [HttpPost("me/awareness/{id}/feedback")]
    [RequirePermission(P.SelfView)]
    public Task<IActionResult> MyFeedback([FromRoute] string id, [FromBody] MedFeedbackWrite body, CancellationToken ct) => WithId(id, g => _svc.SelfFeedbackAsync(this.Caller(), g, body, Trace, ct));

    // Complaints
    [HttpGet("complaints")]
    [RequirePermission(P.MedicalComplaintsManage)]
    public async Task<IActionResult> Complaints([FromQuery] Guid? factoryId, [FromQuery] string? status, [FromQuery] string? kind, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, [FromQuery] int? page, [FromQuery] int? pageSize, CancellationToken ct) =>
        R(await _svc.ComplaintsAsync(this.Caller(), factoryId, status, kind, page ?? 1, pageSize ?? 25, from, to, ct));

    [HttpGet("complaints/{id}")]
    [RequirePermission(P.MedicalComplaintsManage)]
    public Task<IActionResult> Complaint([FromRoute] string id, CancellationToken ct) => WithId(id, g => _svc.ComplaintAsync(this.Caller(), g, ct));

    [HttpPost("complaints")]
    [RequirePermission(P.MedicalComplaintsManage)]
    public async Task<IActionResult> CreateComplaint([FromBody] MedComplaintCreate body, CancellationToken ct) =>
        R(await _svc.CreateComplaintAsync(this.Caller(), body, Trace, ct), c => $"/api/medical/complaints/{c.Summary.Id}");

    [HttpPost("complaints/{id}/actions")]
    [RequirePermission(P.MedicalComplaintsManage)]
    public Task<IActionResult> ActOnComplaint([FromRoute] string id, [FromBody] MedComplaintAction body, CancellationToken ct) => WithId(id, g => _svc.ActOnComplaintAsync(this.Caller(), g, body, Trace, ct));

    [HttpPost("me/complaints")]
    [RequirePermission(P.SelfView)]
    public async Task<IActionResult> MyComplaint([FromBody] MedSelfComplaint body, CancellationToken ct) => R(await _svc.SelfComplaintAsync(this.Caller(), body, Trace, ct));

    [HttpPost("me/complaints/{id}/feedback")]
    [RequirePermission(P.SelfView)]
    public Task<IActionResult> MyComplaintFeedback([FromRoute] string id, [FromBody] MedFeedbackWrite body, CancellationToken ct) =>
        WithId(id, g => _svc.SelfComplaintFeedbackAsync(this.Caller(), g, body, Trace, ct));

    // Occupational health
    [HttpGet("occupational")]
    [RequirePermission(P.MedicalOccupationalManage)]
    public async Task<IActionResult> Occupational([FromQuery] Guid? factoryId, [FromQuery] string? kind, [FromQuery] string? status, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, [FromQuery] int? page, [FromQuery] int? pageSize, CancellationToken ct) =>
        R(await _svc.OccupationalAsync(this.Caller(), factoryId, kind, status, page ?? 1, pageSize ?? 25, from, to, ct));

    [HttpGet("occupational/trends")]
    [RequirePermission(P.MedicalOccupationalManage, P.MedicalReportsAggregate)]
    public async Task<IActionResult> Trends([FromQuery] Guid? factoryId, [FromQuery] int? months, CancellationToken ct) => R(await _svc.OccupationalTrendsAsync(this.Caller(), factoryId, months ?? 12, ct));

    [HttpGet("occupational/{id}")]
    [RequirePermission(P.MedicalOccupationalManage)]
    public Task<IActionResult> Incident([FromRoute] string id, CancellationToken ct) => WithId(id, g => _svc.OccupationalIncidentAsync(this.Caller(), g, ct));

    [HttpPost("occupational")]
    [RequirePermission(P.MedicalOccupationalManage)]
    public async Task<IActionResult> CreateIncident([FromBody] MedOccupationalWrite body, CancellationToken ct) =>
        R(await _svc.SaveOccupationalAsync(this.Caller(), null, body, Trace, ct), o => $"/api/medical/occupational/{o.Summary.Id}");

    [HttpPut("occupational/{id}")]
    [RequirePermission(P.MedicalOccupationalManage)]
    public Task<IActionResult> UpdateIncident([FromRoute] string id, [FromBody] MedOccupationalWrite body, CancellationToken ct) => WithId(id, g => _svc.SaveOccupationalAsync(this.Caller(), g, body, Trace, ct));

    [HttpPost("occupational/{id}/actions")]
    [RequirePermission(P.MedicalOccupationalManage)]
    public Task<IActionResult> AddAction([FromRoute] string id, [FromBody] MedCorrectiveActionWrite body, CancellationToken ct) => WithId(id, g => _svc.AddCorrectiveActionAsync(this.Caller(), g, body, Trace, ct));

    [HttpPost("occupational/actions/{id}/done")]
    [RequirePermission(P.MedicalOccupationalManage)]
    public Task<IActionResult> ActionDone([FromRoute] string id, CancellationToken ct) => WithId(id, g => _svc.CompleteCorrectiveActionAsync(this.Caller(), g, Trace, ct));
}

/// <summary>Dashboard, anonymised reports, the medical access log, settings and AI drafting help.</summary>
[ApiController]
[Route("api/medical")]
public class MedicalInsightController : MedicalControllerBase
{
    private readonly IMedicalInsightService _svc;
    public MedicalInsightController(IMedicalInsightService svc) { _svc = svc; }

    [HttpGet("dashboard")]
    [RequirePermission(P.MedicalView)]
    public async Task<IActionResult> Dashboard([FromQuery] Guid? factoryId, CancellationToken ct) => R(await _svc.DashboardAsync(this.Caller(), factoryId, ct));

    [HttpGet("reports")]
    [RequirePermission(P.MedicalReportsAggregate)]
    public async Task<IActionResult> Report([FromQuery] Guid? factoryId, [FromQuery] string? period, [FromQuery] DateOnly? date, CancellationToken ct) =>
        R(await _svc.ReportAsync(this.Caller(), factoryId, period, date, ct));

    [HttpGet("audit")]
    [RequirePermission(P.MedicalAuditView)]
    public async Task<IActionResult> Audit([FromQuery] Guid? factoryId, [FromQuery] Guid? workerId, [FromQuery] string? action, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, [FromQuery] int? page, [FromQuery] int? pageSize, CancellationToken ct) =>
        R(await _svc.AuditAsync(this.Caller(), factoryId, workerId, action, page ?? 1, pageSize ?? 50, from, to, ct));

    [HttpGet("settings")]
    [RequirePermission(P.MedicalView)]
    public async Task<IActionResult> Settings([FromQuery] Guid? factoryId, CancellationToken ct) => R(await _svc.SettingsAsync(this.Caller(), factoryId, ct));

    [HttpPut("settings")]
    [RequirePermission(P.MedicalSettingsManage)]
    public async Task<IActionResult> SaveSettings([FromBody] MedSettingsWrite body, CancellationToken ct) => R(await _svc.SaveSettingsAsync(this.Caller(), body, Trace, ct));

    [HttpGet("ai/status")]
    [RequirePermission(P.MedicalView)]
    public IActionResult AiStatus() => Ok(_svc.AiStatus());

    [HttpPost("ai/visit-summary")]
    [RequirePermission(P.MedicalClinicalDecide)]
    [EnableRateLimiting(RateLimitPolicies.QcUpload)]
    public async Task<IActionResult> VisitSummary([FromBody] MedAiVisitSummaryRequest body, CancellationToken ct) => R(await _svc.DraftVisitSummaryAsync(this.Caller(), body, Trace, ct));

    [HttpPost("ai/awareness-draft")]
    [RequirePermission(P.MedicalAwarenessManage)]
    [EnableRateLimiting(RateLimitPolicies.QcUpload)]
    public async Task<IActionResult> AwarenessDraft([FromBody] MedAiAwarenessRequest body, CancellationToken ct) => R(await _svc.DraftAwarenessAsync(this.Caller(), body, Trace, ct));
}
