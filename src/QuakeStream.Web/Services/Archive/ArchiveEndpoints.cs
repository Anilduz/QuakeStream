using System.Globalization;
using System.Text;
using System.Xml;
using QuakeStream.Core.Hosting;
using QuakeStream.Core.Querying;
using QuakeStream.Web.Localization;

namespace QuakeStream.Web.Services.Archive;

/// <summary>Services, redirects, sitemaps and the IndexNow key file of the earthquake archive.</summary>
public static class ArchiveEndpoints
{
    public static IServiceCollection AddQuakeArchive(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<ArchiveOptions>(configuration.GetSection("Archive"));
        services.AddSingleton<QuakeArchive>();
        services.AddSingleton<IndexNowStore>();
        services.AddSingleton<IndexNowSubmitter>();
        services.AddHostedService(sp => sp.GetRequiredService<IndexNowSubmitter>());
        services.AddSingleton<QuakeArchiver>();
        services.AddHostedService(sp => sp.GetRequiredService<QuakeArchiver>());
        services.AddHttpClient(IndexNowSubmitter.HttpClientName, c => c.Timeout = TimeSpan.FromSeconds(20));
        return services;
    }

    /// <summary>
    /// 301s: an archived event's provider address (<c>/deprem/afad/123</c>, any agency that reported it) and
    /// former slugs (magnitude revised) go to the current slug page. Everything else passes through.
    /// </summary>
    public static IApplicationBuilder UseQuakeArchiveRedirects(this IApplicationBuilder app) => app.Use(async (ctx, next) =>
    {
        if (HttpMethods.IsGet(ctx.Request.Method) || HttpMethods.IsHead(ctx.Request.Method))
        {
            if (await RedirectTargetAsync(ctx) is { } target)
            {
                ctx.Response.StatusCode = StatusCodes.Status301MovedPermanently;
                ctx.Response.Headers.Location = target;
                return;
            }
        }

        await next(ctx);
    });

    private static async Task<string?> RedirectTargetAsync(HttpContext ctx)
    {
        var path = ctx.Request.Path.Value;
        string lang;
        string rest;
        if (path is null)
        {
            return null;
        }
        else if (path.StartsWith(ArchiveSlug.TrPrefix, StringComparison.Ordinal))
        {
            (lang, rest) = (L10n.Tr, path[ArchiveSlug.TrPrefix.Length..]);
        }
        else if (path.StartsWith(ArchiveSlug.EnPrefix, StringComparison.Ordinal))
        {
            (lang, rest) = (L10n.En, path[ArchiveSlug.EnPrefix.Length..]);
        }
        else
        {
            return null;
        }

        var archive = ctx.RequestServices.GetRequiredService<QuakeArchive>();
        if (!archive.IsAvailable)
        {
            return null;
        }

        var parts = rest.TrimEnd('/').Split('/');
        ArchivedQuake? entry = null;
        if (parts.Length == 2 && parts[0].Length > 0 && parts[1].Length > 0)
        {
            entry = await archive.FindByQuakeIdAsync(QuakeText.IdFromPath(Uri.UnescapeDataString(parts[0]), Uri.UnescapeDataString(parts[1])), ctx.RequestAborted);
        }
        else if (parts.Length == 1 && ArchiveSlug.LooksValid(parts[0]))
        {
            entry = await archive.FindBySlugAsync(parts[0], ctx.RequestAborted);
            if (entry?.Slug == parts[0])
            {
                return null;
            }
        }

        return entry?.Path(lang);
    }

    public static IEndpointRouteBuilder MapArchiveEndpoints(this IEndpointRouteBuilder app)
    {
        // Sitemap index: the site's pages, then one file per year of archived earthquakes.
        app.MapGet("/sitemap.xml", async (HttpContext http, IConfiguration config, QuakeArchive archive, CancellationToken ct) =>
            {
                var baseUrl = QuakeEndpoints.BaseUrl(http, config);
                var years = (await archive.MonthsAsync(ct))
                    .GroupBy(m => m.Year)
                    .Select(g => (Year: g.Key, LastModified: g.Max(m => m.LastModified)))
                    .OrderByDescending(y => y.Year);
                return Results.Text(BuildIndex(baseUrl, years), "application/xml", Encoding.UTF8);
            })
            .ExcludeFromDescription();

        app.MapGet("/sitemap-quakes-{year:int}.xml", async (int year, HttpContext http, IConfiguration config, QuakeArchive archive, CancellationToken ct) =>
            {
                var (items, _) = await archive.ListAsync(year: year, pageSize: 50_000, ct: ct);
                return items.Count == 0
                    ? Results.NotFound()
                    : Results.Text(BuildYear(QuakeEndpoints.BaseUrl(http, config), items), "application/xml", Encoding.UTF8);
            })
            .ExcludeFromDescription();

        // IndexNow ownership proof: the key file, at the site root.
        app.MapGet("/{key}.txt", async (string key, IndexNowStore store, CancellationToken ct) =>
                IndexNowStore.IsValidKey(key) && (await store.GetAsync(ct)).Key == key
                    ? Results.Text(key, "text/plain", Encoding.UTF8)
                    : Results.NotFound())
            .ExcludeFromDescription();

        return app;
    }

