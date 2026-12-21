using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Threading.RateLimiting;
using System.Xml;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using QuakeStream.Core.Ingestion;
using QuakeStream.Core.Querying;

namespace QuakeStream.Core.Hosting;

/// <summary>Public, read-only HTTP surface: REST, GeoJSON, RSS and a health endpoint.</summary>
public static class QuakeEndpoints
{
    public const string PublicPolicy = "public-api";

    /// <summary>CORS (any origin, GET only), per-client rate limit and a short output cache.</summary>
    public static IServiceCollection AddQuakePublicApi(this IServiceCollection services)
    {
        services.AddCors(o => o.AddPolicy(PublicPolicy, p => p.AllowAnyOrigin().WithMethods("GET").AllowAnyHeader()));
        services.AddOutputCache(o => o.AddPolicy(PublicPolicy, p => p.Expire(TimeSpan.FromSeconds(20)).SetVaryByQuery("*")));
        services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            // Tell clients when to come back (seconds until the current window ends).
            o.OnRejected = (context, _) =>
            {
                var seconds = context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retry) ? Math.Max(1, (int)Math.Ceiling(retry.TotalSeconds)) : 60;
                context.HttpContext.Response.Headers.RetryAfter = seconds.ToString(CultureInfo.InvariantCulture);
                return ValueTask.CompletedTask;
            };
            // The client address is only used as an in-memory counter key for one window; it is never stored.
            // Limits come from PublicApi:PermitLimit (default 120) per PublicApi:WindowSeconds (default 60).
            o.AddPolicy(PublicPolicy, context =>
            {
                var config = context.RequestServices.GetService<IConfiguration>();
                var permits = Math.Max(1, config?.GetValue("PublicApi:PermitLimit", 120) ?? 120);
                var window = Math.Clamp(config?.GetValue("PublicApi:WindowSeconds", 60) ?? 60, 1, 3600);
                return RateLimitPartition.GetFixedWindowLimiter(
                    context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                    _ => new FixedWindowRateLimiterOptions { PermitLimit = permits, Window = TimeSpan.FromSeconds(window), QueueLimit = 0 });
            });
        });
        return services;
    }

    public static WebApplication UseQuakePublicApi(this WebApplication app)
    {
        app.UseCors();
        app.UseRateLimiter();
        app.UseOutputCache();
        return app;
    }

    public static IEndpointRouteBuilder MapQuakeApi(this IEndpointRouteBuilder app)
    {
        var quakes = app.MapGroup("/api/quakes")
            .WithTags("Earthquakes")
            .RequireCors(PublicPolicy)
            .RequireRateLimiting(PublicPolicy)
            .CacheOutput(PublicPolicy);

        quakes.MapGet("/", async (QuakeQueryService service, [AsParameters] QuakeFilter filter, CancellationToken ct) =>
                await service.QueryAsync(filter.ToQuery(), ct))
            .WithName("GetRecentQuakes")
            .WithSummary("Earthquakes matching the filter, newest first.")
            .WithDescription("Filters: limit (1-2000), minMagnitude, maxMagnitude, from, to (ISO 8601), hours (last N hours), country (ISO 3166-1 alpha-2), province, minDepth, maxDepth.");

        quakes.MapGet("/{id}", async (QuakeQueryService service, string id, CancellationToken ct) =>
                await service.FindAsync(id, ct) is { } quake ? Results.Ok(quake) : Results.NotFound())
            .WithName("GetQuake")
            .WithSummary("A single event by id, e.g. afad:654321.");

        quakes.MapGet("/stats", async (QuakeQueryService service, TimeProvider time, EarthquakeStore store, CancellationToken ct) =>
            {
                var last24h = await service.QueryAsync(new QuakeQuery { From = time.GetUtcNow().AddHours(-24), Limit = QuakeQuery.MaxLimit }, ct);
                return new
                {
                    Total = store.Count,
                    Last24Hours = last24h.Count,
                    Strongest24Hours = last24h.MaxBy(q => q.Magnitude),
                    BySeverity = last24h.GroupBy(q => q.Severity).ToDictionary(g => g.Key.ToString(), g => g.Count()),
                };
            })
            .WithName("GetStats")
            .WithSummary("Counts and the strongest event of the last 24 hours.");

        app.MapGet("/api/quakes.geojson", async (QuakeQueryService service, [AsParameters] QuakeFilter filter, CancellationToken ct) =>
                Results.Text(ToGeoJson(await service.QueryAsync(filter.ToQuery(), ct)), "application/geo+json", Encoding.UTF8))
            .WithTags("Earthquakes")
            .WithName("GetQuakesGeoJson")
            .WithSummary("Same filters as /api/quakes, as a GeoJSON FeatureCollection.")
            .RequireCors(PublicPolicy)
            .RequireRateLimiting(PublicPolicy)
            .CacheOutput(PublicPolicy);

        app.MapGet("/feed.xml", async (HttpContext http, QuakeQueryService service, IConfiguration config, double? minMagnitude, string? country, string? lang, CancellationToken ct) =>
            {
                var items = await service.QueryAsync(new QuakeQuery { MinMagnitude = minMagnitude ?? 3.0, Country = country, Limit = 50 }, ct);
                return Results.Text(ToRss(items, BaseUrl(http, config), minMagnitude ?? 3.0, lang == "en" ? "en" : "tr"), "application/rss+xml", Encoding.UTF8);
            })
            .WithTags("Feeds")
            .WithName("GetRssFeed")
            .WithSummary("RSS 2.0 feed of the latest 50 events. minMagnitude (default 3.0), country (ISO code), lang (tr or en).")
            .RequireCors(PublicPolicy)
            .RequireRateLimiting(PublicPolicy)
            .CacheOutput(PublicPolicy);

        // Public health endpoint: status per check and poll freshness, never exception details.
        app.MapHealthChecks("/healthz", new HealthCheckOptions
        {
            ResultStatusCodes =
            {
                [HealthStatus.Healthy] = StatusCodes.Status200OK,
                [HealthStatus.Degraded] = StatusCodes.Status200OK,
                [HealthStatus.Unhealthy] = StatusCodes.Status503ServiceUnavailable,
            },
            ResponseWriter = WriteHealthAsync,
        }).DisableHttpMetrics();

        return app;
    }

    /// <summary>Absolute site address for links in feeds and share pages. <c>Site:BaseUrl</c> wins over the request.</summary>
    public static string BaseUrl(HttpContext http, IConfiguration config)
    {
        var configured = config["Site:BaseUrl"];
        return !string.IsNullOrWhiteSpace(configured)
            ? configured.TrimEnd('/')
            : $"{http.Request.Scheme}://{http.Request.Host}{http.Request.PathBase}".TrimEnd('/');
    }

    private static Task WriteHealthAsync(HttpContext context, HealthReport report)
    {
        context.Response.ContentType = "application/json; charset=utf-8";
        context.Response.Headers.CacheControl = "no-store";
        var status = context.RequestServices.GetService<IngestionStatus>();
        var body = new
        {
            status = report.Status.ToString(),
            checks = report.Entries.ToDictionary(e => e.Key, e => new { status = e.Value.Status.ToString(), description = e.Value.Description }),
            ingestion = status is null ? null : new
            {
                lastSuccess = status.LastSuccess,
                lastAttempt = status.LastAttempt,
                provider = status.LastProvider,
                consecutiveFailures = status.ConsecutiveFailures,
                lastError = status.LastError,
                restoredFromStorage = status.RestoredFromStorage,
            },
            quakesInMemory = context.RequestServices.GetService<EarthquakeStore>()?.Count,
        };
        return context.Response.WriteAsync(JsonSerializer.Serialize(body, JsonSerializerOptions.Web));
    }

    internal static string ToGeoJson(IReadOnlyList<Earthquake> quakes)
    {
        var features = quakes.Select(q => new
        {
            type = "Feature",
            id = q.Id,
            geometry = new { type = "Point", coordinates = new[] { q.Longitude, q.Latitude, -q.DepthKm } },
            properties = new
            {
                q.Id, q.Provider, q.OccurredAt, q.Magnitude, q.MagnitudeType, q.DepthKm, q.Location,
                Province = QuakeText.ProvinceOf(q), q.District, q.Country, Severity = q.Severity.ToString(), Url = QuakeText.PathFor(q),
            },
        });
        return JsonSerializer.Serialize(new { type = "FeatureCollection", features }, JsonSerializerOptions.Web);
    }

    internal static string ToRss(IReadOnlyList<Earthquake> quakes, string baseUrl, double minMagnitude, string lang = "tr")
    {
        var en = lang == "en";
        string Link(Earthquake q) => baseUrl + (en ? "/en/earthquake" + QuakeText.PathFor(q)["/deprem".Length..] : QuakeText.PathFor(q));
        string Place(Earthquake q) => q.Country is { } c && c != "TR" && !q.Location.Contains(Countries.Name(c, "en"), StringComparison.OrdinalIgnoreCase)
            ? $"{q.Location} · {Countries.Name(c, lang)}" : q.Location;
        string Describe(Earthquake q) => en
            ? string.Create(CultureInfo.InvariantCulture, $"Magnitude {q.Magnitude:0.0} ({q.MagnitudeType}) earthquake at {q.OccurredAt.UtcDateTime:yyyy-MM-dd HH:mm:ss} UTC, {Place(q)}, depth {q.DepthKm:0.#} km. Source: {q.Provider}.")
            : QuakeText.Describe(q);
        var sb = new StringBuilder();
        using (var w = XmlWriter.Create(sb, new XmlWriterSettings { Indent = true, Encoding = Encoding.UTF8 }))
        {
            w.WriteStartDocument();
            w.WriteStartElement("rss");
            w.WriteAttributeString("version", "2.0");
            w.WriteAttributeString("xmlns", "atom", null, "http://www.w3.org/2005/Atom");
            w.WriteAttributeString("xmlns", "georss", null, "http://www.georss.org/georss");
            w.WriteStartElement("channel");
            w.WriteElementString("title", string.Create(CultureInfo.InvariantCulture, $"{(en ? "QuakeStream" : "Depremler")} · M{minMagnitude:0.0}+ {(en ? "earthquakes" : "depremler")}"));
            w.WriteElementString("link", baseUrl + (en ? "/en" : "/"));
            w.WriteElementString("description", en
                ? "Latest earthquakes in Türkiye and around the world (AFAD, Kandilli, USGS). For information only."
                : "Türkiye ve dünyadaki son depremler (AFAD, Kandilli, USGS). Bilgilendirme amaçlıdır.");
            w.WriteElementString("language", lang);
            w.WriteElementString("ttl", "5");
            if (quakes.Count > 0)
            {
                w.WriteElementString("lastBuildDate", quakes[0].OccurredAt.ToString("R", CultureInfo.InvariantCulture));
            }

            w.WriteStartElement("atom", "link", "http://www.w3.org/2005/Atom");
            w.WriteAttributeString("href", string.Create(CultureInfo.InvariantCulture, $"{baseUrl}/feed.xml?minMagnitude={minMagnitude}{(en ? "&lang=en" : "")}"));
            w.WriteAttributeString("rel", "self");
            w.WriteAttributeString("type", "application/rss+xml");
            w.WriteEndElement();

            foreach (var q in quakes)
            {
                w.WriteStartElement("item");
                w.WriteElementString("title", string.Create(CultureInfo.InvariantCulture, $"M{q.Magnitude:0.0} · {Place(q)}"));
                w.WriteElementString("link", Link(q));
                w.WriteStartElement("guid");
                w.WriteAttributeString("isPermaLink", "false");
                w.WriteString(q.Id);
                w.WriteEndElement();
                w.WriteElementString("pubDate", q.OccurredAt.ToString("R", CultureInfo.InvariantCulture));
                w.WriteElementString("description", Describe(q));
                w.WriteElementString("georss", "point", "http://www.georss.org/georss",
                    string.Create(CultureInfo.InvariantCulture, $"{q.Latitude} {q.Longitude}"));
                w.WriteEndElement();
            }

            w.WriteEndElement();
            w.WriteEndElement();
            w.WriteEndDocument();
        }

        // StringBuilder output declares utf-16; the response is UTF-8.
        return sb.ToString().Replace("encoding=\"utf-16\"", "encoding=\"utf-8\"");
    }
}

/// <summary>Query string filter shared by /api/quakes and /api/quakes.geojson.</summary>
public sealed record QuakeFilter(
    int? Limit,
    double? MinMagnitude,
    double? MaxMagnitude,
    DateTimeOffset? From,
    DateTimeOffset? To,
    int? Hours,
    string? Province,
    string? Country,
    double? MinDepth,
    double? MaxDepth)
{
    public QuakeQuery ToQuery() => new()
    {
        Limit = Math.Clamp(Limit ?? 200, 1, QuakeQuery.MaxLimit),
        MinMagnitude = MinMagnitude ?? 0,
        MaxMagnitude = MaxMagnitude,
        From = From ?? (Hours is > 0 and <= 24 * 366 ? DateTimeOffset.UtcNow.AddHours(-Hours.Value) : null),
        To = To,
        Province = Province,
        Country = Country,
        MinDepthKm = MinDepth,
        MaxDepthKm = MaxDepth,
    };
}
