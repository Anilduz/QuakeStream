using QuakeStream.Core.Storage;
using QuakeStream.Web.Admin;

namespace QuakeStream.Web.Services.Social;

/// <summary>
/// Telegram and X posting settings. Keys are entered by the site owner in /cms/paylasim (kept in the
/// server's database) or in appsettings.Local.json; never in the repository.
/// </summary>
public sealed record SocialSettings
{
    public bool TelegramEnabled { get; init; }
    public string? TelegramBotToken { get; init; }
    public string? TelegramChatId { get; init; }

    public bool XEnabled { get; init; }
    public string? XApiKey { get; init; }
    public string? XApiSecret { get; init; }
    public string? XAccessToken { get; init; }
    public string? XAccessSecret { get; init; }

    public double MinMagnitudeTurkey { get; init; } = 4.0;
    public double MinMagnitudeWorld { get; init; } = 6.5;
    public int MaxPostsPerHour { get; init; } = 6;

    public bool TelegramReady => TelegramEnabled && !string.IsNullOrWhiteSpace(TelegramBotToken) && !string.IsNullOrWhiteSpace(TelegramChatId);

    public bool XReady => XEnabled && !string.IsNullOrWhiteSpace(XApiKey) && !string.IsNullOrWhiteSpace(XApiSecret)
        && !string.IsNullOrWhiteSpace(XAccessToken) && !string.IsNullOrWhiteSpace(XAccessSecret);
}

public sealed record ChannelStatus(int Posted, DateTimeOffset? LastPostAt, string? LastError, DateTimeOffset? LastErrorAt);

/// <summary>Loads and saves <see cref="SocialSettings"/>; values in configuration (Social:...) win over the panel.</summary>
public sealed class SocialStore(QuakeDatabase database, IConfiguration config, ILogger<SocialStore> logger)
{
    private SocialSettings _saved = new();
    private readonly Dictionary<string, ChannelStatus> _status = new(StringComparer.Ordinal);

    public const string Telegram = "telegram";
    public const string X = "x";

    /// <summary>Panel values with configuration overrides applied.</summary>
    public SocialSettings Current => _saved with
    {
        TelegramBotToken = Config("Social:Telegram:BotToken") ?? _saved.TelegramBotToken,
        TelegramChatId = Config("Social:Telegram:ChatId") ?? _saved.TelegramChatId,
        XApiKey = Config("Social:X:ApiKey") ?? _saved.XApiKey,
        XApiSecret = Config("Social:X:ApiSecret") ?? _saved.XApiSecret,
        XAccessToken = Config("Social:X:AccessToken") ?? _saved.XAccessToken,
        XAccessSecret = Config("Social:X:AccessSecret") ?? _saved.XAccessSecret,
    };

    /// <summary>What the panel stored, without configuration overrides.</summary>
    public SocialSettings Saved => _saved;

    public bool FromConfig(string key) => Config(key) is not null;

    public async Task LoadAsync(CancellationToken ct = default)
    {
        try
        {
            _saved = await SettingsTable.LoadAsync<SocialSettings>(database, "social", ct) ?? new SocialSettings();
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Social posting settings could not be loaded");
        }
    }

    public async Task SaveAsync(SocialSettings settings, CancellationToken ct = default)
    {
        _saved = settings;
        await SettingsTable.SaveAsync(database, "social", settings, ct);
    }

    public ChannelStatus Status(string channel)
    {
        lock (_status)
        {
            return _status.GetValueOrDefault(channel) ?? new ChannelStatus(0, null, null, null);
        }
    }

    public void Record(string channel, DateTimeOffset at, string? error)
    {
        lock (_status)
        {
            var s = Status(channel);
            _status[channel] = error is null
                ? s with { Posted = s.Posted + 1, LastPostAt = at }
                : s with { LastError = error, LastErrorAt = at };
        }
    }

    private string? Config(string key) => config[key] is { Length: > 0 } v ? v : null;
}
