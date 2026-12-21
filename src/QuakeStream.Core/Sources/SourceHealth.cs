namespace QuakeStream.Core.Sources;

/// <summary>Last result of one provider (AFAD, Kandilli, USGS), for outage alerts and status pages.</summary>
public sealed record SourceState(string Name, DateTimeOffset? LastSuccess, DateTimeOffset? FailingSince, DateTimeOffset? LastFailure, string? LastError);

/// <summary>
/// Per-provider health. The composite source hides a single provider's failure (USGS keeps Türkiye
/// covered when AFAD is down), so each provider is tracked separately here.
/// </summary>
public sealed class SourceHealth
{
    private readonly Dictionary<string, SourceState> _states = new(StringComparer.Ordinal);

    public IReadOnlyList<SourceState> Snapshot()
    {
        lock (_states)
        {
            return [.. _states.Values.OrderBy(s => s.Name, StringComparer.Ordinal)];
        }
    }

    public void Succeeded(string name, DateTimeOffset at)
    {
        lock (_states)
        {
            _states[name] = Get(name) with { LastSuccess = at, FailingSince = null };
        }
    }

    public void Failed(string name, DateTimeOffset at, Exception error)
    {
        lock (_states)
        {
            var s = Get(name);
            // Type only: messages can contain addresses or keys.
            _states[name] = s with { FailingSince = s.FailingSince ?? at, LastFailure = at, LastError = error.GetType().Name };
        }
    }

    private SourceState Get(string name) => _states.GetValueOrDefault(name) ?? new SourceState(name, null, null, null, null);
}

/// <summary>Reports each fetch of <paramref name="inner"/> to <see cref="SourceHealth"/>.</summary>
public sealed class MonitoredEarthquakeSource(IEarthquakeSource inner, SourceHealth health, TimeProvider time) : IEarthquakeSource
{
    public string Name => inner.Name;

    public async Task<IReadOnlyList<Earthquake>> FetchAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken)
    {
        try
        {
            var result = await inner.FetchAsync(from, to, cancellationToken);
            health.Succeeded(inner.Name, time.GetUtcNow());
            return result;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            health.Failed(inner.Name, time.GetUtcNow(), ex);
            throw;
        }
    }
}
