using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.Data.Sqlite;
using QuakeStream.Core;
using QuakeStream.Core.Querying;
using QuakeStream.Web.Localization;

namespace QuakeStream.Web.Services.Felt;

/// <summary>Outcome of a submitted report; also the value of <c>?hissettim=</c> after the redirect.</summary>
public static class FeltResult
{
    public const string Ok = "ok";
    public const string Consent = "consent";
    public const string Intensity = "intensity";
    public const string Location = "location";
    public const string Far = "far";
    public const string Closed = "closed";
    public const string Already = "already";
    public const string Rate = "rate";
    public const string Invalid = "invalid";
    public const string Unavailable = "unavailable";

    public static readonly string[] All = [Ok, Consent, Intensity, Location, Far, Closed, Already, Rate, Invalid, Unavailable];
}

/// <summary>
/// "Already reported" flag: a cookie that lists the event ids this browser reported in the last week.
/// It holds no identifier of the visitor and is only sent to this site.
/// </summary>
public static class FeltCookie
{
    public const string Name = "qs-hissettim";
    private const int MaxIds = 30;

    private static string[] Ids(HttpRequest request) =>
        request.Cookies.TryGetValue(Name, out var v) && v is { Length: > 0 and < 4000 }
            ? v.Split('|', StringSplitOptions.RemoveEmptyEntries)
            : [];

    public static bool Has(HttpRequest request, string quakeId) => Ids(request).Contains(Uri.EscapeDataString(quakeId), StringComparer.Ordinal);

    public static void Add(HttpContext http, string quakeId)
    {
        var ids = Ids(http.Request).Append(Uri.EscapeDataString(quakeId)).Distinct(StringComparer.Ordinal).TakeLast(MaxIds);
        http.Response.Cookies.Append(Name, string.Join('|', ids), new CookieOptions
        {
            HttpOnly = true,
            Secure = http.Request.IsHttps,
            SameSite = SameSiteMode.Lax,
            Path = "/",
            MaxAge = FeltRules.AcceptFor,
            IsEssential = true,
        });
    }
}

/// <summary>Per-address limit on reports, kept in memory only; the address is never written anywhere.</summary>
public sealed class FeltLimiter : IDisposable
{
    private readonly PartitionedRateLimiter<string> _limiter;

    public FeltLimiter(IConfiguration config)
    {
        var perHour = config.GetValue("Felt:PerAddressPerHour", 10);
        _limiter = PartitionedRateLimiter.Create<string, string>(key => RateLimitPartition.GetFixedWindowLimiter(key,
            _ => new FixedWindowRateLimiterOptions { PermitLimit = Math.Max(1, perHour), Window = TimeSpan.FromHours(1), QueueLimit = 0 }));
    }

    public bool TryAcquire(HttpContext http)
    {
        using var lease = _limiter.AttemptAcquire(http.Connection.RemoteIpAddress?.ToString() ?? "unknown");
        return lease.IsAcquired;
    }

    public void Dispose() => _limiter.Dispose();
}

/// <summary>Report form target and the aggregated felt map data.</summary>
public static class FeltEndpoints
{
    public static string ApiPath(Earthquake q) => "/api/quakes" + QuakeText.PathFor(q)["/deprem".Length..] + "/felt";

    public static async Task<Earthquake?> FindQuakeAsync(IServiceProvider services, string id, CancellationToken ct)
    {
        if (services.GetRequiredService<QuakeFeed>().Find(id) is { } q)
        {
            return q;
        }

        return services.GetService<QuakeQueryService>() is { } query ? await query.FindAsync(id, ct) : null;
    }

