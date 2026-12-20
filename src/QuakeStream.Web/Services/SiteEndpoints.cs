using System.Globalization;
using System.Text;
using System.Xml;
using QuakeStream.Core.Hosting;
using QuakeStream.Core.Querying;

namespace QuakeStream.Web.Services;

/// <summary>robots.txt and sitemap.xml, with absolute links built from <c>Site:BaseUrl</c>.</summary>
public static class SiteEndpoints
{
    public static IEndpointRouteBuilder MapSiteEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/robots.txt", (HttpContext http, IConfiguration config) =>
            Results.Text($"User-agent: *\nAllow: /\nDisallow: /api/\nDisallow: /healthz\n\nSitemap: {QuakeEndpoints.BaseUrl(http, config)}/sitemap.xml\n", "text/plain", Encoding.UTF8))
            .ExcludeFromDescription();

        app.MapGet("/sitemap.xml", async (HttpContext http, IConfiguration config, IServiceProvider services, QuakeFeed feed, CancellationToken ct) =>
        {
            // Pages for notable events only (M3+, last 30 days); smaller ones are reachable from the map.
            var query = new QuakeQuery { MinMagnitude = 3.0, From = DateTimeOffset.UtcNow.AddDays(-30), Limit = QuakeQuery.MaxLimit };
            var quakes = services.GetService<QuakeQueryService>() is { } service
                ? await service.QueryAsync(query, ct)
                : query.Apply(feed.Snapshot());
            return Results.Text(BuildSitemap(QuakeEndpoints.BaseUrl(http, config), quakes), "application/xml", Encoding.UTF8);
        }).ExcludeFromDescription();

        return app;
    }

    private static string BuildSitemap(string baseUrl, IReadOnlyList<QuakeStream.Core.Earthquake> quakes)
    {
        const string ns = "http://www.sitemaps.org/schemas/sitemap/0.9";
        var sb = new StringBuilder();
        using (var w = XmlWriter.Create(sb, new XmlWriterSettings { Indent = true }))
        {
            w.WriteStartDocument();
            w.WriteStartElement("urlset", ns);
            void Url(string loc, DateTimeOffset? modified, string freq)
            {
                w.WriteStartElement("url", ns);
                w.WriteElementString("loc", ns, loc);
                if (modified is { } m)
                {
                    w.WriteElementString("lastmod", ns, m.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                }

                w.WriteElementString("changefreq", ns, freq);
                w.WriteEndElement();
            }

            Url(baseUrl + "/", quakes.Count > 0 ? quakes[0].OccurredAt : null, "always");
            foreach (var q in quakes)
            {
                Url(baseUrl + QuakeText.PathFor(q), q.OccurredAt, "weekly");
            }

            Url(baseUrl + "/aydinlatma-metni", null, "yearly");
            w.WriteEndElement();
            w.WriteEndDocument();
        }

        return sb.ToString().Replace("encoding=\"utf-16\"", "encoding=\"utf-8\"");
    }
}
