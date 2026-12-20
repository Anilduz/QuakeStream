using Microsoft.Extensions.Logging;

namespace QuakeStream.Core.Sources;

/// <summary>Tries each provider in order and returns the first successful answer.</summary>
public sealed class FallbackEarthquakeSource(IReadOnlyList<IEarthquakeSource> sources, ILogger<FallbackEarthquakeSource> logger) : IEarthquakeSource, IProviderReport
{
    public string Name => string.Join(" → ", sources.Select(s => s.Name));

    /// <summary>Provider that answered the last successful fetch.</summary>
    public string? LastProvider { get; private set; }

    public async Task<IReadOnlyList<Earthquake>> FetchAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken)
    {
        var failures = new List<Exception>();
        foreach (var source in sources)
        {
            try
            {
                var result = await source.FetchAsync(from, to, cancellationToken);
                LastProvider = source.Name;
                return result;
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Earthquake provider {Provider} failed, trying next", source.Name);
                failures.Add(ex);
            }
        }

        throw new AggregateException("All earthquake providers failed.", failures);
    }
}
