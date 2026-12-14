using System.Text.Json;
using BunonBrain.Application.Access;
using BunonBrain.Application.Dtos.Access;
using BunonBrain.Application.ExcelAi;
using BunonBrain.Domain.Entities;
using BunonBrain.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BunonBrain.Infrastructure.ExcelAi;

/// <summary>An Excel AI refusal: outcome, stable code and message.</summary>
internal sealed record ExcelAiProblem(AccessOutcome Outcome, string Code, string Message)
{
    public AccessResult<T> As<T>() => new(Outcome, default, Code, Message);

    public static readonly ExcelAiProblem SwitchedOff =
        new(AccessOutcome.Forbidden, "excel_ai_switched_off", "Excel AI is switched off for your role in this factory.");
}

/// <summary>Which factory an Excel AI call is for, and what the caller may do there after the factory's role switches.</summary>
internal static class ExcelAiAccess
{
    /// <summary>
    /// The factory a call is for: the one asked for (when the caller reaches it and
    /// it is active), else the caller's only factory.
    /// </summary>
    public static async Task<(Factory? Factory, ExcelAiProblem? Error)> ResolveFactoryAsync(BunonBrainDbContext db, AccessContext caller, Guid? factoryId, CancellationToken ct)
    {
        Guid id;
        if (factoryId is { } wanted)
        {
            if (!caller.CanAccessFactory(wanted)) return (null, new ExcelAiProblem(AccessOutcome.NotFound, "factory_not_found", "No such factory in your scope."));
            id = wanted;
        }
        else if (!caller.IsPlatform && caller.FactoryIds.Count == 1) id = caller.FactoryIds.First();
        else return (null, new ExcelAiProblem(AccessOutcome.Invalid, "factory_required", "Choose the factory (factoryId)."));
        var f = await db.Factories.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.IsActive, ct);
        return f is null ? (null, new ExcelAiProblem(AccessOutcome.NotFound, "factory_not_found", "No such factory in your scope.")) : (f, null);
    }

    /// <summary>A factory's settings in effect: its saved row, or the defaults.</summary>
    public static async Task<ExcelAiSettings> LoadSettingsAsync(BunonBrainDbContext db, Guid factoryId, CancellationToken ct)
    {
        var row = await db.ExcelAiSettings.AsNoTracking().FirstOrDefaultAsync(x => x.FactoryId == factoryId, ct);
        return row is null ? ExcelAiSettings.Default : FromRow(row);
    }

    public static ExcelAiSettings FromRow(ExcelAiSettingsRecord r) => new(
        new ExcelAiLimits(r.MaxFileMb, r.SupervisorMaxFileMb, r.MaxSheets, r.MaxRows, r.MaxColumns, r.MaxFilesPerSession, r.DailyUploadsPerUser,
            r.RetentionDays, r.MaxSteps, r.MaxToolCalls, r.DailyTokenBudget),
        JsonSerializer.Deserialize<string[]>(r.DisabledRolesJson) ?? Array.Empty<string>(),
        r.ViewerEphemeralUpload, false);

    /// <summary>The factory, its settings and the caller's Excel AI permissions there; refuses when Excel AI is switched off for every role of the caller.</summary>
    public static async Task<(Factory? Factory, ExcelAiSettings? Settings, IReadOnlySet<string>? Permissions, ExcelAiProblem? Error)> OpenAsync(
        BunonBrainDbContext db, AccessContext caller, Guid? factoryId, CancellationToken ct)
    {
        var (factory, error) = await ResolveFactoryAsync(db, caller, factoryId, ct);
        if (error is not null) return (null, null, null, error);
        var settings = await LoadSettingsAsync(db, factory!.Id, ct);
        var perms = ExcelAiPolicy.Effective(caller, settings.DisabledRoles);
        if (!perms.Contains(Permissions.ExcelAiView)) return (null, null, null, ExcelAiProblem.SwitchedOff);
        return (factory, settings, perms, null);
    }
}
