using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using QuakeStream.Core.Querying;

namespace QuakeStream.Core.Sources;

public sealed class KandilliOptions
{
    /// <summary>Kandilli Observatory (KOERI) list of the last 500 events, plain text inside &lt;pre&gt;.</summary>
    public Uri Endpoint { get; set; } = new("http://www.koeri.boun.edu.tr/scripts/lst0.asp");

    public bool Enabled { get; set; } = true;

    public double MinMagnitude { get; set; } = 1.0;
}

/// <summary>
/// Reads Boğaziçi University Kandilli Observatory's latest-events list. It has no JSON API and
/// no event ids, so the id is built from the origin time and rounded coordinates.
/// </summary>
public sealed partial class KandilliEarthquakeSource(HttpClient http, IOptions<KandilliOptions> options) : IEarthquakeSource
{
    static KandilliEarthquakeSource() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public string Name => "Kandilli";

    public async Task<IReadOnlyList<Earthquake>> FetchAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken)
    {
        var bytes = await http.GetByteArrayAsync(options.Value.Endpoint, cancellationToken);
        // The page is served as windows-1254 (Turkish); a UTF-8 BOM or header would win if present.
        var text = DecodeTurkish(bytes);
        var min = options.Value.MinMagnitude;
        var quakes = Parse(text).Where(q => q.OccurredAt >= from && q.OccurredAt <= to && q.Magnitude >= min).ToList();
        if (quakes.Count == 0 && !text.Contains("Tarih", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Kandilli response did not contain the event list.");
        }

        return quakes;
    }

    internal static string DecodeTurkish(byte[] bytes)
    {
        if (bytes is [0xEF, 0xBB, 0xBF, ..])
        {
            return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        }

        try
        {
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return Encoding.GetEncoding(1254).GetString(bytes);
        }
    }

    // 2026.12.20 18:12:45  39.2185   28.1702        7.0      -.-  3.4  -.-   SINDIRGI (BALIKESIR)                              İlksel
    [GeneratedRegex(@"^(?<date>\d{4}\.\d{2}\.\d{2})\s+(?<time>\d{2}:\d{2}:\d{2})\s+(?<lat>-?\d+\.\d+)\s+(?<lon>-?\d+\.\d+)\s+(?<depth>\d+(?:\.\d+)?)\s+(?<md>\S+)\s+(?<ml>\S+)\s+(?<mw>\S+)\s+(?<place>\S.*?)(?:\s{2,}(?<quality>\S.*?))?\s*$", RegexOptions.Multiline)]
    private static partial Regex LineRegex();

    internal static IReadOnlyList<Earthquake> Parse(string text)
    {
        var result = new List<Earthquake>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match m in LineRegex().Matches(text.Replace("\r", string.Empty)))
        {
            if (!DateTime.TryParseExact($"{m.Groups["date"].Value} {m.Groups["time"].Value}", "yyyy.MM.dd HH:mm:ss",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out var local))
            {
                continue;
            }

            // Times are Turkish local time (UTC+3).
            var occurredAt = new DateTimeOffset(local, QuakeText.TurkeyOffset).ToUniversalTime();
            var lat = double.Parse(m.Groups["lat"].Value, CultureInfo.InvariantCulture);
            var lon = double.Parse(m.Groups["lon"].Value, CultureInfo.InvariantCulture);
            var depth = double.Parse(m.Groups["depth"].Value, CultureInfo.InvariantCulture);

            // Prefer moment magnitude, then local, then duration magnitude; "-.-" means not computed.
            var (magnitude, type) = Magnitude(m.Groups["mw"].Value, "MW")
                ?? Magnitude(m.Groups["ml"].Value, "ML")
                ?? Magnitude(m.Groups["md"].Value, "MD")
                ?? (0, "ML");
            if (magnitude <= 0)
            {
                continue;
            }

            var place = m.Groups["place"].Value.Trim();
            var id = string.Create(CultureInfo.InvariantCulture,
                $"kandilli:{occurredAt:yyyyMMddHHmmss}-{Math.Round(lat * 100):0}-{Math.Round(lon * 100):0}");
            if (!seen.Add(id))
            {
                continue;
            }

            var quake = new Earthquake(id, "Kandilli", occurredAt, magnitude, type, depth, lat, lon, place);
            // "(BALIKESIR)" is a Turkish province, "(YUNANISTAN)" a neighbouring country; sea areas have neither.
            var inParentheses = QuakeText.ProvinceOf(quake);
            var foreign = Countries.FromName(inParentheses) is { } code && code != "TR" ? code : null;
            result.Add(foreign is not null
                ? quake with { Country = foreign }
                : quake with { Province = inParentheses, Country = inParentheses is null ? null : "TR" });
        }

        return result;
    }

    private static (double, string)? Magnitude(string value, string type) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var m) && m > 0 ? (m, type) : null;
}
