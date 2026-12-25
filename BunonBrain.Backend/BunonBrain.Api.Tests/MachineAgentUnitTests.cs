using System.Text.Json;
using BunonBrain.Application.Agents;

namespace BunonBrain.Api.Tests;

/// <summary>Which sensor alerts start the maintenance agent, what it asks, and its limits.</summary>
public sealed class MachineAgentUnitTests
{
    private static string Payload(string condition, string to = "ACTIVE", string? reason = "Vibration 15.0 mm/s above the limit 12.0 mm/s") =>
        JsonSerializer.Serialize(new Dictionary<string, object?> { ["toStatus"] = to, ["condition"] = condition, ["reason"] = reason });

    [Theory]
    [InlineData("HIGH_VIBRATION", "ACTIVE", true)]
    [InlineData("ABNORMAL_TEMPERATURE", "ACTIVE", true)]
    [InlineData("UNEXPECTED_STOP", "ACTIVE", true)]
    [InlineData("HIGH_VIBRATION", "CLEARED", false)]
    [InlineData("LONG_IDLE", "ACTIVE", false)]
    [InlineData("COUNTER_DISCONNECTED", "ACTIVE", false)]
    public void Only_a_raised_machine_fault_starts_the_agent(string condition, string to, bool starts) =>
        Assert.Equal(starts, MachineAgentRules.Raised(Payload(condition, to)) is not null);

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("{\"toStatus\":\"ACTIVE\"}")]
    public void An_unreadable_payload_starts_nothing(string payload) => Assert.Null(MachineAgentRules.Raised(payload));

    [Fact]
    public void The_reason_falls_back_to_the_condition_in_words() =>
        Assert.Equal(("HIGH_VIBRATION", "high vibration"), MachineAgentRules.Raised(Payload("HIGH_VIBRATION", reason: null)));

    [Fact]
    public void An_insight_id_carries_its_machine_and_other_ids_do_not()
    {
        var (machine, evt) = (Guid.NewGuid(), Guid.NewGuid());
        var id = MachineInsightId.Of(machine, evt);
        Assert.Equal(id, MachineInsightId.Of(machine, evt));
        Assert.NotEqual(id, MachineInsightId.Of(machine, Guid.NewGuid()));
        Assert.True(MachineInsightId.TryMachine(id, out var read));
        Assert.Equal(machine, read);
        foreach (var other in new[] { null, "", "ins-mc-", $"ins-{Guid.NewGuid():N}", "ins-mc-not-a-machine-id-but-long-enough-to-look-like-one" })
            Assert.False(MachineInsightId.TryMachine(other, out _));
    }

    [Fact]
    public void Simulated_data_is_named_in_the_title()
    {
        Assert.Equal("MC-1: high vibration (simulated sensor data)", MachineAgentRules.Title("MC-1", "HIGH_VIBRATION", simulated: true));
        Assert.Equal("MC-1: high vibration", MachineAgentRules.Title("MC-1", "HIGH_VIBRATION", simulated: false));
    }

    [Fact]
    public void The_question_holds_the_machine_the_alert_and_the_readings()
    {
        var q = MachineAgentRules.Question("Keeps machines running.", "NextGen", "MC-1", "Overlock", "Line 1", "HIGH_VIBRATION", "Vibration 15 mm/s above the limit 12 mm/s",
            new[] { ("Now", "state RUNNING, vibration 15 mm/s") });
        foreach (var part in new[] { "MC-1 (Overlock) on Line 1", "high vibration", "above the limit 12 mm/s", "- Now: state RUNNING, vibration 15 mm/s", "Answer from the maintenance manuals" })
            Assert.Contains(part, q);
        // The search reads the whole text: the fault, in a manual's words, comes before the machine's details.
        Assert.StartsWith("What causes excessive vibration in a sewing machine", q);
    }

    [Fact]
    public void The_agent_is_off_by_default_and_its_limits_are_bounded()
    {
        Assert.Equal(new MachineAgentOptions(false, 20, 30), MachineAgentOptions.FromEnvironment(_ => null));
        var env = new Dictionary<string, string?> { ["AGENT_AUTO_RUN_ENABLED"] = " TRUE ", ["AGENT_AUTO_RUN_MAX_PER_DAY"] = "0", ["AGENT_AUTO_RUN_COOLDOWN_MINUTES"] = "x" };
        Assert.Equal(new MachineAgentOptions(true, 1, 30), MachineAgentOptions.FromEnvironment(env.GetValueOrDefault));
    }
}
