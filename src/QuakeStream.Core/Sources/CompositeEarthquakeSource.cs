using Microsoft.Extensions.Logging;
using QuakeStream.Core.Querying;

namespace QuakeStream.Core.Sources;

/// <summary>Which provider(s) answered the last fetch, for health and status pages.</summary>
public interface IProviderReport
{
    string? LastProvider { get; }
}

/// <summary>
/// Regional sources (AFAD → Kandilli) for Türkiye plus a global source (USGS) for the rest of the
/// world, queried in parallel. A partial answer is still an answer: if AFAD and Kandilli are both
/// down, USGS keeps Türkiye covered for M2.5+. When the regional source answers, USGS copies of the
/// same events are dropped so the more detailed AFAD record wins.
/// </summary>
public sealed class CompositeEarthquakeSource(IEarthquakeSource regional, IEarthquakeSource global, ILogger<CompositeEarthquakeSource> logger)
    : IEarthquakeSource, IProviderReport
{
    public string Name => $"{regional.Name} + {global.Name}";

    public string? LastProvider { get; private set; }

    public async Task<IReadOnlyList<Earthquake>> FetchAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken)
    {
        var regionalTask = regional.FetchAsync(from, to, cancellationToken);
        var globalTask = global.FetchAsync(from, to, cancellationToken);
        var local = await Settle(regionalTask, regional.Name);
        var world = await Settle(globalTask, global.Name);

        if (local.Error is not null && world.Error is not null)
        {
            throw new AggregateException("All earthquake providers failed.", local.Error, world.Error);
        }

        var regionalName = (regional as IProviderReport)?.LastProvider ?? regional.Name;
        LastProvider = (local.Error, world.Error) switch
        {
            (null, null) => $"{regionalName} + {global.Name}",
            (null, _) => regionalName,
            _ => global.Name,
        };

        var result = new List<Earthquake>(local.Items);
        foreach (var quake in world.Items)
        {
            var duplicate = local.Items.Any(l =>
                Math.Abs((l.OccurredAt - quake.OccurredAt).TotalSeconds) <= 90
                && Math.Abs(l.Magnitude - quake.Magnitude) <= 1.0
                && Geo.DistanceKm(l, quake) <= 50);
            if (!duplicate)
            {
                result.Add(quake);
            }
        }

        return result;
    }

    private async Task<(IReadOnlyList<Earthquake> Items, Exception? Error)> Settle(Task<IReadOnlyList<Earthquake>> task, string name)
    {
        try
        {
            return (await task, null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Earthquake provider {Provider} failed", name);
            return ([], ex);
        }
    }
}
