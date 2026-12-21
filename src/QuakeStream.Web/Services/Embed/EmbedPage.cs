using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using QuakeStream.Core;
using QuakeStream.Web.Localization;

namespace QuakeStream.Web.Services.Embed;

/// <summary>
/// HTML of the embeddable widgets. Deliberately not a Blazor page: no framework script, no circuit,
/// no cookies, no analytics, no service worker. The first view is rendered here; js/embed.js then
/// refreshes it from the JSON API every minute.
/// </summary>
public static class EmbedPage
{
    public const string ListKind = "list";
    public const string MapKind = "map";

    public static string Render(string kind, EmbedParams p, IReadOnlyList<Earthquake> quakes, string baseUrl, MapOptions map)
    {
        var lang = p.Lang;
        var isMap = kind == MapKind;
        var title = L10n.T(lang, isMap ? "embed.map.title" : "embed.list.title");
        var home = baseUrl + (p.Province is { } prov ? Provinces.PagePath(prov, lang) : L10n.HomePath(lang));
        var sources = p.Country == "TR" ? "AFAD · Kandilli" : "AFAD · Kandilli · USGS";

        var config = JsonSerializer.Serialize(new
        {
            kind,
            lang,
            api = "/api/quakes?" + p.ApiQuery(p.Count),
            refreshMs = 60_000,
            region = p.Province is not null ? "province" : p.Region,
            detailBase = baseUrl + (lang == L10n.En ? "/en/earthquake" : "/deprem"),
            tiles = isMap ? new { light = map.TileUrlLight, dark = map.TileUrlDark, attribution = map.Attribution } : null,
            text = new
            {
                empty = L10n.T(lang, "embed.empty"),
                depth = L10n.T(lang, "embed.depth"),
                tz = L10n.TimeZoneLabel(lang),
                details = L10n.T(lang, "embed.details"),
            },
            quakes = quakes.Select(q => new { q.Id, q.OccurredAt, q.Magnitude, q.DepthKm, q.Latitude, q.Longitude, q.Location, q.Country }),
        }, JsonSerializerOptions.Web).Replace("</", "<\\/", StringComparison.Ordinal);

        var sb = new StringBuilder(8 * 1024);
        sb.Append("<!DOCTYPE html>\n<html lang=\"").Append(lang).Append('"');
        if (p.Theme != "auto")
        {
            sb.Append(" data-theme=\"").Append(p.Theme).Append('"');
        }

        sb.Append(">\n<head>\n<meta charset=\"utf-8\" />\n<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\" />\n");
        sb.Append("<meta name=\"robots\" content=\"noindex\" />\n");
        sb.Append("<meta name=\"referrer\" content=\"strict-origin-when-cross-origin\" />\n");
        sb.Append("<title>").Append(H(title)).Append(" · ").Append(H(L10n.AppName(lang))).Append("</title>\n");
        if (isMap)
        {
            sb.Append("<link rel=\"stylesheet\" href=\"/lib/leaflet/leaflet.css\" />\n");
        }

        sb.Append("<style>").Append(Css).Append("</style>\n</head>\n<body class=\"").Append(isMap ? "qe-map-body" : "qe-list-body").Append("\">\n");
        sb.Append("<div class=\"qe\">\n");
        sb.Append("<header class=\"qe-head\"><span class=\"qe-title\">").Append(H(title));
        if (p.Province is { } pr)
        {
            sb.Append(" · ").Append(H(pr.Name));
        }

        sb.Append("</span><span class=\"qe-filter\">M").Append(p.MinMagnitude.ToString("0.0", CultureInfo.InvariantCulture)).Append("+</span></header>\n");

        if (isMap)
        {
            sb.Append("<div id=\"qe-map\" class=\"qe-mapbox\" role=\"img\" aria-label=\"").Append(H(title)).Append("\"></div>\n");
        }
        else
        {
            sb.Append("<ol class=\"qe-list\" data-list>\n");
            if (quakes.Count == 0)
            {
                sb.Append("<li class=\"qe-empty\">").Append(H(L10n.T(lang, "embed.empty"))).Append("</li>\n");
            }

            foreach (var q in quakes)
            {
                var sev = q.Severity.ToString().ToLowerInvariant();
                var t = L10n.LocalTime(q.OccurredAt, lang);
                sb.Append("<li class=\"sev-").Append(sev).Append("\"><a href=\"").Append(H(baseUrl + L10n.QuakePath(q, lang)))
                    .Append("\" target=\"_blank\" rel=\"noopener\"><span class=\"qe-mag\">")
                    .Append(q.Magnitude.ToString("0.0", CultureInfo.InvariantCulture)).Append("</span><span class=\"qe-where\">")
                    .Append(H(L10n.Place(q, lang))).Append("</span><span class=\"qe-when\"><time datetime=\"")
                    .Append(q.OccurredAt.UtcDateTime.ToString("O", CultureInfo.InvariantCulture)).Append("\">")
                    .Append(t.ToString(lang == L10n.En ? "dd MMM HH:mm" : "dd.MM HH:mm", L10n.Culture(lang))).Append(' ').Append(L10n.TimeZoneLabel(lang))
                    .Append("</time> · ").Append(q.DepthKm.ToString("0.#", CultureInfo.InvariantCulture)).Append(" km</span></a></li>\n");
            }

            sb.Append("</ol>\n");
        }

        sb.Append("<footer class=\"qe-foot\"><span class=\"qe-src\">").Append(H(L10n.T(lang, "embed.source"))).Append(": ").Append(sources).Append("</span>");
        sb.Append("<a class=\"qe-brand\" href=\"").Append(H(home)).Append("\" target=\"_blank\" rel=\"noopener\">").Append(H(L10n.AppName(lang))).Append(" ↗</a></footer>\n");
        sb.Append("</div>\n");
        sb.Append("<script id=\"qe-data\" type=\"application/json\">").Append(config).Append("</script>\n");
        if (isMap)
        {
            sb.Append("<script src=\"/lib/leaflet/leaflet.js\"></script>\n");
            sb.Append("<script src=\"/js/tileFallback.js\"></script>\n");
        }

        sb.Append("<script src=\"/js/embed.js\" defer></script>\n</body>\n</html>\n");
        return sb.ToString();
    }

