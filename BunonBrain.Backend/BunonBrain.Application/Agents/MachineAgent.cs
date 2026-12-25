using System.Globalization;
using System.Text;
using System.Text.Json;
using BunonBrain.Application.Iot;

namespace BunonBrain.Application.Agents;

// The maintenance agent started by a machine's own sensors: which alerts start
// it, how its insights are named, and the question it asks the manuals.

/// <summary>
/// Settings of the sensor-started maintenance agent, from the environment:
/// <c>AGENT_AUTO_RUN_ENABLED</c> (default off, because every run is a paid model call),
/// <c>AGENT_AUTO_RUN_MAX_PER_DAY</c> (all companies together, default 20) and
/// <c>AGENT_AUTO_RUN_COOLDOWN_MINUTES</c> (per machine, default 30).
/// </summary>
public sealed record MachineAgentOptions(bool Enabled, int MaxPerDay, int CooldownMinutes)
{
    public static MachineAgentOptions FromEnvironment(Func<string, string?> env) => new(
        string.Equals(env("AGENT_AUTO_RUN_ENABLED")?.Trim(), "true", StringComparison.OrdinalIgnoreCase),
        Int(env("AGENT_AUTO_RUN_MAX_PER_DAY"), 20, 1, 1000),
        Int(env("AGENT_AUTO_RUN_COOLDOWN_MINUTES"), 30, 1, 1440));

    private static int Int(string? raw, int fallback, int min, int max) =>
        int.TryParse(raw?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? Math.Clamp(v, min, max) : fallback;
}

/// <summary>A machine condition that was just raised.</summary>
/// <param name="SourceType">SIMULATED or REAL, as the sensor's messages were.</param>
public sealed record MachineAlert(Guid EventId, Guid FactoryId, Guid MachineId, string Condition, string Reason, string SourceType, DateTimeOffset OccurredAt)
{
    public bool Simulated => SourceType == IotSourceTypes.Simulated;
}

/// <summary>
/// The id of an insight about one machine alert: the machine and the alert's
/// event. One alert can therefore be stored once only, and an approval knows its machine.
/// </summary>
public static class MachineInsightId
{
    public const string Prefix = "ins-mc-";

    public static string Of(Guid machineId, Guid eventId) => $"{Prefix}{machineId:N}-{eventId:N}";

    public static bool TryMachine(string? insightId, out Guid machineId)
    {
        machineId = default;
        return insightId is not null && insightId.StartsWith(Prefix, StringComparison.Ordinal) && insightId.Length > Prefix.Length + 32
            && Guid.TryParseExact(insightId.AsSpan(Prefix.Length, 32), "N", out machineId);
    }
}

public static class MachineAgentRules
{
    public const string AgentId = "maintenance-agent";

    /// <summary>An alert older than this no longer starts a run (the agent was off, or the manuals could not be reached).</summary>
    public static readonly TimeSpan MaxAlertAge = TimeSpan.FromMinutes(10);

    /// <summary>Conditions that point at the machine itself. A silent counter or a long idle machine is not a repair.</summary>
    public static readonly IReadOnlySet<string> Triggers = new HashSet<string>(StringComparer.Ordinal)
    {
        MachineConditions.HighVibration, MachineConditions.AbnormalTemperature, MachineConditions.UnexpectedStop,
    };

    /// <summary>The condition and its reason when the event raises one that starts the agent; null for a cleared or other condition.</summary>
    public static (string Condition, string Reason)? Raised(string payload)
    {
        try
        {
            using var doc = JsonDocument.Parse(payload);
            var p = doc.RootElement;
            if (p.ValueKind != JsonValueKind.Object || Text(p, "toStatus") != "ACTIVE") return null;
            return Text(p, "condition") is { } c && Triggers.Contains(c) ? (c, Text(p, "reason") ?? Label(c)) : null;
        }
        catch (JsonException) { return null; }
    }

    private static string? Text(JsonElement p, string key) =>
        p.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    public static string Label(string condition) => condition switch
    {
        MachineConditions.HighVibration => "high vibration",
        MachineConditions.AbnormalTemperature => "high temperature",
        MachineConditions.UnexpectedStop => "unexpected stop",
        _ => condition.Replace('_', ' ').ToLowerInvariant(),
    };

    /// <summary>The fault in the words a maintenance manual uses.</summary>
    private static string Fault(string condition) => condition switch
    {
        MachineConditions.HighVibration => "excessive vibration",
        MachineConditions.AbnormalTemperature => "high temperature",
        MachineConditions.UnexpectedStop => "an unexpected stop",
        _ => Label(condition),
    };

    public static string Title(string machineCode, string condition, bool simulated) =>
        $"{machineCode}: {Label(condition)}{(simulated ? " (simulated sensor data)" : "")}";

    /// <summary>What approving does, said before the decision.</summary>
    public static string Action(string machineCode) =>
        $"Send a technician to inspect {machineCode}. Approving creates a draft maintenance record for this machine; the technician completes it.";

    public static string Question(string purpose, string company, string machineCode, string? machineType, string? lineName, string condition, string reason,
        IEnumerable<(string Label, string Value)> readings)
    {
        // The question comes first and names the fault the way manuals do: the search reads the whole text,
        // and with the machine's details in front it found incident logs instead of the repair pages.
        var q = new StringBuilder();
        q.AppendLine($"What causes {Fault(condition)} in a sewing machine, and which parts should the technician check, clean, adjust or replace, in order? Answer from the maintenance manuals, in English, in short numbered steps.");
        q.AppendLine();
        q.AppendLine($"Machine {machineCode}{(string.IsNullOrWhiteSpace(machineType) ? "" : $" ({machineType})")}{(lineName is null ? "" : $" on {lineName}")} at {company} raised an alert: {Label(condition)}. {reason}.");
        q.AppendLine("Its sensor readings:");
        foreach (var (label, value) in readings) q.AppendLine($"- {label}: {value}");
        q.AppendLine();
        q.AppendLine("Logs and readings of other machines are not findings about this one.");
        q.AppendLine($"Your role: {purpose}");
        return q.ToString();
    }
}
