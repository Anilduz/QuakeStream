using System.Collections.Frozen;

namespace QuakeStream.Core.Querying;

/// <summary>
/// Country codes (ISO 3166-1 alpha-2) and their Turkish/English names. Providers describe places
/// in free text ("12 km SW of Ridgecrest, CA", "SINDIRGI (BALIKESIR)", "country": "Yunanistan");
/// this turns that into a code the map can filter by.
/// </summary>
public static class Countries
{
    private static readonly FrozenDictionary<string, (string Tr, string En)> ByCode =
        CountryData.All.ToFrozenDictionary(c => c.Code, c => (c.Tr, c.En), StringComparer.OrdinalIgnoreCase);

    private static readonly string[] UsStates =
    [
        "Alabama", "Alaska", "Arizona", "Arkansas", "California", "Colorado", "Connecticut", "Delaware", "Florida", "Georgia",
        "Hawaii", "Idaho", "Illinois", "Indiana", "Iowa", "Kansas", "Kentucky", "Louisiana", "Maine", "Maryland", "Massachusetts",
        "Michigan", "Minnesota", "Mississippi", "Missouri", "Montana", "Nebraska", "Nevada", "New Hampshire", "New Jersey",
        "New Mexico", "New York", "North Carolina", "North Dakota", "Ohio", "Oklahoma", "Oregon", "Pennsylvania", "Rhode Island",
        "South Carolina", "South Dakota", "Tennessee", "Texas", "Utah", "Vermont", "Virginia", "Washington", "West Virginia",
        "Wisconsin", "Wyoming",
        "AL", "AK", "AZ", "AR", "CA", "CO", "CT", "DE", "FL", "GA", "HI", "ID", "IL", "IN", "IA", "KS", "KY", "LA", "ME", "MD",
        "MA", "MI", "MN", "MS", "MO", "MT", "NE", "NV", "NH", "NJ", "NM", "NY", "NC", "ND", "OH", "OK", "OR", "PA", "RI", "SC",
        "SD", "TN", "TX", "UT", "VT", "VA", "WA", "WV", "WI", "WY",
    ];

    private static readonly (string Name, string Code)[] Aliases =
    [
        ("Turkey", "TR"), ("Turkiye", "TR"), ("USA", "US"), ("U.S.", "US"), ("Russia", "RU"), ("Iran", "IR"), ("Burma", "MM"),
        ("Myanmar", "MM"), ("Taiwan", "TW"), ("Vietnam", "VN"), ("Viet Nam", "VN"), ("Syria", "SY"), ("Fiji Islands", "FJ"),
        ("Philippine Islands", "PH"), ("Philippines", "PH"), ("Solomon Islands", "SB"), ("Vanuatu Islands", "VU"),
        ("South Sandwich Islands", "GS"), ("Kosovo", "XK"), ("Bosnia and Herzegovina", "BA"), ("North Macedonia", "MK"),
        ("Macedonia", "MK"), ("Czech Republic", "CZ"), ("Democratic Republic of the Congo", "CD"), ("Congo", "CG"),
        ("Ivory Coast", "CI"), ("East Timor", "TL"), ("Timor Leste", "TL"), ("Papua New Guinea", "PG"), ("New Britain", "PG"),
        ("New Ireland", "PG"), ("Bougainville", "PG"), ("Molucca Sea", "ID"), ("Sumatra", "ID"), ("Java", "ID"), ("Bali", "ID"),
        ("Kepulauan Talaud", "ID"), ("Kuril Islands", "RU"), ("Kamchatka", "RU"), ("Hokkaido", "JP"), ("Honshu", "JP"),
        ("Kyushu", "JP"), ("Izu Islands", "JP"), ("Ryukyu Islands", "JP"), ("Crete", "GR"), ("Dodecanese Islands", "GR"),
        ("Greece", "GR"), ("Cyprus", "CY"), ("Mexico", "MX"), ("B.C.", "CA"), ("British Columbia", "CA"), ("Yukon", "CA"),
        ("Quebec", "CA"), ("Ontario", "CA"), ("Northern Mariana Islands", "MP"), ("Guam", "GU"), ("Puerto Rico", "PR"),
        ("U.S. Virgin Islands", "VI"), ("Aleutian Islands", "US"),
    ];

    private static readonly FrozenDictionary<string, string> ByName = BuildNames();

    private static FrozenDictionary<string, string> BuildNames()
    {
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (code, tr, en) in CountryData.All)
        {
            names.TryAdd(QuakeText.Fold(en), code);
            names.TryAdd(QuakeText.Fold(tr), code);
        }

        foreach (var state in UsStates)
        {
            names[QuakeText.Fold(state)] = "US";
        }

        foreach (var (name, code) in Aliases)
        {
            names[QuakeText.Fold(name)] = code;
        }

        // "CA" is California for USGS; "Georgia" is ambiguous, USGS writes the country as "Georgia" and the state as "GA".
        names[QuakeText.Fold("Georgia")] = "GE";
        return names.ToFrozenDictionary(StringComparer.Ordinal);
    }

    public static IEnumerable<string> AllCodes => ByCode.Keys;

    public static bool IsKnown(string? code) => code is not null && ByCode.ContainsKey(code);

    /// <summary>Country name in the given language ("tr" or "en"); the code itself if unknown.</summary>
    public static string Name(string? code, string language = "tr") =>
        code is not null && ByCode.TryGetValue(code, out var n) ? (language == "en" ? n.En : n.Tr) : code ?? "";

    /// <summary>Code for a country (or US state / known region) name in Turkish or English, or null.</summary>
    public static string? FromName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        var key = QuakeText.Fold(name.Trim().TrimEnd('.'));
        if (ByName.TryGetValue(key, out var code))
        {
            return code;
        }

        // "Fiji region", "off the coast of Oregon", "near the coast of Chile", "south of the Fiji Islands"
        foreach (var prefix in new[] { "off the coast of ", "near the coast of ", "near the east coast of ", "south of the ", "north of ", "south of ", "east of ", "west of " })
        {
            if (key.StartsWith(prefix, StringComparison.Ordinal))
            {
                return FromName(key[prefix.Length..]);
            }
        }

        foreach (var suffix in new[] { " region", " islands", " island", " peninsula" })
        {
            if (key.EndsWith(suffix, StringComparison.Ordinal) && key.Length > suffix.Length)
            {
                var trimmed = key[..^suffix.Length];
                if (ByName.TryGetValue(trimmed, out code) || ByName.TryGetValue(trimmed + " islands", out code))
                {
                    return code;
                }
            }
        }

        return null;
    }

    /// <summary>USGS "place": the part after the last comma names the country or US state.</summary>
    public static string? FromUsgsPlace(string? place)
    {
        if (string.IsNullOrWhiteSpace(place))
        {
            return null;
        }

        var comma = place.LastIndexOf(", ", StringComparison.Ordinal);
        return FromName(comma >= 0 ? place[(comma + 2)..] : place);
    }
}
