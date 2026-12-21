using System.Globalization;
using System.Text;
using QuakeStream.Core;
using QuakeStream.Core.Querying;
using QuakeStream.Web.Localization;

namespace QuakeStream.Web.Services.Archive;

/// <summary>Which events get a permanent page (section <c>Archive</c> in appsettings).</summary>
public sealed class ArchiveOptions
{
    /// <summary>Türkiye and nearby (inside <see cref="Region"/>): this magnitude and up.</summary>
    public double MinMagnitudeRegion { get; set; } = 4.0;

    /// <summary>Everywhere else.</summary>
    public double MinMagnitudeWorld { get; set; } = 6.0;

    /// <summary>"Türkiye and nearby": Türkiye's extent plus about 150 km around it.</summary>
    public double RegionMinLatitude { get; set; } = 34.0;
    public double RegionMaxLatitude { get; set; } = 43.5;
    public double RegionMinLongitude { get; set; } = 24.0;
    public double RegionMaxLongitude { get; set; } = 46.5;

    public bool InRegion(Earthquake q) =>
        q.Country == "TR"
        || q.Latitude >= RegionMinLatitude && q.Latitude <= RegionMaxLatitude
        && q.Longitude >= RegionMinLongitude && q.Longitude <= RegionMaxLongitude;

    public bool Qualifies(Earthquake q) => q.Magnitude >= (InRegion(q) ? MinMagnitudeRegion : MinMagnitudeWorld);

    public double LowestThreshold => Math.Min(MinMagnitudeRegion, MinMagnitudeWorld);
}

/// <summary>
/// One significant earthquake kept forever under a readable address. Holds its own copy of the event
/// (from the preferred agency), so the page does not depend on the live history.
/// </summary>
public sealed record ArchivedQuake(
    long Id,
    string Slug,
    Earthquake Quake,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt)
{
    public string Path(string lang) => ArchiveSlug.PagePath(Slug, lang);

    public int Year => QuakeText.ToTurkeyTime(Quake.OccurredAt).Year;

    public int Month => QuakeText.ToTurkeyTime(Quake.OccurredAt).Month;
}

/// <summary>What <see cref="QuakeArchive.ArchiveAsync"/> did with an event.</summary>
public sealed record ArchiveChange(ArchivedQuake Entry, bool Created, bool MagnitudeChanged, string? PreviousSlug);

/// <summary>Readable names and addresses of archived events: <c>/deprem/2026-12-21-malatya-yesilyurt-4-8</c>.</summary>
public static class ArchiveSlug
{
    public const string TrPrefix = "/deprem/";
    public const string EnPrefix = "/en/earthquake/";

    public static string PagePath(string slug, string lang) => (lang == L10n.En ? EnPrefix : TrPrefix) + slug;

    public static string IndexPath(string lang) => lang == L10n.En ? "/en/earthquake-archive" : "/deprem-arsivi";

    public static string YearPath(int year, string lang) => string.Create(CultureInfo.InvariantCulture, $"{IndexPath(lang)}/{year}");

    public static string MonthPath(int year, int month, string lang) => string.Create(CultureInfo.InvariantCulture, $"{IndexPath(lang)}/{year}/{month:00}");

    /// <summary>
    /// Date in Türkiye time, province, district when known, magnitude: <c>2026-12-21-malatya-yesilyurt-4-8</c>.
    /// Outside Türkiye the country (Turkish name) stands in for the province.
    /// </summary>
    public static string For(Earthquake q)
    {
        var date = QuakeText.ToTurkeyTime(q.OccurredAt).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var parts = new List<string> { date };
        if (ProvinceName(q) is { } province)
        {
            parts.Add(Segment(province));
            if (DistrictName(q) is { } district && Segment(district) is { Length: > 0 } d && d != Segment(province))
            {
                parts.Add(d);
            }
        }
        else if (q.Country is { } cc && cc != "TR" && Countries.IsKnown(cc))
        {
            parts.Add(Segment(Countries.Name(cc, L10n.Tr)));
        }
        else
        {
            // Sea areas and unnamed places: the first words of the agency's description.
            parts.Add(Segment(string.Join(' ', q.Location.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(4))));
        }

        parts.Add(q.Magnitude.ToString("0.0", CultureInfo.InvariantCulture).Replace('.', '-'));
        return string.Join('-', parts.Where(p => p.Length > 0));
    }

    /// <summary>Province in Türkiye, properly spelled ("MALATYA" → "Malatya"); null for events abroad or at sea.</summary>
    public static string? ProvinceName(Earthquake q)
    {
        if (q.Country is not (null or "TR"))
        {
            return null;
        }

        var raw = QuakeText.ProvinceOf(q);
        return Provinces.Find(raw)?.Name;
    }

    /// <summary>District: AFAD sends it; Kandilli's "KALE-YESILYURT (MALATYA)" gives the part before the parentheses.</summary>
    public static string? DistrictName(Earthquake q)
    {
        if (!string.IsNullOrWhiteSpace(q.District))
        {
            return q.District.Trim();
        }

        var open = q.Location.IndexOf('(');
        if (open <= 0 || ProvinceName(q) is null)
        {
            return null;
        }

        var before = q.Location[..open].Trim();
        // Kandilli puts the nearest village first: "KALE-YESILYURT" → "YESILYURT".
        if (before.LastIndexOf('-') is var dash and > 0)
        {
            before = before[(dash + 1)..];
        }

        return before.Length is > 1 and < 40 ? L10n.TrCulture.TextInfo.ToTitleCase(before.ToLower(L10n.TrCulture)) : null;
    }

    /// <summary>Lower-case ASCII words joined by dashes, Turkish letters folded (<see cref="QuakeText.Fold"/>).</summary>
    public static string Segment(string value)
    {
        var folded = QuakeText.Fold(value).Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(folded.Length);
        foreach (var c in folded)
        {
            if (c is >= 'a' and <= 'z' or >= '0' and <= '9')
            {
                sb.Append(c);
            }
            else if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }
            else if (sb.Length > 0 && sb[^1] != '-')
            {
                sb.Append('-');
            }
        }

        var s = sb.ToString().Trim('-');
        return s.Length > 50 ? s[..50].TrimEnd('-') : s;
    }

    /// <summary>True when <paramref name="slug"/> is <paramref name="baseSlug"/> or a numbered variant of it ("…-4-8-2").</summary>
    public static bool IsVariantOf(string slug, string baseSlug) =>
        slug == baseSlug
        || slug.Length > baseSlug.Length + 1 && slug.StartsWith(baseSlug + "-", StringComparison.Ordinal)
        && slug[(baseSlug.Length + 1)..].All(char.IsAsciiDigit);

    /// <summary>Only characters a slug can contain; anything else is not worth a database lookup.</summary>
    public static bool LooksValid(string? slug) =>
        slug is { Length: > 12 and < 120 } && slug.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-') && char.IsAsciiDigit(slug[0]);

    /// <summary>Agency preference for one event: AFAD in Türkiye and nearby, USGS elsewhere.</summary>
    public static int Rank(string provider, bool inRegion) => provider.ToUpperInvariant() switch
    {
        "AFAD" => inRegion ? 3 : 2,
        "KANDILLI" => inRegion ? 2 : 1,
        "USGS" => inRegion ? 1 : 3,
        _ => 0,
    };
}
