using System.Globalization;
using System.Text;
using System.Xml;
using QuakeStream.Core.Hosting;
using QuakeStream.Core.Querying;
using QuakeStream.Web.Localization;

namespace QuakeStream.Web.Services;

/// <summary>robots.txt and sitemap.xml, with absolute links built from <c>Site:BaseUrl</c>.</summary>
public static class SiteEndpoints
{
    public static IEndpointRouteBuilder MapSiteEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/robots.txt", (HttpContext http, IConfiguration config) =>
            Results.Text($"User-agent: *\nAllow: /\nDisallow: /api/\nDisallow: /healthz\nDisallow: /cms\n\nSitemap: {QuakeEndpoints.BaseUrl(http, config)}/sitemap.xml\n", "text/plain", Encoding.UTF8))
            .ExcludeFromDescription();

        // /sitemap.xml is the index (Services/Archive/ArchiveEndpoints.cs); this file lists the site's own pages.
        app.MapGet("/sitemap-pages.xml", async (HttpContext http, IConfiguration config, IServiceProvider services, QuakeFeed feed, CancellationToken ct) =>
        {
            // Pages for notable events only (M3+, last 30 days); smaller ones are reachable from the map.
            var query = new QuakeQuery { MinMagnitude = 3.0, From = DateTimeOffset.UtcNow.AddDays(-30), Limit = QuakeQuery.MaxLimit };
            var quakes = services.GetService<QuakeQueryService>() is { } service
                ? await service.QueryAsync(query, ct)
                : query.Apply(feed.Snapshot());
            // Archived events redirect to their permanent page, which the yearly sitemaps list.
            var archived = await services.GetRequiredService<QuakeStream.Web.Services.Archive.QuakeArchive>().AllQuakeIdsAsync(ct);
            return Results.Text(BuildSitemap(QuakeEndpoints.BaseUrl(http, config), quakes, archived), "application/xml", Encoding.UTF8);
            return Results.Text(BuildSitemap(QuakeEndpoints.BaseUrl(http, config), quakes, Places.PlaceSitemap.Entries(feed.Snapshot())), "application/xml", Encoding.UTF8);
        }).ExcludeFromDescription();

        return app;
    }

    private static string BuildSitemap(string baseUrl, IReadOnlyList<QuakeStream.Core.Earthquake> quakes, IReadOnlySet<string>? archived = null)
    private static string BuildSitemap(string baseUrl, IReadOnlyList<QuakeStream.Core.Earthquake> quakes, IReadOnlyList<Places.PlaceSitemap.Entry>? places = null)
    {
        const string ns = "http://www.sitemaps.org/schemas/sitemap/0.9";
        const string xhtml = "http://www.w3.org/1999/xhtml";
        var sb = new StringBuilder();
        using (var w = XmlWriter.Create(sb, new XmlWriterSettings { Indent = true }))
        {
            w.WriteStartDocument();
            w.WriteStartElement("urlset", ns);
            w.WriteAttributeString("xmlns", "xhtml", null, xhtml);

            // Every page exists in Turkish and English; each entry lists both so search engines pair them (hreflang).
            void Pair(string trPath, string enPath, DateTimeOffset? modified, string freq)
            {
                foreach (var loc in new[] { trPath, enPath })
                {
                    w.WriteStartElement("url", ns);
                    w.WriteElementString("loc", ns, baseUrl + loc);
                    if (modified is { } m)
                    {
                        w.WriteElementString("lastmod", ns, m.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                    }

                    w.WriteElementString("changefreq", ns, freq);
                    foreach (var (hreflang, path) in new[] { ("tr", trPath), ("en", enPath), ("x-default", trPath) })
                    {
                        w.WriteStartElement("xhtml", "link", xhtml);
                        w.WriteAttributeString("rel", "alternate");
                        w.WriteAttributeString("hreflang", hreflang);
                        w.WriteAttributeString("href", baseUrl + path);
                        w.WriteEndElement();
                    }

                    w.WriteEndElement();
                }
            }

            Pair("/", "/en", quakes.Count > 0 ? quakes[0].OccurredAt : null, "always");
            foreach (var q in quakes.Where(q => archived?.Contains(q.Id) != true))
            {
                Pair(L10n.QuakePath(q, L10n.Tr), L10n.QuakePath(q, L10n.En), q.OccurredAt, "weekly");
            }

            // Province pages with events in the window; quiet ones are noindex and stay out of the sitemap.
            var active = quakes.Where(q => q.Country is null or "TR").Select(q => Provinces.Find(QuakeText.ProvinceOf(q))).OfType<Provinces.Province>().ToHashSet();
            Pair(Provinces.IndexPath(L10n.Tr), Provinces.IndexPath(L10n.En), null, "daily");
            Pair(WeeklyStats.PagePath(L10n.Tr), WeeklyStats.PagePath(L10n.En), null, "daily");
            foreach (var p in Provinces.All.Where(active.Contains))
            {
                Pair(Provinces.PagePath(p, L10n.Tr), Provinces.PagePath(p, L10n.En), null, "daily");
            }

            // places: "deprem mi oldu?" pages and active districts.
            foreach (var e in places ?? [])
            {
                Pair(e.TrPath, e.EnPath, null, e.ChangeFreq);
            // history: evergreen fault and historic-earthquake pages.
            foreach (var (tr, en) in History.HistoryPages.SitemapPairs())
            {
                Pair(tr, en, null, "monthly");
            }

            Pair(L10n.PrivacyPath(L10n.Tr), L10n.PrivacyPath(L10n.En), null, "yearly");
            Pair("/gomulebilir", "/en/embed", null, "monthly");
            Pair(QuakeStream.Web.Services.Archive.ArchiveSlug.IndexPath(L10n.Tr), QuakeStream.Web.Services.Archive.ArchiveSlug.IndexPath(L10n.En), null, "daily");
            w.WriteEndElement();
            w.WriteEndDocument();
        }

        return sb.ToString().Replace("encoding=\"utf-16\"", "encoding=\"utf-8\"");
    }
}
