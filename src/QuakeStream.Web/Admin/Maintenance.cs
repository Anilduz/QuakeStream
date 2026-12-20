using System.Net;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using QuakeStream.Core.Storage;

namespace QuakeStream.Web.Admin;

/// <summary>Maintenance mode switched from /cms. Kept in the SQLite file so it survives restarts and deploys.</summary>
public sealed record MaintenanceState(bool Enabled, string MessageTr, string MessageEn, DateTimeOffset? Until, DateTimeOffset? ChangedAt, string? ChangedBy)
{
    public const string DefaultTr = "Deprem haritasında kısa bir bakım çalışması yapıyoruz. Birazdan geri döneceğiz.";
    public const string DefaultEn = "The earthquake map is down for a short maintenance. We will be back shortly.";

    public static MaintenanceState Off { get; } = new(false, DefaultTr, DefaultEn, null, null, null);
}

public sealed partial class MaintenanceStore(QuakeDatabase database, ILogger<MaintenanceStore> logger)
{
    private const string Key = "maintenance";
    private readonly SemaphoreSlim _gate = new(1, 1);
    private MaintenanceState? _state;

    /// <summary>True when the switch could not be saved and lives only in this process.</summary>
    public bool MemoryOnly { get; private set; }

    public MaintenanceState Current => _state ?? MaintenanceState.Off;

