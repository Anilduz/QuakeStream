using QuakeStream.Core.Storage;

namespace QuakeStream.Web.Admin;

/// <summary>
/// The site's main domain, set in /cms/alan-adi. While <see cref="Settings.Active"/> is on, every other host
/// (the old address, www) gets a permanent redirect to it, and canonical links, the sitemap and feeds use it.
/// It is switched on from the panel only after the new domain answers, so a missing DNS record or
/// certificate cannot take the site down.
/// </summary>
public sealed partial class SiteDomain(QuakeDatabase database, IConfiguration config, IHttpClientFactory http, ILogger<SiteDomain> logger)
{
    public const string Key = "domain";
    public const string HttpClientName = "domain-check";
    public const string Suggested = "depremler.site";

    public sealed record Settings(string? Host, bool Active, DateTimeOffset? ChangedAt, string? ChangedBy);

    public Settings Current { get; private set; } = new(null, false, null, null);

    /// <summary>The address configured before any switch (appsettings), used again when the switch is turned off.</summary>
    private readonly string? _configured = config["Site:BaseUrl"];

    public async Task LoadAsync()
    {
        try
        {
            Current = await SettingsTable.LoadAsync<Settings>(database, Key) ?? Current;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogLoadFailed(ex);
        }

        Apply();
    }

    public async Task SaveAsync(Settings settings)
    {
        await SettingsTable.SaveAsync(database, Key, settings);
        Current = settings;
        Apply();
    }

    private void Apply()
    {
        // Core reads Site:BaseUrl for canonical links, the sitemap and feeds; point it at the active domain.
        config["Site:BaseUrl"] = Current is { Active: true, Host: { } host } ? "https://" + host : _configured;
    }

    /// <summary>Lower-case host name without scheme, path or port; null when it is not a plausible domain.</summary>
    public static string? Normalize(string? input)
    {
        var s = input?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(s)) return null;
        if (s.StartsWith("https://", StringComparison.Ordinal)) s = s[8..];
        else if (s.StartsWith("http://", StringComparison.Ordinal)) s = s[7..];
        s = s.Split('/', 2)[0].TrimEnd('.');
        var idn = new System.Globalization.IdnMapping();
        try { s = idn.GetAscii(s); } catch (ArgumentException) { return null; }
        return Uri.CheckHostName(s) == UriHostNameType.Dns && s.Contains('.') && s.Length <= 253 ? s : null;
    }

    /// <summary>Asks the new domain's health endpoint over HTTPS; returns null when it answers, or the problem.</summary>
    public async Task<string?> CheckAsync(string host, CancellationToken ct = default)
    {
        try
        {
            using var client = http.CreateClient(HttpClientName);
            using var response = await client.GetAsync($"https://{host}/healthz", ct);
            return response.IsSuccessStatusCode ? null : $"https://{host} HTTP {(int)response.StatusCode} döndü.";
        }
        catch (HttpRequestException ex) when (ex.InnerException is System.Security.Authentication.AuthenticationException)
        {
            return $"https://{host} için SSL sertifikası geçersiz ya da henüz yok.";
        }
        catch (HttpRequestException ex)
        {
            return $"https://{host} adresine bağlanılamadı ({ex.Message}).";
        }
        catch (TaskCanceledException)
        {
            return $"https://{host} zamanında yanıt vermedi.";
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Domain settings could not be loaded")]
    private partial void LogLoadFailed(Exception ex);
}

public static class SiteDomainMiddleware
{
    /// <summary>301 from every other host to the active main domain, keeping path and query.</summary>
    public static IApplicationBuilder UseSiteDomainRedirect(this IApplicationBuilder app)
    {
        var domain = app.ApplicationServices.GetRequiredService<SiteDomain>();
        return app.Use(async (ctx, next) =>
        {
            if (domain.Current is { Active: true, Host: { } host }
                && ctx.Request.Host.Host is { Length: > 0 } requested
                && !string.Equals(requested, host, StringComparison.OrdinalIgnoreCase)
                && requested is not ("localhost" or "127.0.0.1" or "[::1]")
                && !ctx.Request.Path.StartsWithSegments("/healthz"))
            {
                ctx.Response.StatusCode = StatusCodes.Status301MovedPermanently;
                ctx.Response.Headers.Location = $"https://{host}{ctx.Request.PathBase}{ctx.Request.Path}{ctx.Request.QueryString}";
                return;
            }

            await next();
        });
    }
}
