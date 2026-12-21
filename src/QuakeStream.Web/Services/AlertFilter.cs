using QuakeStream.Core;
using QuakeStream.Core.Querying;

namespace QuakeStream.Web.Services;

/// <summary>Region and province matching shared by push and e-mail alerts.</summary>
public static class AlertFilter
{
    public const string Turkey = "tr";
    public const string World = "world";
    public const string Province = "province";

    /// <summary>Most provinces one subscription can pick; more than this is effectively "all of Türkiye".</summary>
    public const int MaxProvinces = 20;

    /// <summary>
    /// True when <paramref name="q"/> lies in the subscriber's region. "province" with no province
    /// (older subscriptions, or none picked) means all of Türkiye.
    /// </summary>
    public static bool InRegion(string region, IReadOnlyCollection<string>? provinces, Earthquake q)
    {
        var inTurkey = q.Country is null or "TR";
        switch (region)
        {
            case World:
                return true;
            case Turkey:
                return inTurkey;
            case Province:
                if (!inTurkey)
                {
                    return false;
                }

                if (provinces is null || provinces.Count == 0)
                {
                    return true;
                }

                var province = QuakeText.Fold(QuakeText.ProvinceOf(q));
                return province.Length > 0 && provinces.Any(p => QuakeText.Fold(p) == province);
            default:
                return false;
        }
    }

    /// <summary>
    /// Validated province names from slugs or names; null when any is unknown or there are too many.
    /// Duplicates are dropped.
    /// </summary>
    public static List<string>? ParseProvinces(IEnumerable<string?>? values)
    {
        var names = new List<string>();
        foreach (var v in values ?? [])
        {
            if (string.IsNullOrWhiteSpace(v))
            {
                continue;
            }

            if (Provinces.Find(v) is not { } p)
            {
                return null;
            }

            if (!names.Contains(p.Name))
            {
                names.Add(p.Name);
            }
        }

        return names.Count > MaxProvinces ? null : names;
    }

    /// <summary>Stored form: names joined with '|' (no province name contains it).</summary>
    public static string? Join(IReadOnlyCollection<string>? names) => names is { Count: > 0 } ? string.Join('|', names) : null;

    public static List<string> Split(string? stored) =>
        string.IsNullOrEmpty(stored) ? [] : [.. stored.Split('|', StringSplitOptions.RemoveEmptyEntries)];
}
