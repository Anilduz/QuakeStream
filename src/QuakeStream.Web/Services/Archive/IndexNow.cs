using System.Net.Http.Json;
using System.Security.Cryptography;
using QuakeStream.Core.Storage;
using QuakeStream.Web.Admin;

namespace QuakeStream.Web.Services.Archive;

/// <summary>IndexNow switch and key. The key is public by design: search engines read it back from <c>/{key}.txt</c>.</summary>
public sealed record IndexNowSettings(string Key, bool Enabled = true);

/// <summary>One POST to the IndexNow endpoint, as shown in /cms/indexnow.</summary>
public sealed record IndexNowSubmission(DateTimeOffset At, int Urls, int? StatusCode, string? Error, string FirstUrl);

/// <summary>Settings and recent submissions in the shared <c>settings</c> table; the key is generated once.</summary>
public sealed class IndexNowStore(QuakeDatabase database, ILogger<IndexNowStore> logger)
{
    private const string SettingsKey = "indexnow";
    private const string LogKey = "indexnow.log";
    private const int LogSize = 25;

    private readonly SemaphoreSlim _gate = new(1, 1);
    private IndexNowSettings? _settings;
    private List<IndexNowSubmission>? _log;

    public async Task<IndexNowSettings> GetAsync(CancellationToken ct = default)
    {
        if (_settings is { } s)
        {
            return s;
        }

        await _gate.WaitAsync(ct);
        try
        {
            if (_settings is null)
            {
                IndexNowSettings? loaded = null;
                try
                {
                    loaded = await SettingsTable.LoadAsync<IndexNowSettings>(database, SettingsKey, ct);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(ex, "IndexNow settings could not be read");
                }

                if (loaded is null || !IsValidKey(loaded.Key))
                {
                    loaded = new IndexNowSettings(NewKey(), loaded?.Enabled ?? true);
                    await TrySaveAsync(SettingsKey, loaded, ct);
                }

                _settings = loaded;
            }

            return _settings;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SetEnabledAsync(bool enabled, CancellationToken ct = default)
    {
        var s = await GetAsync(ct) with { Enabled = enabled };
        _settings = s;
        await TrySaveAsync(SettingsKey, s, ct);
    }

    public async Task<IReadOnlyList<IndexNowSubmission>> RecentAsync(CancellationToken ct = default)
    {
        if (_log is null)
        {
            try
            {
                _log = await SettingsTable.LoadAsync<List<IndexNowSubmission>>(database, LogKey, ct) ?? [];
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "IndexNow log could not be read");
                _log = [];
            }
        }

        lock (_log)
        {
            return _log.ToList();
        }
    }

    public async Task RecordAsync(IndexNowSubmission submission, CancellationToken ct = default)
    {
        await RecentAsync(ct);
        List<IndexNowSubmission> copy;
        lock (_log!)
        {
            _log.Insert(0, submission);
            if (_log.Count > LogSize)
            {
                _log.RemoveRange(LogSize, _log.Count - LogSize);
            }

            copy = _log.ToList();
        }

        await TrySaveAsync(LogKey, copy, ct);
    }

    /// <summary>32 lower-case hex characters, within IndexNow's 8–128 [a-zA-Z0-9-] rule.</summary>
    public static string NewKey() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));

    public static bool IsValidKey(string? key) =>
        key is { Length: >= 8 and <= 128 } && key.All(c => char.IsAsciiLetterOrDigit(c) || c == '-');

    private async Task TrySaveAsync<T>(string key, T value, CancellationToken ct)
    {
        try
        {
            await SettingsTable.SaveAsync(database, key, value, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "IndexNow setting {Key} could not be saved", key);
        }
    }
}

