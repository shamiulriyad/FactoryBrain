namespace BunonBrain.Infrastructure.ExcelAi.Runtime;

/// <summary>
/// A circuit breaker around the language model (section 18). The shared AI client already retries a failed call with
/// back-off; when calls still fail <see cref="FailureThreshold"/> times in a row, the breaker opens for <see cref="OpenFor"/>:
/// new questions are refused at once (503 model_unavailable) and running ones stop without waiting on the provider, the
/// status shows "degraded", and data, saved analyses and exports keep working. After the pause one call is let through;
/// a success closes the breaker, a failure opens it again. One per API instance.
/// </summary>
public sealed class ExcelAiModelBreaker
{
    public const int FailureThreshold = 3;
    public static readonly TimeSpan OpenFor = TimeSpan.FromSeconds(60);

    private readonly object _gate = new();
    private readonly Func<DateTimeOffset> _now;
    private int _failures;
    private DateTimeOffset? _openUntil;

    public ExcelAiModelBreaker() : this(() => DateTimeOffset.UtcNow) { }
    public ExcelAiModelBreaker(Func<DateTimeOffset> now) { _now = now; }

    /// <summary>When the breaker closes again, while it is open; null when closed.</summary>
    public DateTimeOffset? OpenUntil
    {
        get { lock (_gate) return _openUntil is { } u && _now() < u ? u : null; }
    }

    public bool IsOpen => OpenUntil is not null;

    public int ConsecutiveFailures { get { lock (_gate) return _failures; } }

    /// <summary>True when a call may go to the model now.</summary>
    public bool Allow() => !IsOpen;

    public void Success()
    {
        lock (_gate) { _failures = 0; _openUntil = null; }
    }

    /// <summary>Counts a failed call (after the client's own retries); true when this failure opened the breaker.</summary>
    public bool Failure()
    {
        lock (_gate)
        {
            _failures++;
            if (_failures < FailureThreshold) return false;
            _openUntil = _now() + OpenFor;
            return true;
        }
    }

    public void Reset()
    {
        lock (_gate) { _failures = 0; _openUntil = null; }
    }
}
