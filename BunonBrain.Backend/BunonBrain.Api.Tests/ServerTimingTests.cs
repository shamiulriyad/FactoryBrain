using System.Net.Http.Headers;
using System.Text.RegularExpressions;
using BunonBrain.Api.Middleware;

namespace BunonBrain.Api.Tests;

/// <summary>
/// Every /api response says how many database queries it ran and how long the
/// request took (Server-Timing), so slow pages can be traced from the browser.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class ServerTimingTests
{
    private readonly ApiFactory _factory;
    public ServerTimingTests(ApiFactory factory) { _factory = factory; factory.Activate(); }

    [Fact]
    public async Task Api_responses_carry_query_count_and_time()
    {
        using var client = _factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/sensors/snapshot");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ApiFactory.ForgeToken(Roles.Viewer, ApiFactory.RealSigningKeyBytes));
        using var response = await client.SendAsync(request);

        Assert.True(response.Headers.TryGetValues("Server-Timing", out var values));
        Assert.Matches(new Regex("""^db;desc="\d+ queries";dur=\d+\.\d, app;dur=\d+\.\d$"""), Assert.Single(values));
    }

    [Fact]
    public void Stats_add_up_commands_and_time()
    {
        var stats = RequestDbStats.Begin();
        stats.Add(TimeSpan.FromMilliseconds(12));
        stats.Add(TimeSpan.FromMilliseconds(8));

        Assert.Same(stats, RequestDbStats.Current);
        Assert.Equal(2, stats.Commands);
        Assert.Equal(20, stats.Milliseconds, precision: 3);
    }
}
