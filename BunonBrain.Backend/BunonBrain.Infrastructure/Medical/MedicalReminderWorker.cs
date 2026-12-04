using BunonBrain.Application.Access;
using BunonBrain.Application.Medical;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using static BunonBrain.Infrastructure.Medical.MedicalCore;

namespace BunonBrain.Infrastructure.Medical;

/// <summary>
/// The medical reminder pass: appointment reminders (worker and clinician,
/// about an hour before), follow-ups due today (the medical team), and
/// low-stock / expiring-medicine alerts (the store). Every notification has a
/// dedup key, so running it again (or on several API instances) never sends a
/// second copy. Texts stay non-clinical: they show on any screen.
/// </summary>
public sealed class MedicalReminderService
{
    private readonly MedicalCore _m;
    private Persistence.BunonBrainDbContext Db => _m.Db;

    public MedicalReminderService(MedicalCore core) { _m = core; }

    public async Task<int> RunAsync(CancellationToken ct)
    {
        var sent = 0;
        var now = DateTimeOffset.UtcNow;
        var soon = now.AddMinutes(75);

        // Appointment reminders.
        var appts = await Db.MedicalAppointments.Where(a => a.Status == "SCHEDULED" && a.ReminderSentAt == null && a.ScheduledAt > now && a.ScheduledAt <= soon)
            .OrderBy(a => a.ScheduledAt).Take(500).ToListAsync(ct);
        if (appts.Count > 0)
        {
            var workerIds = appts.Select(a => a.WorkerId).Distinct().ToList();
            var users = await Db.Workers.AsNoTracking().Where(w => workerIds.Contains(w.Id) && w.UserId != null).ToDictionaryAsync(w => w.Id, w => w.UserId!.Value, ct);
            foreach (var a in appts)
            {
                var at = TimeZoneInfo.ConvertTime(a.ScheduledAt!.Value, Zone).ToString("HH:mm");
                if (users.TryGetValue(a.WorkerId, out var u))
                    _m.Notify(u, a.FactoryId, "medical.appointment", "Medical centre appointment today", $"Your appointment is at {at}. আপনার অ্যাপয়েন্টমেন্ট {at}-এ।",
                        "/app/me/health", "medical_appointment", a.Id, $"appt-reminder:{a.Id}");
                if (a.ClinicianUserId is { } c)
                    _m.Notify(c, a.FactoryId, "medical.appointment", "Appointment soon", $"Appointment at {at}.", "/app/medical/appointments", "medical_appointment", a.Id, $"appt-reminder:{a.Id}");
                a.ReminderSentAt = now;
                sent++;
            }
            await Db.SaveChangesAsync(ct);
        }

        var today = Today;
        var stamp = today.ToString("yyyyMMdd");

        // Follow-ups due today or overdue: one summary per factory per day.
        var due = await Db.MedicalFollowUps.AsNoTracking().Where(f => (f.Status == "PENDING" || f.Status == "SCHEDULED") && f.DueDate <= today)
            .GroupBy(f => f.FactoryId).Select(g => new { g.Key, N = g.Count(), Overdue = g.Count(x => x.DueDate < today) }).ToListAsync(ct);
        foreach (var f in due)
        {
            await _m.NotifyHoldersAsync(f.Key, Permissions.MedicalRecordsManage, "medical.follow_up", "Follow-ups due",
                $"{f.N} follow-up(s) due{(f.Overdue > 0 ? $", {f.Overdue} overdue" : "")}.", "/app/medical/appointments?tab=followups&due=1", "medical_follow_up", f.Key, null, ct, $"fu-due:{stamp}");
            sent++;
        }

        // Stock: below minimum, expiring within the factory's alert window, expired with stock.
        var factories = await Db.Medicines.AsNoTracking().Where(m => m.IsActive).Select(m => m.FactoryId).Distinct().ToListAsync(ct);
        foreach (var f in factories)
        {
            var s = await _m.SettingsOrDefaultAsync(f, ct);
            var horizon = today.AddDays(s.ExpiryAlertDays);
            var low = await Db.Medicines.AsNoTracking().Where(m => m.FactoryId == f && m.IsActive && m.MinimumStock > 0)
                .CountAsync(m => (Db.MedicineBatches.Where(b => b.MedicineId == m.Id && b.ExpiryDate >= today).Sum(b => (decimal?)b.QuantityOnHand) ?? 0) < m.MinimumStock, ct);
            var expiring = await Db.MedicineBatches.AsNoTracking().CountAsync(b => b.FactoryId == f && b.QuantityOnHand > 0 && b.ExpiryDate >= today && b.ExpiryDate <= horizon, ct);
            var expired = await Db.MedicineBatches.AsNoTracking().CountAsync(b => b.FactoryId == f && b.QuantityOnHand > 0 && b.ExpiryDate < today, ct);
            if (low + expiring + expired == 0) continue;
            var parts = new List<string>();
            if (low > 0) parts.Add($"{low} medicine(s) below minimum");
            if (expiring > 0) parts.Add($"{expiring} batch(es) expiring within {s.ExpiryAlertDays} days");
            if (expired > 0) parts.Add($"{expired} expired batch(es) still in stock");
            await _m.NotifyHoldersAsync(f, Permissions.MedicalPharmacyManage, "medical.stock", "Medical store check", string.Join("; ", parts) + ".",
                "/app/medical/pharmacy?tab=alerts", "medical_stock", f, null, ct, $"stock:{stamp}");
            sent++;
        }
        await Db.SaveChangesAsync(ct);
        return sent;
    }
}

/// <summary>Runs <see cref="MedicalReminderService"/> every ten minutes.</summary>
public sealed class MedicalReminderWorker : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(10);
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<MedicalReminderWorker> _log;

    public MedicalReminderWorker(IServiceScopeFactory scopes, ILogger<MedicalReminderWorker> log) { _scopes = scopes; _log = log; }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try { await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken); }
        catch (OperationCanceledException) { return; }
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = _scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<MedicalReminderService>().RunAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex) { _log.LogWarning(ex, "Medical reminders failed; retrying in {Interval}.", Interval); }
            try { await Task.Delay(Interval, stoppingToken); }
            catch (OperationCanceledException) { return; }
        }
    }
}