    private static string H(string value) => WebUtility.HtmlEncode(value);

    // Only the tokens the widget needs (from css/theme.css), so the page stays a few kilobytes.
    private const string Css = """
:root{--paper:#f1f4f5;--sheet:#fff;--ink:#14212b;--ink-2:#53636e;--rule:#d6dde1;--trace:#1f4f7a;--m-minor:#7a8f9f;--m-light:#c99512;--m-strong:#d9621a;--m-major:#c4302b;color-scheme:light}
:root[data-theme=dark]{--paper:#0d171e;--sheet:#122029;--ink:#e3eaee;--ink-2:#93a4af;--rule:#20313c;--trace:#86b8e2;--m-minor:#8aa1b1;--m-light:#f0c03c;--m-strong:#ff8a3d;--m-major:#ff5a4a;color-scheme:dark}
@media (prefers-color-scheme:dark){:root:not([data-theme]){--paper:#0d171e;--sheet:#122029;--ink:#e3eaee;--ink-2:#93a4af;--rule:#20313c;--trace:#86b8e2;--m-minor:#8aa1b1;--m-light:#f0c03c;--m-strong:#ff8a3d;--m-major:#ff5a4a;color-scheme:dark}}
@font-face{font-family:"Barlow Semi Condensed";font-weight:600;font-display:swap;src:url(/lib/fonts/barlow-semi-condensed-latin-600-normal.woff2) format("woff2");unicode-range:U+0000-00FF}
*{box-sizing:border-box}
html,body{margin:0;height:100%}
body{background:var(--sheet);color:var(--ink);font:14px/1.4 system-ui,-apple-system,"Segoe UI",Roboto,sans-serif}
.qe{display:flex;flex-direction:column;height:100%;border:1px solid var(--rule)}
.qe-head{display:flex;justify-content:space-between;align-items:baseline;gap:8px;padding:8px 12px;border-bottom:1px solid var(--rule)}
.qe-title{font-weight:600}
.qe-filter{color:var(--ink-2);font-size:12px;font-family:"Barlow Semi Condensed",system-ui,sans-serif}
.qe-list{list-style:none;margin:0;padding:0;overflow:auto;flex:1}
.qe-list li{border-bottom:1px solid var(--rule)}
.qe-list a{display:grid;grid-template-columns:48px 1fr;grid-template-rows:auto auto;column-gap:10px;padding:7px 12px;color:inherit;text-decoration:none}
.qe-list a:hover,.qe-list a:focus-visible{background:var(--paper)}
.qe-mag{grid-row:span 2;align-self:center;text-align:center;font:600 20px/1 "Barlow Semi Condensed",system-ui,sans-serif;padding:6px 0;border-radius:4px;color:var(--sheet);background:var(--m-minor)}
.sev-light .qe-mag{background:var(--m-light);color:#14212b}
.sev-strong .qe-mag{background:var(--m-strong)}
.sev-major .qe-mag{background:var(--m-major)}
.qe-where{overflow:hidden;text-overflow:ellipsis;white-space:nowrap}
.qe-when{color:var(--ink-2);font-size:12px}
.qe-empty{padding:16px 12px;color:var(--ink-2)}
.qe-mapbox{flex:1;min-height:160px;background:var(--paper)}
.qe-foot{display:flex;justify-content:space-between;align-items:center;gap:8px;padding:6px 12px;border-top:1px solid var(--rule);font-size:11px;color:var(--ink-2)}
.qe-brand{color:var(--trace);font-weight:600;text-decoration:none;white-space:nowrap}
.qe-brand:hover{text-decoration:underline}
.leaflet-popup-content-wrapper,.leaflet-popup-tip{background:var(--sheet);color:var(--ink)}
.leaflet-popup-content{font:13px/1.4 system-ui,sans-serif}
.leaflet-container .leaflet-control-attribution{background:var(--sheet);color:var(--ink-2);opacity:.85}
.leaflet-control-attribution a{color:var(--trace)}
.leaflet-popup-content a{color:var(--trace)}
""";
}