    private const string Ns = "http://www.sitemaps.org/schemas/sitemap/0.9";
    private const string Xhtml = "http://www.w3.org/1999/xhtml";

    private static string Date(DateTimeOffset d) => d.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string BuildIndex(string baseUrl, IEnumerable<(int Year, DateTimeOffset LastModified)> years) => Write(w =>
    {
        w.WriteStartElement("sitemapindex", Ns);
        w.WriteStartElement("sitemap", Ns);
        w.WriteElementString("loc", Ns, baseUrl + "/sitemap-pages.xml");
        w.WriteEndElement();
        foreach (var (year, modified) in years)
        {
            w.WriteStartElement("sitemap", Ns);
            w.WriteElementString("loc", Ns, string.Create(CultureInfo.InvariantCulture, $"{baseUrl}/sitemap-quakes-{year}.xml"));
            w.WriteElementString("lastmod", Ns, Date(modified));
            w.WriteEndElement();
        }

        w.WriteEndElement();
    });

    private static string BuildYear(string baseUrl, IReadOnlyList<ArchivedQuake> items) => Write(w =>
    {
        w.WriteStartElement("urlset", Ns);
        w.WriteAttributeString("xmlns", "xhtml", null, Xhtml);
        void Url(string loc, string tr, string en, DateTimeOffset modified)
        {
            w.WriteStartElement("url", Ns);
            w.WriteElementString("loc", Ns, baseUrl + loc);
            w.WriteElementString("lastmod", Ns, Date(modified));
            foreach (var (hreflang, href) in new[] { ("tr", tr), ("en", en), ("x-default", tr) })
            {
                w.WriteStartElement("xhtml", "link", Xhtml);
                w.WriteAttributeString("rel", "alternate");
                w.WriteAttributeString("hreflang", hreflang);
                w.WriteAttributeString("href", baseUrl + href);
                w.WriteEndElement();
            }

            w.WriteEndElement();
        }

        foreach (var e in items)
        {
            var (tr, en) = (e.Path(L10n.Tr), e.Path(L10n.En));
            Url(tr, tr, en, e.UpdatedAt);
            Url(en, tr, en, e.UpdatedAt);
        }

        // The year and month listings of the archive.
        var year = items[0].Year;
        var latest = items.Max(e => e.UpdatedAt);
        Url(ArchiveSlug.YearPath(year, L10n.Tr), ArchiveSlug.YearPath(year, L10n.Tr), ArchiveSlug.YearPath(year, L10n.En), latest);
        Url(ArchiveSlug.YearPath(year, L10n.En), ArchiveSlug.YearPath(year, L10n.Tr), ArchiveSlug.YearPath(year, L10n.En), latest);
        foreach (var month in items.GroupBy(e => e.Month))
        {
            var (tr, en) = (ArchiveSlug.MonthPath(year, month.Key, L10n.Tr), ArchiveSlug.MonthPath(year, month.Key, L10n.En));
            var modified = month.Max(e => e.UpdatedAt);
            Url(tr, tr, en, modified);
            Url(en, tr, en, modified);
        }

        w.WriteEndElement();
    });

    private static string Write(Action<XmlWriter> body)
    {
        var sb = new StringBuilder();
        using (var w = XmlWriter.Create(sb, new XmlWriterSettings { Indent = true }))
        {
            w.WriteStartDocument();
            body(w);
            w.WriteEndDocument();
        }

        return sb.ToString().Replace("encoding=\"utf-16\"", "encoding=\"utf-8\"");
    }
}
