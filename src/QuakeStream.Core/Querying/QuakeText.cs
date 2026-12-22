using System.Globalization;
using System.Text;

namespace QuakeStream.Core.Querying;

/// <summary>Text helpers shared by the UI, the API and the providers.</summary>
public static class QuakeText
{
    /// <summary>Türkiye has used UTC+3 all year since 2016.</summary>
    public static readonly TimeSpan TurkeyOffset = TimeSpan.FromHours(3);

    public static DateTimeOffset ToTurkeyTime(DateTimeOffset value) => value.ToOffset(TurkeyOffset);

    /// <summary>Türkiye time as "dd.MM.yyyy HH:mm" (or "dd.MM HH:mm" without the year), for the admin panel and notices.</summary>
    public static string TurkeyText(DateTimeOffset value, bool withYear = true) =>
        ToTurkeyTime(value).ToString(withYear ? "dd.MM.yyyy HH:mm" : "dd.MM HH:mm", CultureInfo.InvariantCulture);

    /// <summary>
    /// The province of an event: AFAD sends it, other providers put it in parentheses at the end
    /// of the location ("SINDIRGI (BALIKESIR)").
    /// </summary>
    public static string? ProvinceOf(Earthquake quake)
    {
        if (!string.IsNullOrWhiteSpace(quake.Province))
        {
            return quake.Province.Trim();
        }

        var location = quake.Location;
        var close = location.LastIndexOf(')');
        var open = close > 0 ? location.LastIndexOf('(', close) : -1;
        if (open < 0)
        {
            return null;
        }

        var inner = location[(open + 1)..close].Trim();
        return inner.Length is > 1 and < 40 ? inner : null;
    }

    /// <summary>
    /// Case and accent insensitive key for Turkish place names, so "BALIKESIR", "Balıkesir"
    /// and "balikesir" compare equal regardless of the server culture.
    /// </summary>
    public static string Fold(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(value.Length);
        foreach (var c in value.Trim())
        {
            sb.Append(c switch
            {
                'ı' or 'I' or 'İ' or 'i' => 'i',
                'ş' or 'Ş' => 's',
                'ğ' or 'Ğ' => 'g',
                'ü' or 'Ü' => 'u',
                'ö' or 'Ö' => 'o',
                'ç' or 'Ç' => 'c',
                'â' or 'Â' => 'a',
                'î' or 'Î' => 'i',
                'û' or 'Û' => 'u',
                _ => char.ToLowerInvariant(c),
            });
        }

        return sb.ToString();
    }

    /// <summary>Site-relative address of an event's own page: <c>/deprem/afad/654321</c>.</summary>
    public static string PathFor(Earthquake quake) => PathFor(quake.Id);

    public static string PathFor(string id)
    {
        var colon = id.IndexOf(':');
        return colon < 0
            ? $"/deprem/x/{Uri.EscapeDataString(id)}"
            : $"/deprem/{Uri.EscapeDataString(id[..colon])}/{Uri.EscapeDataString(id[(colon + 1)..])}";
    }

    public static string IdFromPath(string provider, string eventId) =>
        provider == "x" ? eventId : $"{provider}:{eventId}";

    public static string Describe(Earthquake q) =>
        string.Create(CultureInfo.InvariantCulture,
            $"{ToTurkeyTime(q.OccurredAt):dd.MM.yyyy HH:mm:ss} (TSİ) saatinde {q.Location} merkezli, {q.DepthKm:0.#} km derinlikte {q.Magnitude:0.0} büyüklüğünde ({q.MagnitudeType}) deprem. Kaynak: {q.Provider}.");
}
