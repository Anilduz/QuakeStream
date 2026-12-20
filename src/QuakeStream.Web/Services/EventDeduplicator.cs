using QuakeStream.Core;
using QuakeStream.Core.Querying;

namespace QuakeStream.Web.Services;

/// <summary>
/// AFAD, Kandilli and USGS often report the same event minutes apart, with slightly different
/// magnitudes. Remembers what was announced so each event goes out once.
/// </summary>
public sealed class EventDeduplicator(TimeSpan memory)
{
    private readonly List<Earthquake> _seen = [];

    /// <summary>
    /// Records <paramref name="q"/> and returns the largest magnitude already seen for the same event
    /// (same id, or within 2 minutes and 100 km), or null for a new event.
    /// </summary>
    public double? Seen(Earthquake q, DateTimeOffset now)
    {
        lock (_seen)
        {
            _seen.RemoveAll(a => now - a.OccurredAt > memory);
            var same = _seen.Where(a => a.Id == q.Id
                || (Math.Abs((a.OccurredAt - q.OccurredAt).TotalMinutes) <= 2 && Geo.DistanceKm(a, q) <= 100)).ToList();
            _seen.Add(q);
            return same.Count == 0 ? null : same.Max(a => a.Magnitude);
        }
    }
}
