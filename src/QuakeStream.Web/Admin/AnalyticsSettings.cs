using System.Text.RegularExpressions;
using QuakeStream.Core.Storage;

namespace QuakeStream.Web.Admin;

/// <summary>
/// Google Tag Manager container and Search Console verification token, set from /cms.
/// Both are public identifiers (they appear in every page), not secrets.
/// </summary>
public sealed record AnalyticsState(string? GtmId, string? SiteVerification, DateTimeOffset? ChangedAt, string? ChangedBy)
{
    public static AnalyticsState Empty { get; } = new(null, null, null, null);
}

public sealed partial class AnalyticsSettings
{
    private readonly IConfiguration configuration;
    private readonly ILogger<AnalyticsSettings> _logger;
    private readonly StoredSetting<AnalyticsState> _setting;

    public AnalyticsSettings(QuakeDatabase database, IConfiguration configuration, ILogger<AnalyticsSettings> logger)
    {
        this.configuration = configuration;
        _logger = logger;
        _setting = new(database, "analytics", AnalyticsState.Empty, LogLoadFailed, LogSaveFailed);
    }

    public bool MemoryOnly => _setting.MemoryOnly;

    /// <summary>Saved panel values, falling back to Analytics:GtmId / Analytics:SiteVerification in configuration.</summary>
    public AnalyticsState Current => _setting.Value is { } s
        ? s with { GtmId = s.GtmId ?? Normalize(configuration["Analytics:GtmId"]), SiteVerification = s.SiteVerification ?? Clean(configuration["Analytics:SiteVerification"]) }
        : new AnalyticsState(Normalize(configuration["Analytics:GtmId"]), Clean(configuration["Analytics:SiteVerification"]), null, null);

    [GeneratedRegex("^GTM-[A-Z0-9]{4,12}$")]
    private static partial Regex GtmPattern();

    [GeneratedRegex("^[A-Za-z0-9_-]{10,100}$")]
    private static partial Regex TokenPattern();

    /// <summary>Upper-cases and trims; null for empty or malformed ids so nothing unexpected reaches the page.</summary>
    public static string? Normalize(string? value)
    {
        var v = value?.Trim().ToUpperInvariant();
        return string.IsNullOrEmpty(v) || !GtmPattern().IsMatch(v) ? null : v;
    }

    /// <summary>Accepts the bare token or the whole &lt;meta&gt; tag Search Console shows.</summary>
    public static string? Clean(string? value)
    {
        var v = value?.Trim();
        if (string.IsNullOrEmpty(v))
        {
            return null;
        }

        var m = Regex.Match(v, "content=\"([^\"]+)\"");
        if (m.Success)
        {
            v = m.Groups[1].Value;
        }

        return TokenPattern().IsMatch(v) ? v : null;
    }

    public async Task<AnalyticsState> LoadAsync(CancellationToken ct = default)
    {
        await _setting.LoadAsync(ct);
        return Current;
    }

    public async Task SaveAsync(AnalyticsState state, CancellationToken ct = default)
    {
        await _setting.SaveAsync(state, ct);
        LogChanged(state.GtmId ?? "(none)", state.ChangedBy ?? "?");
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Analytics settings changed (GTM {GtmId}) by {User}")]
    private partial void LogChanged(string gtmId, string user);

    [LoggerMessage(Level = LogLevel.Error, Message = "Could not read the analytics settings")]
    private partial void LogLoadFailed(Exception ex);

    [LoggerMessage(Level = LogLevel.Error, Message = "Could not save the analytics settings; they apply until the app restarts")]
    private partial void LogSaveFailed(Exception ex);
}
