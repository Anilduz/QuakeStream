namespace QuakeStream.Core.Sources;

/// <summary>A provider of recent earthquake events (AFAD, USGS, ...).</summary>
public interface IEarthquakeSource
{
    string Name { get; }

    /// <summary>Returns events that occurred in the [<paramref name="from"/>, <paramref name="to"/>] window.</summary>
    Task<IReadOnlyList<Earthquake>> FetchAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken);
}