/// <summary>
/// Tells IndexNow search engines (Bing, Yandex, Seznam, Naver…) about new or changed archive pages.
/// Addresses are queued and sent together at most once a minute, only in production and only once the
/// site's public address is known. Failures are logged, never thrown.
/// </summary>
public sealed partial class IndexNowSubmitter(
    IndexNowStore store,
    SiteAddress site,
    IHttpClientFactory http,
    IHostEnvironment environment,
    TimeProvider time,
    ILogger<IndexNowSubmitter> logger) : BackgroundService
{
    public const string HttpClientName = "indexnow";
    public static readonly Uri Endpoint = new("https://api.indexnow.org/indexnow");
    public static readonly TimeSpan MinInterval = TimeSpan.FromMinutes(1);

    /// <summary>IndexNow accepts up to 10,000 addresses per request.</summary>
    public const int MaxPerRequest = 10_000;
    private const int MaxPending = 100_000;

    private readonly Lock _gate = new();
    private readonly List<string> _pending = [];
    private readonly HashSet<string> _pendingSet = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _flush = new(1, 1);
    private DateTimeOffset? _lastSent;

    public int Pending
    {
        get { lock (_gate) { return _pending.Count; } }
    }

    /// <summary>Production only; Development and the test host never contact search engines.</summary>
    public bool Active => !environment.IsDevelopment() && !environment.IsEnvironment("Testing");

    /// <summary>Queues site-relative paths (<c>/deprem/…</c>); duplicates are sent once.</summary>
    public void Enqueue(IEnumerable<string> paths)
    {
        lock (_gate)
        {
            foreach (var path in paths)
            {
                if (_pending.Count < MaxPending && _pendingSet.Add(path))
                {
                    _pending.Add(path);
                }
            }
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(MinInterval, time);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            await FlushAsync(stoppingToken);
        }
    }

    /// <summary>Sends what is queued if allowed now. Returns the number of addresses sent (0 when nothing went out).</summary>
    public async Task<int> FlushAsync(CancellationToken ct = default)
    {
        if (!Active || !await _flush.WaitAsync(0, ct))
        {
            return 0;
        }

        try
        {
            var settings = await store.GetAsync(ct);
            if (!settings.Enabled)
            {
                lock (_gate)
                {
                    _pending.Clear();
                    _pendingSet.Clear();
                }

                return 0;
            }

            var baseUrl = site.Current;
            var now = time.GetUtcNow();
            if (baseUrl is null || !Uri.TryCreate(baseUrl, UriKind.Absolute, out var baseUri) || baseUri.IsLoopback
                || _lastSent is { } last && now - last < MinInterval)
            {
                return 0;
            }

            List<string> batch;
            lock (_gate)
            {
                batch = _pending.Take(MaxPerRequest).ToList();
            }

            if (batch.Count == 0)
            {
                return 0;
            }

            _lastSent = now;
            var urls = batch.Select(p => baseUrl + p).ToList();
            int? status = null;
            string? error = null;
            try
            {
                var body = new
                {
                    host = baseUri.Host,
                    key = settings.Key,
                    keyLocation = $"{baseUrl}/{settings.Key}.txt",
                    urlList = urls,
                };
                using var response = await http.CreateClient(HttpClientName).PostAsJsonAsync(Endpoint, body, ct);
                status = (int)response.StatusCode;
                if (!response.IsSuccessStatusCode)
                {
                    LogRejected(status.Value, urls.Count);
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
            {
                error = ex.GetType().Name + ": " + ex.Message;
                LogFailed(ex, urls.Count);
            }

            // Sent (or refused for good): drop them. A network failure keeps them for the next minute.
            if (status is not null && status is not (429 or >= 500))
            {
                lock (_gate)
                {
                    foreach (var p in batch)
                    {
                        _pendingSet.Remove(p);
                    }

                    _pending.RemoveRange(0, batch.Count);
                }
            }

            await store.RecordAsync(new IndexNowSubmission(now, urls.Count, status, error, urls[0]), ct);
            return status is >= 200 and < 300 ? urls.Count : 0;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogFailed(ex, 0);
            return 0;
        }
        finally
        {
            _flush.Release();
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "IndexNow answered {Status} for {Count} addresses")]
    private partial void LogRejected(int status, int count);

    [LoggerMessage(Level = LogLevel.Warning, Message = "IndexNow submission of {Count} addresses failed")]
    private partial void LogFailed(Exception ex, int count);
}
