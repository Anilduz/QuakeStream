using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Threading.Channels;
using QuakeStream.Core;
using QuakeStream.Core.Querying;
using QuakeStream.Web.Localization;

namespace QuakeStream.Web.Services.Push;

/// <summary>
/// Sends a push message to every matching subscriber when a new earthquake arrives. Runs in the
/// background so the feed never waits for push services.
/// </summary>
public sealed partial class PushDispatcher(
    QuakeFeed feed,
    PushStore store,
    IHttpClientFactory http,
    IConfiguration config,
    TimeProvider time,
    ILogger<PushDispatcher> logger) : BackgroundService
{
    /// <summary>Older events (backlog after a restart, late reports) are not announced.</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(20);

    private readonly Channel<Earthquake> _queue = Channel.CreateBounded<Earthquake>(new BoundedChannelOptions(500) { FullMode = BoundedChannelFullMode.DropOldest });
    private readonly List<Earthquake> _announced = [];
    private readonly ConcurrentDictionary<string, DateTimeOffset> _tests = new(StringComparer.Ordinal);

    public const string HttpClientName = "push";

    // Turkish letters as-is: the payload is encrypted, not embedded in HTML, and stays smaller.
    private static readonly JsonSerializerOptions PayloadJson = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        feed.Received += OnReceived;
        try
        {
            await foreach (var quake in _queue.Reader.ReadAllAsync(stoppingToken))
            {
                try
                {
                    await AnnounceAsync(quake, stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    LogAnnounceFailed(ex, quake.Id);
                }
            }
        }
        finally
        {
            feed.Received -= OnReceived;
        }
    }

    private void OnReceived(Earthquake quake, bool isRevision)
    {
        if (!isRevision)
        {
            _queue.Writer.TryWrite(quake);
        }
    }

    /// <summary>Sends <paramref name="quake"/> to its subscribers; returns how many were sent.</summary>
    public async Task<int> AnnounceAsync(Earthquake quake, CancellationToken ct = default)
    {
        var now = time.GetUtcNow();
        if (!store.Settings.Enabled || store.Keys is null || now - quake.OccurredAt > MaxAge)
        {
            return 0;
        }

        // A second report of the same event only reaches those whose threshold the first one missed.
        var announcedAt = AlreadyAnnounced(quake, now);
        var subscribers = (await store.ForMagnitudeAsync(quake.Magnitude, ct))
            .Where(s => Wants(s, quake) && (announcedAt is not { } m || s.MinMagnitude > m))
            .ToList();
        var sent = 0;
        await Parallel.ForEachAsync(subscribers, new ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = ct }, async (s, token) =>
        {
            if (await SendAsync(s, Message(quake, s.Lang), quake.Magnitude >= 5 ? "high" : "normal", token))
            {
                Interlocked.Increment(ref sent);
            }
        });

        if (subscribers.Count > 0)
        {
            LogAnnounced(quake.Id, sent, subscribers.Count);
        }

        return sent;
    }

    public static bool Wants(PushSubscription s, Earthquake q)
    {
        var inTurkey = q.Country is null or "TR";
        return q.Magnitude >= s.MinMagnitude && s.Region switch
        {
            PushRegion.World => true,
            PushRegion.Turkey => inTurkey,
            PushRegion.Province => inTurkey && QuakeText.Fold(QuakeText.ProvinceOf(q)) == QuakeText.Fold(s.Province),
            _ => false,
        };
    }

    /// <summary>
    /// AFAD, Kandilli and USGS often report the same event minutes apart, with slightly different
    /// magnitudes. Returns the largest magnitude already announced for this event (same id, or
    /// within 2 minutes and 100 km), or null for a new event.
    /// </summary>
    private double? AlreadyAnnounced(Earthquake q, DateTimeOffset now)
    {
        lock (_announced)
        {
            _announced.RemoveAll(a => now - a.OccurredAt > MaxAge * 2);
            var same = _announced.Where(a => a.Id == q.Id
                || (Math.Abs((a.OccurredAt - q.OccurredAt).TotalMinutes) <= 2 && Geo.DistanceKm(a, q) <= 100)).ToList();
            _announced.Add(q);
            return same.Count == 0 ? null : same.Max(a => a.Magnitude);
        }
    }

    /// <summary>A sample message to one subscriber, at most once a minute.</summary>
    public async Task<bool> SendTestAsync(PushSubscription s, CancellationToken ct = default)
    {
        var now = time.GetUtcNow();
        if (_tests.TryGetValue(s.Endpoint, out var last) && now - last < TimeSpan.FromMinutes(1))
        {
            return false;
        }

        _tests[s.Endpoint] = now;
        var en = s.Lang == L10n.En;
        var message = new PushMessage(
            en ? "QuakeStream test notification" : "QuakeStream deneme bildirimi",
            en ? "Notifications work. You will be notified of earthquakes that match your settings." : "Bildirimler çalışıyor. Ayarlarınıza uyan depremlerde haber vereceğiz.",
            en ? "/en/notifications" : "/bildirimler",
            "qs-test");
        return await SendAsync(s, message, "normal", ct);
    }

    public sealed record PushMessage(string Title, string Body, string Url, string Tag);

    public static PushMessage Message(Earthquake q, string lang)
    {
        var mag = q.Magnitude.ToString("0.0", CultureInfo.InvariantCulture);
        var t = L10n.LocalTime(q.OccurredAt, lang);
        var c = L10n.Culture(lang);
        var depth = q.DepthKm.ToString("0.#", CultureInfo.InvariantCulture);
        return lang == L10n.En
            ? new PushMessage($"M{mag} earthquake · {L10n.Place(q, lang)}", $"{t.ToString("d MMM HH:mm", c)} UTC · depth {depth} km · {q.Provider}", L10n.QuakePath(q, lang), q.Id)
            : new PushMessage($"M{mag} deprem · {L10n.Place(q, lang)}", $"{t.ToString("d MMMM HH:mm", c)} TSİ · derinlik {depth} km · {q.Provider}", L10n.QuakePath(q, lang), q.Id);
    }

    private async Task<bool> SendAsync(PushSubscription s, PushMessage message, string urgency, CancellationToken ct)
    {
        var keys = store.Keys!;
        try
        {
            var endpoint = new Uri(s.Endpoint);
            var payload = JsonSerializer.SerializeToUtf8Bytes(new { title = message.Title, body = message.Body, url = message.Url, tag = message.Tag }, PayloadJson);
            using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
            {
                Content = new ByteArrayContent(WebPushCrypto.Encrypt(payload, s.P256dh, s.Auth)),
            };
            request.Content.Headers.ContentType = new("application/octet-stream");
            request.Content.Headers.ContentEncoding.Add("aes128gcm");
            request.Headers.TryAddWithoutValidation("TTL", "3600");
            request.Headers.TryAddWithoutValidation("Urgency", urgency);
            request.Headers.TryAddWithoutValidation("Authorization",
                WebPushCrypto.VapidAuthorization(keys, endpoint.GetLeftPart(UriPartial.Authority), Subject, time.GetUtcNow()));

            using var response = await http.CreateClient(HttpClientName).SendAsync(request, ct);
            if (response.IsSuccessStatusCode)
            {
                store.Record(true);
                await store.DeliveredAsync(s.Endpoint, ct);
                return true;
            }

            store.Record(false, $"{(int)response.StatusCode} {endpoint.Host}");
            if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
            {
                // The person unsubscribed in the browser or the subscription expired.
                await store.DeleteAsync(s.Endpoint, ct);
            }
            else
            {
                await store.FailedAsync(s.Endpoint, ct);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ArgumentException or FormatException)
        {
            store.Record(false, ex.GetType().Name);
            await store.FailedAsync(s.Endpoint, ct);
        }

        return false;
    }

    private string Subject =>
        config["Push:Subject"] ?? (config["Site:BaseUrl"] is { Length: > 0 } site ? site.TrimEnd('/') : "https://localhost");

    [LoggerMessage(Level = LogLevel.Information, Message = "Push: {QuakeId} sent to {Sent} of {Total} subscribers")]
    private partial void LogAnnounced(string quakeId, int sent, int total);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Push: announcing {QuakeId} failed")]
    private partial void LogAnnounceFailed(Exception ex, string quakeId);
}
