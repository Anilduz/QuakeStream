using System.Collections.Concurrent;

namespace QuakeStream.Core;

public enum UpsertResult
{
    Unchanged,
    Added,
    Updated,
}

/// <summary>
/// Thread-safe, bounded in-memory store of the most recent earthquakes.
/// Providers revise magnitude/location after the first report, so events are upserted by id.
/// </summary>
public sealed class EarthquakeStore(int capacity = 20_000)
{
    private readonly ConcurrentDictionary<string, Earthquake> _items = new(StringComparer.Ordinal);
    private readonly Lock _trimLock = new();

    public int Count => _items.Count;

    public UpsertResult Upsert(Earthquake quake)
    {
        var result = UpsertResult.Unchanged;
        _items.AddOrUpdate(
            quake.Id,
            _ => { result = UpsertResult.Added; return quake; },
            (_, existing) =>
            {
                if (existing == quake)
                {
                    result = UpsertResult.Unchanged;
                    return existing;
                }

                result = UpsertResult.Updated;
                return quake;
            });

        if (result == UpsertResult.Added && _items.Count > capacity)
        {
            Trim();
        }

        return result;
    }

    public Earthquake? Find(string id) => _items.GetValueOrDefault(id);

    /// <summary>All stored events, unordered. Used for filtering and charts.</summary>
    public int Capacity => capacity;

    public IReadOnlyList<Earthquake> All() => _items.Values.ToList();

    /// <summary>
    /// The same event reported by another provider (for example AFAD and Kandilli, or a USGS
    /// fallback while AFAD was down): close in time, place and size, different provider.
    /// </summary>
    public Earthquake? FindDuplicate(Earthquake quake)
    {
        foreach (var other in _items.Values)
        {
            if (other.Provider != quake.Provider
                && Math.Abs((other.OccurredAt - quake.OccurredAt).TotalSeconds) <= 90
                && Math.Abs(other.Magnitude - quake.Magnitude) <= 1.0
                && Querying.Geo.DistanceKm(other, quake) <= 50)
            {
                return other;
            }
        }

        return null;
    }

    public IReadOnlyList<Earthquake> Recent(int limit = 200, double minMagnitude = 0) =>
        _items.Values
            .Where(q => q.Magnitude >= minMagnitude)
            .OrderByDescending(q => q.OccurredAt)
            .Take(limit)
            .ToList();

    private void Trim()
    {
        lock (_trimLock)
        {
            var overflow = _items.Count - capacity;
            if (overflow <= 0)
            {
                return;
            }

            foreach (var oldest in _items.Values.OrderBy(q => q.OccurredAt).Take(overflow).ToList())
            {
                _items.TryRemove(oldest.Id, out _);
            }
        }
    }
}
