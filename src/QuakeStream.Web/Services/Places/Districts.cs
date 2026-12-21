using QuakeStream.Core;
using QuakeStream.Core.Querying;

namespace QuakeStream.Web.Services.Places;

/// <summary>
/// Türkiye's 973 districts (ilçe) with an approximate centre, for the district pages
/// (<c>/il/malatya/yesilyurt</c>). The table itself is in Districts.g.cs.
/// </summary>
public static partial class Districts
{
    /// <summary>Events this close to a district's centre count for that district even when the source names another place.</summary>
    public const double NearbyKm = 25;

    private readonly record struct RawDistrict(string ProvinceSlug, string Name, double Latitude, double Longitude);

    public sealed record District(Provinces.Province Province, string Name, string Slug, double Latitude, double Longitude)
    {
        /// <summary>Comparison key: folded, without spaces ("19 Mayıs" → "19mayis").</summary>
        internal string Key { get; } = Districts.Key(Name);
    }

    public static readonly IReadOnlyList<District> All = Raw()
        .Select(r => new District(Provinces.Find(r.ProvinceSlug) ?? throw new InvalidOperationException(r.ProvinceSlug), r.Name, Slugify(r.Name), r.Latitude, r.Longitude))
        .OrderBy(d => d.Province.Slug, StringComparer.Ordinal)
        .ThenBy(d => d.Name, StringComparer.Create(System.Globalization.CultureInfo.GetCultureInfo("tr-TR"), false))
        .ToList();

    private static readonly Dictionary<string, List<District>> ByProvince = All
        .GroupBy(d => d.Province.Slug)
        .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);

    private static readonly Dictionary<(string, string), District> ByKey = All.ToDictionary(d => (d.Province.Slug, d.Key));

    // 0.5° cells: "which districts are near this point" without measuring all 973.
    private const double Cell = 0.5;
    private static readonly Dictionary<(int, int), List<District>> Grid = All
        .GroupBy(d => CellOf(d.Latitude, d.Longitude))
        .ToDictionary(g => g.Key, g => g.ToList());

    public static IReadOnlyList<District> InProvince(Provinces.Province p) => ByProvince.GetValueOrDefault(p.Slug) ?? [];

    /// <summary>A district by province and district slug or any spelling of its name ("YESILYURT", "Yeşilyurt").</summary>
    public static District? Find(Provinces.Province p, string? district) =>
        string.IsNullOrWhiteSpace(district) ? null : ByKey.GetValueOrDefault((p.Slug, Key(district)));

    public static string PagePath(District d, string lang) =>
        lang == "en" ? $"/en/province/{d.Province.Slug}/{d.Slug}" : $"/il/{d.Province.Slug}/{d.Slug}";

    /// <summary>
    /// The district a source names for an event: AFAD's district field, or the place before the
    /// province in parentheses ("Yeşilyurt (Malatya)", Kandilli's "GOKDERE-YESILYURT (MALATYA)").
    /// </summary>
    public static District? NamedIn(Earthquake q)
    {
        if (Provinces.Find(QuakeText.ProvinceOf(q)) is not { } province)
        {
            return null;
        }

        if (Find(province, q.District) is { } byField)
        {
            return byField;
        }

        var location = q.Location;
        var open = location.LastIndexOf('(');
        var head = open > 0 ? location[..open] : location;
        foreach (var part in head.Split(['-', '/', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Reverse())
        {
            if (Find(province, part) is { } d)
            {
                return d;
            }

            // Kandilli writes the central district as MERKEZ; it carries the province's name (Kars → Kars).
            if (Key(part) == "merkez" && Find(province, province.Name) is { } centre)
            {
                return centre;
            }
        }

        // AFAD writes "Malatya (Merkez)" for the city itself.
        if (open > 0 && Key(location[(open + 1)..].TrimEnd(')', ' ')) == "merkez" && Find(province, head) is { } city)
        {
            return city;
        }

        return null;
    }

    /// <summary>Whether an event belongs on a district's page: named for it, or within <see cref="NearbyKm"/> of its centre.</summary>
    public static bool Covers(District d, Earthquake q) =>
        ReferenceEquals(NamedIn(q), d) || DistanceKm(d, q) <= NearbyKm;

    public static double DistanceKm(District d, Earthquake q) => Geo.DistanceKm(d.Latitude, d.Longitude, q.Latitude, q.Longitude);

    /// <summary>Every district an event counts for (named or nearby).</summary>
    public static IEnumerable<District> CoveredBy(Earthquake q)
    {
        var named = NamedIn(q);
        if (named is not null)
        {
            yield return named;
        }

        var (row, col) = CellOf(q.Latitude, q.Longitude);
        for (var r = row - 1; r <= row + 1; r++)
        {
            for (var c = col - 1; c <= col + 1; c++)
            {
                if (!Grid.TryGetValue((r, c), out var cell))
                {
                    continue;
                }

                foreach (var d in cell)
                {
                    if (!ReferenceEquals(d, named) && DistanceKm(d, q) <= NearbyKm)
                    {
                        yield return d;
                    }
                }
            }
        }
    }

    /// <summary>Districts with at least one event in the given list: the ones worth indexing.</summary>
    public static HashSet<District> Active(IEnumerable<Earthquake> quakes)
    {
        var set = new HashSet<District>();
        foreach (var q in quakes)
        {
            set.UnionWith(CoveredBy(q));
        }

        return set;
    }

    /// <summary>Nearest other districts by centre, for "nearby districts" links.</summary>
    public static IReadOnlyList<District> Neighbours(District d, int count) =>
        All.Where(o => !ReferenceEquals(o, d))
            .OrderBy(o => Geo.DistanceKm(d.Latitude, d.Longitude, o.Latitude, o.Longitude))
            .Take(count)
            .ToList();

    /// <summary>Events recorded in or off Türkiye by AFAD/Kandilli, or placed in Türkiye by USGS.</summary>
    public static bool IsTurkey(Earthquake q) => q.Country == "TR" || (q.Country is null && q.Provider != "USGS");

    internal static string Key(string name) => QuakeText.Fold(name).Replace(" ", "", StringComparison.Ordinal);

    internal static string Slugify(string name)
    {
        var folded = QuakeText.Fold(name);
        var chars = folded.Select(c => char.IsAsciiLetterOrDigit(c) ? c : '-').ToArray();
        return string.Join('-', new string(chars).Split('-', StringSplitOptions.RemoveEmptyEntries));
    }

    private static (int, int) CellOf(double lat, double lon) => ((int)Math.Floor(lat / Cell), (int)Math.Floor(lon / Cell));
}
