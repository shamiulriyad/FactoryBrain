using System.Net;
using System.Text;
using BunonBrain.Application.Abstractions.Interfaces;
using BunonBrain.Infrastructure.Rag;
using Microsoft.Extensions.Logging.Abstractions;

namespace BunonBrain.Api.Tests;

/// <summary>
/// Load-time guards that need no database: the RAG service's health (a status badge on the
/// agents and Ask pages) is asked at most once per <see cref="PyRagClient.HealthCacheFor"/>
/// and shared by callers, instead of one HTTP call (up to 3 s) per page load.
/// </summary>
public sealed class PerformanceUnitTests
{
    private static readonly PyRagOptions Options = PyRagOptions.FromEnvironment(n => n == "PYRAG_SERVICE_URL" ? "http://rag.test" : null);

    private static PyRagClient Client(HttpMessageHandler h) => new(new Factory(h), Options, NullLogger<PyRagClient>.Instance);

    [Fact]
    public async Task Health_IsAskedOnce_ForRepeatedCalls()
    {
        var h = new CountingHandler();
        var rag = Client(h);
        for (var i = 0; i < 5; i++)
        {
            var health = await rag.HealthAsync(CancellationToken.None);
            Assert.True(health.Reachable);
            Assert.True(health.Ready);
        }
        Assert.Equal(1, h.Calls);
    }

    [Fact]
    public async Task Health_CallersDuringOneCheck_ShareIt()
    {
        var h = new CountingHandler { Delay = TimeSpan.FromMilliseconds(300) };
        var rag = Client(h);
        var all = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => rag.HealthAsync(CancellationToken.None)));
        Assert.All(all, x => Assert.True(x.Ready));
        Assert.Equal(1, h.Calls);
    }

    [Fact]
    public async Task Health_Unreachable_IsSharedToo()
    {
        var h = new CountingHandler { Fail = _ => new HttpRequestException("connection refused") };
        var rag = Client(h);
        var first = await rag.HealthAsync(CancellationToken.None);
        var second = await rag.HealthAsync(CancellationToken.None);
        Assert.False(first.Reachable);
        Assert.False(second.Reachable);
        Assert.Equal(1, h.Calls);
    }

    [Fact]
    public async Task Health_UnexpectedFailure_IsNotShared()
    {
        var h = new CountingHandler { Fail = n => n == 1 ? new InvalidOperationException("boom") : null };
        var rag = Client(h);
        await Assert.ThrowsAsync<InvalidOperationException>(() => rag.HealthAsync(CancellationToken.None));
        var next = await rag.HealthAsync(CancellationToken.None);
        Assert.True(next.Ready);
        Assert.Equal(2, h.Calls);
    }

    [Fact]
    public async Task Health_CallerCancelling_DoesNotCancelTheSharedCheck()
    {
        var h = new CountingHandler { Delay = TimeSpan.FromMilliseconds(300) };
        var rag = Client(h);
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => rag.HealthAsync(cts.Token));
        var other = await rag.HealthAsync(CancellationToken.None);
        Assert.True(other.Ready);
        Assert.Equal(1, h.Calls);
    }

    private sealed class CountingHandler : HttpMessageHandler
    {
        private int _calls;
        public int Calls => Volatile.Read(ref _calls);
        public TimeSpan Delay { get; init; }
        public Func<int, Exception?>? Fail { get; init; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var n = Interlocked.Increment(ref _calls);
            Assert.Equal("/health", request.RequestUri!.AbsolutePath);
            if (Delay > TimeSpan.Zero) await Task.Delay(Delay, ct);
            if (Fail?.Invoke(n) is { } ex) throw ex;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"ready\":true,\"qdrant\":\"ok\"}", Encoding.UTF8, "application/json"),
            };
        }
    }

    private sealed class Factory : IHttpClientFactory
    {
        private readonly HttpMessageHandler _h;
        public Factory(HttpMessageHandler h) { _h = h; }
        public HttpClient CreateClient(string name) => new(_h, disposeHandler: false);
    }
}