    public async Task<MaintenanceState> LoadAsync(CancellationToken ct = default)
    {
        if (_state is { } s)
        {
            return s;
        }

        await _gate.WaitAsync(ct);
        try
        {
            if (_state is null && database.ConnectionString is { } cs && database.Path is { } path && File.Exists(path))
            {
                try
                {
                    await using var c = new SqliteConnection(cs);
                    await c.OpenAsync(ct);
                    await EnsureTableAsync(c, ct);
                    await using var cmd = c.CreateCommand();
                    cmd.CommandText = "SELECT value FROM settings WHERE key = $key";
                    cmd.Parameters.AddWithValue("$key", Key);
                    if (await cmd.ExecuteScalarAsync(ct) is string json)
                    {
                        _state = JsonSerializer.Deserialize<MaintenanceState>(json);
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    LogLoadFailed(ex);
                }
            }

            _state ??= MaintenanceState.Off;
            return _state;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SaveAsync(MaintenanceState state, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            _state = state;
            MemoryOnly = true;
            if (database.ConnectionString is { } cs)
            {
                try
                {
                    var dir = Path.GetDirectoryName(Path.GetFullPath(database.Path!));
                    if (!string.IsNullOrEmpty(dir))
                    {
                        Directory.CreateDirectory(dir);
                    }

                    await using var c = new SqliteConnection(cs);
                    await c.OpenAsync(ct);
                    await EnsureTableAsync(c, ct);
                    await using var cmd = c.CreateCommand();
                    cmd.CommandText = "INSERT INTO settings (key, value) VALUES ($key, $value) ON CONFLICT(key) DO UPDATE SET value = excluded.value";
                    cmd.Parameters.AddWithValue("$key", Key);
                    cmd.Parameters.AddWithValue("$value", JsonSerializer.Serialize(state));
                    await cmd.ExecuteNonQueryAsync(ct);
                    MemoryOnly = false;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    LogSaveFailed(ex);
                }
            }

            LogChanged(state.Enabled ? "on" : "off", state.ChangedBy ?? "?");
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Whether visitors see the maintenance page right now; a past end time switches it off by itself.</summary>
    public bool IsActive(DateTimeOffset now) => Current is { Enabled: true } s && (s.Until is null || s.Until > now);

    private static async Task EnsureTableAsync(SqliteConnection c, CancellationToken ct)
    {
        await using var cmd = c.CreateCommand();
        cmd.CommandText = "CREATE TABLE IF NOT EXISTS settings (key TEXT PRIMARY KEY, value TEXT NOT NULL)";
        await cmd.ExecuteNonQueryAsync(ct);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Maintenance mode turned {State} by {User}")]
    private partial void LogChanged(string state, string user);

    [LoggerMessage(Level = LogLevel.Error, Message = "Could not read the maintenance setting")]
    private partial void LogLoadFailed(Exception ex);

    [LoggerMessage(Level = LogLevel.Error, Message = "Could not save the maintenance setting; it applies until the app restarts")]
    private partial void LogSaveFailed(Exception ex);
}

/// <summary>Answers visitors with a 503 maintenance page while the admin panel, health check and static files keep working.</summary>
public static class MaintenanceMiddleware
{
    private static readonly string[] AlwaysOpen = ["/cms", "/healthz", "/_framework", "/_content", "/lib", "/js", "/robots.txt", "/favicon.svg", "/favicon.ico", "/og-image.png"];

    public static IApplicationBuilder UseMaintenanceMode(this IApplicationBuilder app) => app.Use(async (context, next) =>
    {
        var store = context.RequestServices.GetRequiredService<MaintenanceStore>();
        var time = context.RequestServices.GetRequiredService<TimeProvider>();
        await store.LoadAsync(context.RequestAborted);
        var path = context.Request.Path;
        if (!store.IsActive(time.GetUtcNow())
            || AlwaysOpen.Any(p => path.StartsWithSegments(p, StringComparison.OrdinalIgnoreCase))
            || path.Value is { } v && (v.EndsWith(".css", StringComparison.OrdinalIgnoreCase) || v.EndsWith(".js", StringComparison.OrdinalIgnoreCase)))
        {
            await next(context);
            return;
        }

        var state = store.Current;
        context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        context.Response.Headers.RetryAfter = state.Until is { } until
            ? Math.Max(60, (int)(until - time.GetUtcNow()).TotalSeconds).ToString(System.Globalization.CultureInfo.InvariantCulture)
            : "600";
        context.Response.Headers.CacheControl = "no-store";
        context.Response.Headers["X-Robots-Tag"] = "noindex";

        if (path.StartsWithSegments("/api") || path.StartsWithSegments("/hubs") || path.StartsWithSegments("/feed.xml"))
        {
            await context.Response.WriteAsJsonAsync(new { status = "maintenance", message = state.MessageEn, until = state.Until });
            return;
        }

        var english = path.StartsWithSegments("/en");
        context.Response.ContentType = "text/html; charset=utf-8";
        await context.Response.WriteAsync(Page(state, english));
    });

    internal static string Page(MaintenanceState state, bool english)
    {
        var title = english ? "Under maintenance" : "Bakım çalışması";
        var message = WebUtility.HtmlEncode(english ? state.MessageEn : state.MessageTr).Replace("\n", "<br>", StringComparison.Ordinal);
        var until = state.Until is { } u
            ? english
                ? $"<p>Expected back: <b>{u.ToUniversalTime():dd MMM yyyy HH:mm} UTC</b></p>"
                : $"<p>Tahmini dönüş: <b>{Core.Querying.QuakeText.ToTurkeyTime(u):dd.MM.yyyy HH:mm} (TSİ)</b></p>"
            : "";
        var advice = english
            ? "In an emergency, follow official guidance from your national agency (in Türkiye: AFAD)."
            : "Acil durumlarda resmi bilgi için AFAD'ı takip edin.";
        var lang = english ? "en" : "tr";
        var refresh = english ? "Refresh" : "Yenile";
        return $$"""
            <!DOCTYPE html>
            <html lang="{{lang}}">
            <head>
            <meta charset="utf-8">
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <meta name="robots" content="noindex">
            <meta http-equiv="refresh" content="60">
            <meta name="theme-color" content="#0b0d12">
            <title>{{title}} · QuakeStream</title>
            <link rel="icon" href="/favicon.svg" type="image/svg+xml">
            <style>
              :root { --bg: #0b0d12; --panel: #12151c; --line: #232836; --text: #e6e8ee; --muted: #8a91a3; --accent: #64d2ff; --warm: #ff9500; }
              * { box-sizing: border-box; }
              html, body { margin: 0; }
              body { min-height: 100vh; min-height: 100dvh; display: grid; place-items: center; padding: 24px;
                background: radial-gradient(circle at 50% 40%, #142030 0, var(--bg) 60%); color: var(--text);
                font-family: "Inter", system-ui, -apple-system, "Segoe UI", sans-serif; }
              .card { width: 100%; max-width: 440px; text-align: center; background: var(--panel); border: 1px solid var(--line); border-radius: 18px; padding: 36px 28px 28px; }
              .pulse { position: relative; width: 96px; height: 96px; margin: 0 auto 24px; }
              .pulse span { position: absolute; inset: 0; border-radius: 50%; border: 2px solid var(--warm); opacity: 0; animation: ring 2.8s ease-out infinite; }
              .pulse span:nth-child(2) { animation-delay: .9s; }
              .pulse span:nth-child(3) { animation-delay: 1.8s; }
              .pulse i { position: absolute; inset: 38px; border-radius: 50%; background: var(--warm); box-shadow: 0 0 18px var(--warm); }
              @keyframes ring { 0% { transform: scale(.3); opacity: .9; } 100% { transform: scale(1); opacity: 0; } }
              .brand { font-weight: 700; letter-spacing: .02em; color: var(--accent); font-size: .85rem; text-transform: uppercase; margin: 0 0 6px; }
              h1 { font-size: 1.35rem; margin: 0 0 12px; }
              p { margin: 0 0 8px; color: var(--muted); line-height: 1.55; font-size: .95rem; }
              p b { color: var(--text); }
              button { margin-top: 14px; font: inherit; color: var(--bg); background: var(--accent); border: 0; border-radius: 10px; padding: 10px 18px; font-weight: 600; cursor: pointer; }
              small { display: block; margin-top: 18px; color: var(--muted); font-size: .75rem; }
              @media (prefers-reduced-motion: reduce) { .pulse span { animation: none; opacity: .5; } }
            </style>
            </head>
            <body>
              <main class="card">
                <div class="pulse" aria-hidden="true"><span></span><span></span><span></span><i></i></div>
                <p class="brand">QuakeStream</p>
                <h1>{{title}}</h1>
                <p>{{message}}</p>
                {{until}}
                <button type="button" onclick="location.reload()">{{refresh}}</button>
                <small>{{advice}}</small>
              </main>
            </body>
            </html>
            """;
    }
}
