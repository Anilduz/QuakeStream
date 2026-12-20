using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace QuakeStream.Core.Sources;

public sealed class UsgsOptions
{
    public Uri Endpoint { get; set; } = new("https://earthquake.usgs.gov/fdsnws/event/1/query");

    public double MinMagnitude { get; set; } = 2.5;

    /// <summary>Whole world (default). False limits the query to the box below.</summary>
    public bool Global { get; set; } = true;

    // Bounding box around Türkiye and its neighbours, used when Global is false.
    public double MinLatitude { get; set; } = 34.5;
    public double MaxLatitude { get; set; } = 43.0;
    public double MinLongitude { get; set; } = 24.5;
    public double MaxLongitude { get; set; } = 46.0;
}

/// <summary>Reads events from the USGS FDSN event service (GeoJSON). Used as a fallback provider.</summary>
public sealed class UsgsEarthquakeSource(HttpClient http, IOptions<UsgsOptions> options) : IEarthquakeSource
{
    public string Name => "USGS";

    public async Task<IReadOnlyList<Earthquake>> FetchAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken)
    {
        var o = options.Value;
        string F(double d) => d.ToString(CultureInfo.InvariantCulture);
        var query = string.Join('&',
            "format=geojson",
            $"starttime={from.UtcDateTime:yyyy-MM-ddTHH:mm:ss}",
            $"endtime={to.UtcDateTime:yyyy-MM-ddTHH:mm:ss}",
            $"minmagnitude={F(o.MinMagnitude)}",
            o.Global ? "" : $"minlatitude={F(o.MinLatitude)}&maxlatitude={F(o.MaxLatitude)}&minlongitude={F(o.MinLongitude)}&maxlongitude={F(o.MaxLongitude)}",
            "orderby=time").Replace("&&", "&");

        await using var stream = await http.GetStreamAsync(new Uri($"{o.Endpoint}?{query}"), cancellationToken);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        return Parse(document.RootElement);
    }

    internal static IReadOnlyList<Earthquake> Parse(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("features", out var features) || features.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var result = new List<Earthquake>();
        foreach (var feature in features.EnumerateArray())
        {
            if (feature.GetFlexibleString("id") is not { } id
                || !feature.TryGetProperty("properties", out var props)
                || !feature.TryGetProperty("geometry", out var geometry)
                || !geometry.TryGetProperty("coordinates", out var coords)
                || coords.GetArrayLength() < 3
                || !props.TryGetProperty("time", out var time) || time.ValueKind != JsonValueKind.Number)
            {
                continue;
            }

            result.Add(new Earthquake(
                Id: $"usgs:{id}",
                Provider: "USGS",
                OccurredAt: DateTimeOffset.FromUnixTimeMilliseconds(time.GetInt64()),
                Magnitude: props.GetFlexibleDouble("mag"),
                MagnitudeType: props.GetFlexibleString("magType") ?? "M",
                DepthKm: coords[2].GetDouble(),
                Latitude: coords[1].GetDouble(),
                Longitude: coords[0].GetDouble(),
                Location: props.GetFlexibleString("place") ?? "Unknown",
                Country: Querying.Countries.FromUsgsPlace(props.GetFlexibleString("place"))));
        }

        return result;
    }
}
