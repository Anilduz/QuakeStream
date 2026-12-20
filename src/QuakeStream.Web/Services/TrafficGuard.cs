using Microsoft.AspNetCore.Components.Server.Circuits;
using Microsoft.AspNetCore.OutputCaching;
using QuakeStream.Core.Storage;
using QuakeStream.Web.Admin;

namespace QuakeStream.Web.Services;

public enum LiteMode { Auto, Always, Never }

public sealed record TrafficState(LiteMode Mode, int MaxLiveVisitors, DateTimeOffset? ChangedAt, string? ChangedBy)
{
    public const int DefaultMaxLiveVisitors = 150;

    public static TrafficState Default { get; } = new(LiteMode.Auto, DefaultMaxLiveVisitors, null, null);
}

/// <summary>
/// Protects the server during traffic spikes (a large earthquake): each interactive visitor holds a live
/// server connection, so above a threshold the map page is served as a light, cacheable static page that
/// refreshes itself from the cached JSON API instead.
/// </summary>
public sealed partial class TrafficGuard(QuakeDatabase database, IConfiguration configuration, ILogger<TrafficGuard> logger)
{
    private const string Key = "traffic";
    private int _liveVisitors;
    private int _peak;
    private TrafficState? _state;
    private bool _wasLite;

    public int LiveVisitors => Volatile.Read(ref _liveVisitors);

    public int PeakVisitors => Volatile.Read(ref _peak);

    public long LitePagesServed => Interlocked.Read(ref _litePages);

    private long _litePages;

    public TrafficState State => _state ?? TrafficState.Default with
    {
        MaxLiveVisitors = configuration.GetValue("Traffic:MaxLiveVisitors", TrafficState.DefaultMaxLiveVisitors),
    };

    public bool MemoryOnly { get; private set; }

    /// <summary>Whether the map page should be served in light mode right now.</summary>
    public bool IsLiteNow
    {
        get
        {
            var s = State;
            var lite = s.Mode switch
            {
                LiteMode.Always => true,
                LiteMode.Never => false,
                _ => LiveVisitors >= s.MaxLiveVisitors,
            };
            if (lite != _wasLite)
            {
                _wasLite = lite;
                LogLiteChanged(lite ? "on" : "off", LiveVisitors);
            }

            return lite;
        }
    }

    /// <summary>Light mode for this request: forced by ?hafif=1 / ?lite=1, or by the current load.</summary>
    public bool IsLite(HttpContext? context)
    {
        var forced = context?.Request.Query is { } q && (q["hafif"] == "1" || q["lite"] == "1");
        var lite = forced || IsLiteNow;
        if (lite && context is not null)
        {
            Interlocked.Increment(ref _litePages);
        }

        return lite;
    }

    public async Task LoadAsync()
    {
        if (_state is not null)
        {
            return;
        }

        try
        {
            _state = await SettingsTable.LoadAsync<TrafficState>(database, Key);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogStorageFailed(ex);
        }

        _state ??= State;
    }

    public async Task SaveAsync(TrafficState state)
    {
        _state = state;
        try
        {
            MemoryOnly = !await SettingsTable.SaveAsync(database, Key, state);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            MemoryOnly = true;
            LogStorageFailed(ex);
        }
    }

    internal void Opened()
    {
        var now = Interlocked.Increment(ref _liveVisitors);
        int peak;
        while (now > (peak = Volatile.Read(ref _peak)) && Interlocked.CompareExchange(ref _peak, now, peak) != peak)
        {
        }
    }

    internal void Closed() => Interlocked.Decrement(ref _liveVisitors);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Light mode turned {State} ({Visitors} live visitors)")]
    private partial void LogLiteChanged(string state, int visitors);

    [LoggerMessage(Level = LogLevel.Error, Message = "Could not read or save the traffic settings")]
    private partial void LogStorageFailed(Exception ex);
}

/// <summary>Counts interactive visitors (Blazor circuits).</summary>
public sealed class TrafficCircuitHandler(TrafficGuard guard) : CircuitHandler
{
    public override Task OnCircuitOpenedAsync(Circuit circuit, CancellationToken cancellationToken)
    {
        guard.Opened();
        return Task.CompletedTask;
    }

    public override Task OnCircuitClosedAsync(Circuit circuit, CancellationToken cancellationToken)
    {
        guard.Closed();
        return Task.CompletedTask;
    }
}

/// <summary>
/// Output-caches the light map page for a few seconds (per path and query) so a spike is answered
/// from memory; interactive and admin pages are never cached.
/// </summary>
public sealed class LitePageCachePolicy : IOutputCachePolicy
{
    public const string Name = "lite-page";
    public static readonly TimeSpan Duration = TimeSpan.FromSeconds(20);

    ValueTask IOutputCachePolicy.CacheRequestAsync(OutputCacheContext context, CancellationToken cancellation)
    {
        var http = context.HttpContext;
        var path = http.Request.Path;
        var guard = http.RequestServices.GetRequiredService<TrafficGuard>();
        var isMapPage = path == "/" || path == "/en";
        var lite = isMapPage && HttpMethods.IsGet(http.Request.Method) && http.User.Identity?.IsAuthenticated != true
            && (guard.IsLiteNow || http.Request.Query["hafif"] == "1" || http.Request.Query["lite"] == "1");
        // Saved filters change the page without changing the address, so such requests skip the shared cache.
        lite = lite && !(http.Request.Cookies.ContainsKey(FilterPrefs.CookieName)
            && !new[] { "aralik", "min", "ulke", "derinlik", "il", "isi", "tarih" }.Any(http.Request.Query.ContainsKey));

        context.EnableOutputCaching = lite;
        context.AllowCacheLookup = lite;
        context.AllowCacheStorage = lite;
        context.AllowLocking = true;
        context.ResponseExpirationTimeSpan = Duration;
        context.CacheVaryByRules.QueryKeys = "*";
        if (lite)
        {
            http.Response.OnStarting(static state =>
            {
                var response = (HttpResponse)state;
                if (response.StatusCode != StatusCodes.Status200OK)
                {
                    return Task.CompletedTask;
                }

                // The light page has no forms that post, so the antiforgery cookie Blazor adds is not needed;
                // dropping it keeps one visitor's cookie from being served to the next from the cache.
                var kept = response.Headers.SetCookie.Where(c => c is not null && !c.StartsWith(".AspNetCore.Antiforgery", StringComparison.Ordinal)).ToArray();
                response.Headers.SetCookie = kept;
                // Shared caches (Cloudflare with an HTML cache rule) may keep it as briefly as we do.
                response.Headers.CacheControl = "public, max-age=15, s-maxage=20";
                response.Headers.Remove("Pragma");
                return Task.CompletedTask;
            }, http.Response);
        }

        return ValueTask.CompletedTask;
    }

    ValueTask IOutputCachePolicy.ServeFromCacheAsync(OutputCacheContext context, CancellationToken cancellation) => ValueTask.CompletedTask;

    ValueTask IOutputCachePolicy.ServeResponseAsync(OutputCacheContext context, CancellationToken cancellation)
    {
        var response = context.HttpContext.Response;
        if (!context.AllowCacheStorage || response.StatusCode != StatusCodes.Status200OK)
        {
            context.AllowCacheStorage = false;
            return ValueTask.CompletedTask;
        }

        if (response.Headers.SetCookie.Count > 0)
        {
            // Some other cookie than antiforgery (removed when the response started): never share it.
            context.AllowCacheStorage = false;
        }

        return ValueTask.CompletedTask;
    }
}
