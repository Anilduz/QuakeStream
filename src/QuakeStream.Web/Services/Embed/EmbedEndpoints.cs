using Microsoft.Extensions.Options;
using QuakeStream.Core.Hosting;
using QuakeStream.Core.Querying;
using QuakeStream.Web.Localization;

namespace QuakeStream.Web.Services.Embed;

/// <summary>
/// Embeddable widgets (/embed/...) and per-event share images (/og/...). The widgets are the only
/// pages other sites may frame; everything else keeps the default (same-origin) framing rules.
/// </summary>
public static class EmbedEndpoints
{
    public const string CachePolicy = "embed";

    /// <summary>Content-Security-Policy of the widgets: any site may frame them, they load nothing but our own files and map tiles.</summary>
    public const string WidgetCsp =
        "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data: https:; " +
        "connect-src 'self'; font-src 'self'; base-uri 'none'; form-action 'none'; frame-ancestors *";

    public static IServiceCollection AddEmbeds(this IServiceCollection services)
    {
        services.AddSingleton<OgImage>();
        services.AddOutputCache(o => o.AddPolicy(CachePolicy, b => b.Expire(TimeSpan.FromSeconds(60)).SetVaryByQuery("*")));
        return services;
    }

    public static IEndpointRouteBuilder MapEmbedEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/embed/son-depremler", (HttpContext http, QuakeFeed feed, IConfiguration config, IOptions<MapOptions> map) =>
                Widget(EmbedPage.ListKind, http, feed, config, map.Value))
            .CacheOutput(CachePolicy)
            .ExcludeFromDescription();

        app.MapGet("/embed/harita", (HttpContext http, QuakeFeed feed, IConfiguration config, IOptions<MapOptions> map) =>
                Widget(EmbedPage.MapKind, http, feed, config, map.Value))
            .CacheOutput(CachePolicy)
            .ExcludeFromDescription();

        var og = app.MapGet("/og/{provider}/{id}.png", async (string provider, string id, string? lang, QuakeFeed feed, IServiceProvider services, OgImage images, HttpContext http, CancellationToken ct) =>
            {
                var quakeId = QuakeText.IdFromPath(provider, id);
                var quake = feed.Find(quakeId);
                if (quake is null && services.GetService<QuakeQueryService>() is { } query)
                {
                    quake = await query.FindAsync(quakeId, ct);
                }

                if (quake is null)
                {
                    return Results.NotFound();
                }

                var png = await images.GetAsync(quake, lang == L10n.En ? L10n.En : L10n.Tr, ct);
                // Magnitudes are sometimes revised in the first hour; previews fetch the image once anyway.
                http.Response.Headers.CacheControl = "public, max-age=900";
                return Results.File(png, "image/png");
            })
            .ExcludeFromDescription();

        // The public API's per-client limit (standalone mode only, where it is registered) also guards the image renderer.
        if (app.ServiceProvider.GetService<QuakeQueryService>() is not null)
        {
            og.RequireRateLimiting(QuakeEndpoints.PublicPolicy);
        }

        return app;
    }

    private static IResult Widget(string kind, HttpContext http, QuakeFeed feed, IConfiguration config, MapOptions map)
    {
        var p = EmbedParams.Parse(http.Request.Query);
        var quakes = p.ToQuery(p.Count).Apply(feed.Snapshot());
        var html = EmbedPage.Render(kind, p, quakes, QuakeEndpoints.BaseUrl(http, config), map);

        var headers = http.Response.Headers;
        headers.ContentSecurityPolicy = WidgetCsp;
        headers.CacheControl = "public, max-age=60";
        headers.XContentTypeOptions = "nosniff";
        http.Response.OnStarting(static state =>
        {
            // frame-ancestors decides; a stray X-Frame-Options (SAMEORIGIN) would block the widget in older browsers.
            ((HttpResponse)state).Headers.Remove("X-Frame-Options");
            return Task.CompletedTask;
        }, http.Response);
        return Results.Content(html, "text/html; charset=utf-8");
    }
}
