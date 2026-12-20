using System.Globalization;
using Microsoft.AspNetCore.WebUtilities;

namespace QuakeStream.Web.Services;

/// <summary>
/// The visitor's last map filters, kept in a first-party preference cookie (<c>qs-filtre</c>) in the
/// same form as the address query (<c>aralik=24h&amp;min=3&amp;il=malatya</c>). The cookie is written
/// in the browser when filters change and read here so the page opens with them.
/// </summary>
public sealed record FilterPrefs(string? Range, double? MinMagnitude, string? Country, string? Depth, string? Province, bool Heatmap)
{
    public const string CookieName = "qs-filtre";

    public static FilterPrefs? FromCookie(HttpContext? http) =>
        http?.Request.Cookies[CookieName] is { Length: > 0 and < 400 } raw ? Parse(raw) : null;

    public static FilterPrefs Parse(string raw)
    {
        var q = QueryHelpers.ParseQuery(raw.StartsWith('?') ? raw : "?" + raw);
        string? S(string key) => q.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v) ? v.ToString() : null;
        return new FilterPrefs(
            S("aralik"),
            double.TryParse(S("min"), NumberStyles.Float, CultureInfo.InvariantCulture, out var min) ? min : null,
            S("ulke"),
            S("derinlik"),
            S("il"),
            S("isi") == "1");
    }
}
