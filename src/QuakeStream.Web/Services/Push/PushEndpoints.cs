using System.Buffers.Text;
using QuakeStream.Web.Localization;

namespace QuakeStream.Web.Services.Push;

/// <summary>Subscribe, unsubscribe and test endpoints used by the notifications page.</summary>
public static class PushEndpoints
{
    public sealed record KeysDto(string? P256dh, string? Auth);

    public sealed record SubscribeRequest(string? Endpoint, KeysDto? Keys, double MinMagnitude, string? Region, string? Province, string? Lang, bool Consent,
        string[]? Provinces = null);

    public sealed record EndpointRequest(string? Endpoint);

    public static readonly double[] TurkeyThresholds = [3.0, 3.5, 4.0, 4.5, 5.0, 5.5, 6.0];
    public static readonly double[] WorldThresholds = [5.0, 5.5, 6.0, 6.5, 7.0];

    /// <summary>
    /// Browsers' push services. Only these hosts are accepted, so the server never posts to an
    /// address a visitor made up.
    /// </summary>
    public static bool IsPushService(string? endpoint)
    {
        if (endpoint is null || endpoint.Length > PushStore.MaxEndpointLength || !Uri.TryCreate(endpoint, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps || !uri.IsDefaultPort || !string.IsNullOrEmpty(uri.UserInfo))
        {
            return false;
        }

        var host = uri.IdnHost.ToLowerInvariant();
        return host is "fcm.googleapis.com" or "updates.push.services.mozilla.com" or "web.push.apple.com"
            || host.EndsWith(".push.services.mozilla.com", StringComparison.Ordinal)
            || host.EndsWith(".notify.windows.com", StringComparison.Ordinal)
            || host.EndsWith(".push.apple.com", StringComparison.Ordinal);
    }

    public static IEndpointRouteBuilder MapPushEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/push").ExcludeFromDescription();

        group.MapGet("/key", (PushStore store) =>
            store.Keys is { } keys && store.Settings.Enabled
                ? Results.Ok(new { publicKey = keys.PublicKey })
                : Results.StatusCode(StatusCodes.Status503ServiceUnavailable));

        group.MapPost("/subscribe", async (SubscribeRequest body, PushStore store, TimeProvider time, CancellationToken ct) =>
        {
            if (store.Keys is null || !store.Settings.Enabled)
            {
                return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
            }

            if (!body.Consent)
            {
                return Results.BadRequest(new { error = "consent" });
            }

            var region = body.Region;
            // One or more provinces; older pages send a single "province".
            var provinces = region == PushRegion.Province ? AlertFilter.ParseProvinces([.. body.Provinces ?? [], body.Province]) : [];
            var thresholds = region == PushRegion.World ? WorldThresholds : TurkeyThresholds;
            if (!IsPushService(body.Endpoint)
                || !ValidKey(body.Keys?.P256dh, 65) || !ValidKey(body.Keys?.Auth, 16)
                || region is not (PushRegion.Turkey or PushRegion.World or PushRegion.Province)
                || provinces is null || (region == PushRegion.Province && provinces.Count == 0)
                || !thresholds.Contains(body.MinMagnitude))
            {
                return Results.BadRequest(new { error = "invalid" });
            }

            var saved = await store.UpsertAsync(new PushSubscription(
                body.Endpoint!, body.Keys!.P256dh!.TrimEnd('='), body.Keys.Auth!.TrimEnd('='), body.MinMagnitude, region,
                provinces.FirstOrDefault(), body.Lang == L10n.En ? L10n.En : L10n.Tr, time.GetUtcNow(), provinces), ct);
            return saved ? Results.NoContent() : Results.StatusCode(StatusCodes.Status507InsufficientStorage);
        });

        group.MapPost("/unsubscribe", async (EndpointRequest body, PushStore store, CancellationToken ct) =>
        {
            if (body.Endpoint is { Length: > 0 and <= 1024 } endpoint && store.IsAvailable)
            {
                await store.DeleteAsync(endpoint, ct);
            }

            return Results.NoContent();
        });

        // Current settings of this browser's subscription, so the page can show them.
        group.MapPost("/status", async (EndpointRequest body, PushStore store, CancellationToken ct) =>
            body.Endpoint is { Length: > 0 and <= 1024 } endpoint && store.IsAvailable && await store.FindAsync(endpoint, ct) is { } s
                ? Results.Ok(new
                {
                    subscribed = true, minMagnitude = s.MinMagnitude, region = s.Region,
                    province = s.Province is null ? null : Provinces.Find(s.Province)?.Slug,
                    provinces = s.ProvinceList.Select(p => Provinces.Find(p)?.Slug).OfType<string>().ToArray(),
                })
                : Results.Ok(new { subscribed = false }));

        group.MapPost("/test", async (EndpointRequest body, PushStore store, PushDispatcher dispatcher, CancellationToken ct) =>
        {
            if (body.Endpoint is not { Length: > 0 and <= 1024 } endpoint || !store.IsAvailable || await store.FindAsync(endpoint, ct) is not { } s)
            {
                return Results.NotFound();
            }

            return await dispatcher.SendTestAsync(s, ct) ? Results.NoContent() : Results.StatusCode(StatusCodes.Status429TooManyRequests);
        });

        return app;
    }

    private static bool ValidKey(string? value, int bytes)
    {
        if (value is null || value.Length > 200)
        {
            return false;
        }

        try
        {
            return Base64Url.DecodeFromChars(value.TrimEnd('=')).Length == bytes;
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
