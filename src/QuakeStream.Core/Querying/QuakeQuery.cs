namespace QuakeStream.Core.Querying;

/// <summary>Filter used by the map, the REST API, the RSS feed and the database.</summary>
public sealed record QuakeQuery
{
    public DateTimeOffset? From { get; init; }
    public DateTimeOffset? To { get; init; }
    public double MinMagnitude { get; init; }
    public double? MaxMagnitude { get; init; }
    public double? MinDepthKm { get; init; }
    public double? MaxDepthKm { get; init; }

    /// <summary>Province name in any casing ("Balıkesir", "BALIKESIR").</summary>
    public string? Province { get; init; }

    /// <summary>ISO 3166-1 alpha-2 code, e.g. "TR".</summary>
    public string? Country { get; init; }

    public int Limit { get; init; } = 200;

    public const int MaxLimit = 2000;

    public bool Matches(Earthquake q) =>
        q.Magnitude >= MinMagnitude
        && (MaxMagnitude is not { } maxMag || q.Magnitude <= maxMag)
        && (From is not { } from || q.OccurredAt >= from)
        && (To is not { } to || q.OccurredAt <= to)
        && (MinDepthKm is not { } minDepth || q.DepthKm >= minDepth)
        && (MaxDepthKm is not { } maxDepth || q.DepthKm < maxDepth)
        && (string.IsNullOrWhiteSpace(Country) || string.Equals(q.Country, Country, StringComparison.OrdinalIgnoreCase))
        && (string.IsNullOrWhiteSpace(Province) || QuakeText.Fold(QuakeText.ProvinceOf(q)) == QuakeText.Fold(Province));

    public IReadOnlyList<Earthquake> Apply(IEnumerable<Earthquake> quakes) =>
        quakes.Where(Matches)
            .OrderByDescending(q => q.OccurredAt)
            .Take(Math.Clamp(Limit, 1, MaxLimit))
            .ToList();
}
