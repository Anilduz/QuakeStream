using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace QuakeStream.Core.Sources;

public sealed class AfadOptions
{
    /// <summary>AFAD event-service filter endpoint. See https://deprem.afad.gov.tr/event-service.</summary>
    public Uri Endpoint { get; set; } = new("https://servisnet.afad.gov.tr/apigateway/deprem/apiv2/event/filter");

    public double MinMagnitude { get; set; } = 1.0;

    public int Limit { get; set; } = 500;
}

/// <summary>Reads events from AFAD (Disaster and Emergency Management Presidency of Türkiye).</summary>
public sealed class AfadEarthquakeSource(HttpClient http, IOptions<AfadOptions> options) : IEarthquakeSource
{
    // AFAD expects UTC timestamps in this exact format.
    private const string TimeFormat = "yyyy-MM-dd HH:mm:ss";

    public string Name => "AFAD";

    public async Task<IReadOnlyList<Earthquake>> FetchAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken)
    {
        var o = options.Value;
        var query = string.Join('&',
            $"start={Uri.EscapeDataString(from.UtcDateTime.ToString(TimeFormat, CultureInfo.InvariantCulture))}",
            $"end={Uri.EscapeDataString(to.UtcDateTime.ToString(TimeFormat, CultureInfo.InvariantCulture))}",
            $"minmag={o.MinMagnitude.ToString(CultureInfo.InvariantCulture)}",
            "orderby=timedesc",
            $"limit={o.Limit}");

        await using var stream = await http.GetStreamAsync(new Uri($"{o.Endpoint}?{query}"), cancellationToken);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        return Parse(document.RootElement);
    }

    internal static IReadOnlyList<Earthquake> Parse(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var result = new List<Earthquake>(root.GetArrayLength());
        foreach (var item in root.EnumerateArray())
        {
            var province = item.GetFlexibleString("province");
            var id = item.GetFlexibleString("eventID");
            var date = item.GetFlexibleString("date");
            if (id is null || date is null
                || !DateTime.TryParse(date, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var occurredAt))
            {
                continue;
            }

            result.Add(new Earthquake(
                Id: $"afad:{id}",
                Provider: "AFAD",
                OccurredAt: new DateTimeOffset(occurredAt, TimeSpan.Zero),
                Magnitude: item.GetFlexibleDouble("magnitude"),
                MagnitudeType: item.GetFlexibleString("type") ?? "ML",
                DepthKm: item.GetFlexibleDouble("depth"),
                Latitude: item.GetFlexibleDouble("latitude"),
                Longitude: item.GetFlexibleDouble("longitude"),
                Location: item.GetFlexibleString("location") ?? "Unknown",
                Province: province,
                District: item.GetFlexibleString("district"),
                // AFAD sends "Türkiye", "Yunanistan", ... or null for sea areas; a province means Türkiye.
                Country: Querying.Countries.FromName(item.GetFlexibleString("country")) ?? (province is null ? null : "TR")));
        }

        return result;
    }
}
