using BunonBrain.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BunonBrain.Api.Tests;

/// <summary>
/// Read lanes: independent parts of a dashboard request run on their own contexts,
/// never more than <see cref="ReadLanes.MaxLanes"/> at once. No database is opened.
/// </summary>
public sealed class ReadLanesTests
{
    private static (ServiceProvider Root, ReadLanes Lanes) Build()
    {
        var services = new ServiceCollection();
        services.AddDbContext<BunonBrainDbContext>(o => o.UseNpgsql("Host=localhost;Database=none;Username=none;Password=none"));
        services.AddSingleton<ReadLanes>();
        var root = services.BuildServiceProvider();
        return (root, root.GetRequiredService<ReadLanes>());
    }

    [Fact]
    public async Task Each_lane_gets_its_own_context_apart_from_the_requests()
    {
        var (root, lanes) = Build();
        await using var _ = root;
        await using var request = root.CreateAsyncScope();
        var own = request.ServiceProvider.GetRequiredService<BunonBrainDbContext>();

        var a = lanes.RunAsync(db => Task.FromResult(db), CancellationToken.None);
        var b = lanes.RunAsync(db => Task.FromResult(db), CancellationToken.None);
        var (first, second) = (await a, await b);

        Assert.NotSame(own, first);
        Assert.NotSame(own, second);
        Assert.NotSame(first, second);
    }

    [Fact]
    public async Task No_more_than_the_maximum_run_at_once_and_the_rest_wait_their_turn()
    {
        var (root, lanes) = Build();
        await using var _ = root;
        var running = 0;
        var peak = 0;
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var work = Enumerable.Range(0, ReadLanes.MaxLanes + 4).Select(i => lanes.RunAsync(async _ =>
        {
            var now = Interlocked.Increment(ref running);
            InterlockedMax(ref peak, now);
            await release.Task;
            Interlocked.Decrement(ref running);
            return i;
        }, CancellationToken.None)).ToList();

        await Task.Delay(200);
        Assert.True(peak <= ReadLanes.MaxLanes, $"peak {peak}");
        release.SetResult();
        Assert.Equal(Enumerable.Range(0, ReadLanes.MaxLanes + 4), await Task.WhenAll(work));
        Assert.True(peak <= ReadLanes.MaxLanes, $"peak {peak}");
    }

    [Fact]
    public async Task A_failing_part_gives_its_lane_back()
    {
        var (root, lanes) = Build();
        await using var _ = root;
        for (var i = 0; i < ReadLanes.MaxLanes + 2; i++)
            await Assert.ThrowsAsync<InvalidOperationException>(() => lanes.RunAsync<int>(_ => throw new InvalidOperationException("boom"), CancellationToken.None));
        Assert.Equal(7, await lanes.RunAsync(_ => Task.FromResult(7), CancellationToken.None));
    }

    private static void InterlockedMax(ref int target, int value)
    {
        int seen;
        while ((seen = Volatile.Read(ref target)) < value && Interlocked.CompareExchange(ref target, value, seen) != seen) { }
    }
}
