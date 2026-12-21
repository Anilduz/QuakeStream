using System.Globalization;
using QuakeStream.Core.Querying;
using QuakeStream.Web.Localization;

namespace QuakeStream.Web.Services.Embed;

/// <summary>
/// Options of an embedded widget, read from its query string. Anything unknown or out of range falls back
/// to a default, so a mistyped iframe address still shows something useful instead of an error.
/// </summary>
public sealed record EmbedParams(double MinMagnitude, string Region, Provinces.Province? Province, int Count, string Theme, string Lang)
{
    public const int MinCount = 5;
    public const int MaxCount = 50;
    public const int DefaultCount = 10;
    public const double DefaultMinMagnitude = 2.0;

    public static EmbedParams Default { get; } = new(DefaultMinMagnitude, "tr", null, DefaultCount, "auto", L10n.Tr);

    public bool English => Lang == L10n.En;

    /// <summary>Country filter for the API: Türkiye unless the world was asked for (a province implies Türkiye).</summary>
    public string? Country => Region == "world" && Province is null ? null : "TR";

    public static EmbedParams Parse(IQueryCollection query)
    {
        var min = double.TryParse(First(query, "min", "minMagnitude"), NumberStyles.Float, CultureInfo.InvariantCulture, out var m) && double.IsFinite(m)
            ? Math.Clamp(Math.Round(m, 1), 0, 9)
            : DefaultMinMagnitude;
        var region = First(query, "region", "bolge") is "world" or "dunya" ? "world" : "tr";
        var province = Provinces.Find(First(query, "province", "il"));
        var count = int.TryParse(First(query, "count", "adet"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var c)
            ? Math.Clamp(c, MinCount, MaxCount)
            : DefaultCount;
        var theme = First(query, "theme", "tema") switch
        {
            "light" or "acik" => "light",
            "dark" or "koyu" => "dark",
            _ => "auto",
        };
        var lang = First(query, "lang", "dil") == L10n.En ? L10n.En : L10n.Tr;
        return new EmbedParams(min, region, province, count, theme, lang);
    }

    /// <summary>The filter for the server-rendered first view; the script then asks the API with the same values.</summary>
    public QuakeQuery ToQuery(int limit) => new()
    {
        MinMagnitude = MinMagnitude,
        Country = Country,
        Province = Province?.Name,
        From = DateTimeOffset.UtcNow.AddDays(-30),
        Limit = limit,
    };

    /// <summary>Query string for /api/quakes with the same filter.</summary>
    public string ApiQuery(int limit)
    {
        var parts = new List<string>
        {
            "limit=" + limit.ToString(CultureInfo.InvariantCulture),
            "minMagnitude=" + MinMagnitude.ToString("0.0", CultureInfo.InvariantCulture),
            "hours=720",
        };
        if (Country is { } country)
        {
            parts.Add("country=" + country);
        }

        if (Province is { } p)
        {
            parts.Add("province=" + Uri.EscapeDataString(p.Slug));
        }

        return string.Join('&', parts);
    }

    private static string? First(IQueryCollection query, params string[] keys)
    {
        foreach (var key in keys)
        {
            if (query.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v.ToString()))
            {
                return v.ToString().Trim().ToLowerInvariant();
            }
        }

        return null;
    }
}
