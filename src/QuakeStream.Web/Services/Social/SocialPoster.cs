using System.Globalization;
using System.Net.Http.Json;
using System.Threading.Channels;
using QuakeStream.Core;
using QuakeStream.Core.Querying;
using QuakeStream.Web.Localization;

namespace QuakeStream.Web.Services.Social;

/// <summary>Posts notable new earthquakes to a Telegram channel and an X account.</summary>
public sealed partial class SocialPoster(
    QuakeFeed feed,
    SocialStore store,
    SiteAddress site,
    IHttpClientFactory http,
    TimeProvider time,
    ILogger<SocialPoster> logger) : BackgroundService
{
    public const string HttpClientName = "social";
    public static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(20);

    private readonly Channel<Earthquake> _queue = Channel.CreateBounded<Earthquake>(new BoundedChannelOptions(200) { FullMode = BoundedChannelFullMode.DropOldest });
    private readonly EventDeduplicator _seen = new(MaxAge * 2);
    private readonly Queue<DateTimeOffset> _recent = new();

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
                    LogFailed(ex, quake.Id);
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

    /// <summary>Posts the event if it is new, notable and within the hourly limit. Returns the channels posted to.</summary>
    public async Task<int> AnnounceAsync(Earthquake quake, CancellationToken ct = default)
    {
        var s = store.Current;
        var now = time.GetUtcNow();
        if ((!s.TelegramReady && !s.XReady) || now - quake.OccurredAt > MaxAge)
        {
            return 0;
        }

        var inTurkey = quake.Country is null or "TR";
        var threshold = inTurkey ? s.MinMagnitudeTurkey : s.MinMagnitudeWorld;
        // Announce each event once, even when a second agency reports it larger.
        var previous = _seen.Seen(quake, now);
        if (quake.Magnitude < threshold || previous is { } p && p >= threshold)
        {
            return 0;
        }

        lock (_recent)
        {
            while (_recent.Count > 0 && now - _recent.Peek() > TimeSpan.FromHours(1))
            {
                _recent.Dequeue();
            }

            // An aftershock sequence must not flood the channels; the largest events still get through.
            if (_recent.Count >= s.MaxPostsPerHour && quake.Magnitude < threshold + 1.5)
            {
                return 0;
            }

            _recent.Enqueue(now);
        }

        var text = Text(quake, site.Current);
        var posted = 0;
        if (s.TelegramReady && await PostTelegramAsync(s, text, ct))
        {
            posted++;
        }

        if (s.XReady && await PostXAsync(s, text, ct))
        {
            posted++;
        }

        return posted;
    }

    /// <summary>Post text: magnitude and place, time, depth and source, link, hashtags. Fits X's 280 characters.</summary>
    public static string Text(Earthquake q, string? baseUrl)
    {
        var mag = q.Magnitude.ToString("0.0", CultureInfo.InvariantCulture);
        var t = QuakeText.ToTurkeyTime(q.OccurredAt);
        var place = L10n.Place(q, L10n.Tr);
        if (place.Length > 90)
        {
            place = place[..89] + "…";
        }

        var lines = new List<string>
        {
            $"M{mag} deprem: {place}",
            $"{t.ToString("d MMMM yyyy HH:mm", L10n.TrCulture)} TSİ · derinlik {q.DepthKm.ToString("0.#", CultureInfo.InvariantCulture)} km · kaynak {q.Provider}",
        };
        if (!string.IsNullOrEmpty(baseUrl))
        {
            lines.Add(baseUrl + L10n.QuakePath(q, L10n.Tr));
        }

        var tag = q.Country is null or "TR" ? QuakeText.ProvinceOf(q) : Countries.Name(q.Country, L10n.Tr);
        lines.Add("#deprem" + (Hashtag(tag) is { Length: > 1 } h ? " #" + h : ""));
        return string.Join("\n", lines);
    }

    private static string Hashtag(string? value) =>
        value is null ? "" : new string(value.Where(char.IsLetterOrDigit).ToArray());

    public async Task<string?> TestAsync(string channel, CancellationToken ct = default)
    {
        var s = store.Current;
        var text = "QuakeStream bağlantı denemesi. Bu kanalda yeni depremler otomatik paylaşılacak." + (site.Current is { } url ? "\n" + url : "");
        return channel switch
        {
            SocialStore.Telegram when s.TelegramBotToken is not null && s.TelegramChatId is not null =>
                await PostTelegramAsync(s, text, ct) ? null : store.Status(channel).LastError,
            SocialStore.X when s.XApiKey is not null && s.XApiSecret is not null && s.XAccessToken is not null && s.XAccessSecret is not null =>
                await PostXAsync(s, text + "\n" + time.GetUtcNow().ToString("HH:mm:ss", CultureInfo.InvariantCulture), ct) ? null : store.Status(channel).LastError,
            _ => "Önce anahtarları girip kaydedin.",
        };
    }

    private async Task<bool> PostTelegramAsync(SocialSettings s, string text, CancellationToken ct)
    {
        try
        {
            using var response = await http.CreateClient(HttpClientName).PostAsJsonAsync(
                $"https://api.telegram.org/bot{s.TelegramBotToken}/sendMessage",
                new { chat_id = s.TelegramChatId, text, link_preview_options = new { is_disabled = false } }, ct);
            return await Done(SocialStore.Telegram, response, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            // The token is part of Telegram's address, so the exception text is not logged.
            store.Record(SocialStore.Telegram, time.GetUtcNow(), ex.GetType().Name);
            return false;
        }
    }

    private async Task<bool> PostXAsync(SocialSettings s, string text, CancellationToken ct)
    {
        try
        {
            var url = new Uri("https://api.x.com/2/tweets");
            using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(new { text }) };
            request.Headers.TryAddWithoutValidation("Authorization",
                OAuth1.Header(HttpMethod.Post, url, s.XApiKey!, s.XApiSecret!, s.XAccessToken!, s.XAccessSecret!));
            using var response = await http.CreateClient(HttpClientName).SendAsync(request, ct);
            return await Done(SocialStore.X, response, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            store.Record(SocialStore.X, time.GetUtcNow(), ex.GetType().Name);
            return false;
        }
    }

    private async Task<bool> Done(string channel, HttpResponseMessage response, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode)
        {
            store.Record(channel, time.GetUtcNow(), null);
            return true;
        }

        var body = await response.Content.ReadAsStringAsync(ct);
        var error = $"{(int)response.StatusCode}: {(body.Length > 200 ? body[..200] : body)}";
        store.Record(channel, time.GetUtcNow(), error);
        LogRejected(channel, (int)response.StatusCode);
        return false;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Social: posting {QuakeId} failed")]
    private partial void LogFailed(Exception ex, string quakeId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Social: {Channel} rejected the post with {Status}")]
    private partial void LogRejected(string channel, int status);
}