    public static IEndpointRouteBuilder MapFeltEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/quakes/{provider}/{eventId}/felt", async (string provider, string eventId, HttpContext http, FeltStore store, CancellationToken ct) =>
        {
            if (await FindQuakeAsync(http.RequestServices, QuakeText.IdFromPath(provider, eventId), ct) is not { } q)
            {
                return Results.NotFound();
            }

            var s = await store.SummaryAsync(q, ct);
            http.Response.Headers.CacheControl = "public, max-age=60";
            return Results.Ok(new
            {
                quakeId = q.Id,
                total = s.Total,
                minReportsPerCell = FeltRules.MinReportsPerCell,
                cellSizeDegrees = FeltCell.Size,
                farthestKm = s.FarthestKm,
                cells = s.Cells.Select(c => new { lat = c.Lat, lon = c.Lon, count = c.Count, mmi = c.Mmi, distanceKm = c.DistanceKm }),
            });
        }).ExcludeFromDescription();

        app.MapPost("/api/quakes/{provider}/{eventId}/felt", async (string provider, string eventId, HttpContext http, IAntiforgery antiforgery,
            FeltStore store, FeltLimiter limiter, TimeProvider time, ILoggerFactory loggers, CancellationToken ct) =>
        {
            if (!http.Request.HasFormContentType)
            {
                return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
            }

            if (await FindQuakeAsync(http.RequestServices, QuakeText.IdFromPath(provider, eventId), ct) is not { } q)
            {
                return Results.NotFound();
            }

            var form = await http.Request.ReadFormAsync(ct);
            var lang = form["lang"] == L10n.En ? L10n.En : L10n.Tr;
            var result = await SubmitAsync(http, antiforgery, form, q, store, limiter, time.GetUtcNow(), loggers, ct);
            var json = http.Request.Headers.Accept.Any(a => a?.Contains("application/json", StringComparison.OrdinalIgnoreCase) == true);
            if (json)
            {
                return Results.Json(new { result }, statusCode: result switch
                {
                    FeltResult.Ok => StatusCodes.Status200OK,
                    FeltResult.Already => StatusCodes.Status409Conflict,
                    FeltResult.Rate => StatusCodes.Status429TooManyRequests,
                    FeltResult.Unavailable => StatusCodes.Status503ServiceUnavailable,
                    _ => StatusCodes.Status400BadRequest,
                });
            }

            // Without JavaScript: back to the event page, which shows the outcome next to the form.
            return Results.Redirect($"{L10n.QuakePath(q, lang)}?hissettim={result}#hissettim", permanent: false, preserveMethod: false);
        }).ExcludeFromDescription().DisableAntiforgery();

        return app;
    }

    /// <summary>Checks a submitted form and saves the report. Only the cell and the intensity reach the database.</summary>
    public static async Task<string> SubmitAsync(HttpContext http, IAntiforgery antiforgery, IFormCollection form, Earthquake q,
        FeltStore store, FeltLimiter limiter, DateTimeOffset now, ILoggerFactory loggers, CancellationToken ct)
    {
        if (!await antiforgery.IsRequestValidAsync(http))
        {
            return FeltResult.Invalid;
        }

        if (!FeltRules.IsOpen(q, now))
        {
            return FeltResult.Closed;
        }

        if (FeltCookie.Has(http.Request, q.Id))
        {
            return FeltResult.Already;
        }

        if (!string.Equals(form["consent"], "true", StringComparison.OrdinalIgnoreCase) && form["consent"] != "on")
        {
            return FeltResult.Consent;
        }

        if (FeltLevels.Find(form["intensity"]) is not { } level)
        {
            return FeltResult.Intensity;
        }

        FeltCell cell;
        if (double.TryParse(form["lat"], NumberStyles.Float, CultureInfo.InvariantCulture, out var lat)
            && double.TryParse(form["lon"], NumberStyles.Float, CultureInfo.InvariantCulture, out var lon)
            && FeltCell.IsValid(lat, lon))
        {
            // Rounded here as well as in the browser: whatever arrives, only the cell is kept.
            cell = FeltCell.From(lat, lon);
        }
        else if (Provinces.Find(form["province"]) is { } province && ProvinceCentres.Of(province) is { } centre)
        {
            cell = FeltCell.From(centre.Lat, centre.Lon);
        }
        else
        {
            return FeltResult.Location;
        }

        if (cell.DistanceKm(q) > FeltRules.MaxDistanceKm)
        {
            return FeltResult.Far;
        }

        if (!store.IsAvailable)
        {
            return FeltResult.Unavailable;
        }

        if (!limiter.TryAcquire(http))
        {
            return FeltResult.Rate;
        }

        try
        {
            if (!await store.AddAsync(q.Id, cell, level.Mmi, ct))
            {
                return FeltResult.Unavailable;
            }
        }
        catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
        {
            loggers.CreateLogger(typeof(FeltEndpoints)).LogWarning(ex, "Felt report could not be saved");
            return FeltResult.Unavailable;
        }

        FeltCookie.Add(http, q.Id);
        return FeltResult.Ok;
    }
}
