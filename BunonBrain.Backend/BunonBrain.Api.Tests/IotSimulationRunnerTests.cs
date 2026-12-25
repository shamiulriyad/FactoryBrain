using BunonBrain.Application.Access;
using BunonBrain.Application.Dtos.Iot;
using BunonBrain.Application.Iot;
using BunonBrain.Infrastructure.Iot;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace BunonBrain.Api.Tests;

/// <summary>A simulation run outlives a short database interruption and ends only when the interruption lasts.</summary>
public sealed class IotSimulationRunnerTests
{
    private sealed class NoDatabase : IServiceScopeFactory
    {
        public int Calls;
        public IServiceScope CreateScope() { Interlocked.Increment(ref Calls); throw new InvalidOperationException("max clients reached"); }
    }

    private static async Task Until(Func<bool> done, int seconds)
    {
        var end = DateTimeOffset.UtcNow.AddSeconds(seconds);
        while (!done() && DateTimeOffset.UtcNow < end) await Task.Delay(50);
    }

    [Fact]
    public async Task A_failed_round_is_retried_and_only_a_lasting_failure_ends_the_run()
    {
        var factory = Guid.NewGuid();
        var caller = new AccessContext(Guid.NewGuid(), "a@x", new[] { SystemRoles.FactoryAdmin }, Array.Empty<string>(), new[] { factory }, Array.Empty<string>());
        var db = new NoDatabase();
        using var runner = new IotSimulationRunner(db, Options.Create(new IotOptions()), NullLogger<IotSimulationRunner>.Instance);
        IotSimulationRunDto Now() => Assert.Single(runner.List(caller));

        runner.Start(caller, new IotSimulationRunRequest(factory, DurationMinutes: 5, IntervalSeconds: 2), "factory", 1);
        await Until(() => db.Calls >= 2, 15);
        Assert.True(db.Calls >= 2);
        Assert.Equal(("RUNNING", "max clients reached"), (Now().Status, Now().LastError));

        await Until(() => Now().Status != "RUNNING", 30);
        Assert.Equal(("FAILED", IotSimulationRunner.MaxFailedRounds), (Now().Status, db.Calls));
    }
}
