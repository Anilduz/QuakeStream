using System.Net.Mail;
using QuakeStream.Core.Storage;
using QuakeStream.Web.Admin;

namespace QuakeStream.Web.Services.Mail;

/// <summary>How the SMTP connection is secured.</summary>
public static class MailSecurity
{
    public const string Auto = "auto";
    public const string StartTls = "starttls";
    public const string Ssl = "ssl";
    public const string None = "none";

    public static readonly string[] All = [Auto, StartTls, Ssl, None];
}

/// <summary>
/// SMTP settings entered by the site owner in /cms/e-posta and kept in the server's database; never
/// in appsettings or the repository. The password is never rendered back to the page.
/// </summary>
public sealed record MailSettings
{
    public string? Host { get; init; }
    public int Port { get; init; } = 587;
    public string Security { get; init; } = MailSecurity.Auto;
    public string? Username { get; init; }
    public string? Password { get; init; }
    public string? FromAddress { get; init; }
    public string? FromName { get; init; }

    /// <summary>Where source outage and recovery mails go.</summary>
    public string? AdminAddress { get; init; }

    /// <summary>Earthquake alert mails to confirmed subscribers (and new sign-ups).</summary>
    public bool AlertsEnabled { get; init; } = true;

    public bool Ready => !string.IsNullOrWhiteSpace(Host) && Port is > 0 and <= 65535 && MailAddresses.IsValid(FromAddress);
}

public static class MailAddresses
{
    /// <summary>A single plain address (no display name, no list), as typed into a form.</summary>
    public static bool IsValid(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 254 || value.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || c is '<' or '>' or ',' or ';' or '"'))
        {
            return false;
        }

        try
        {
            var a = new MailAddress(value);
            return a.Address == value && a.Host.Contains('.') && !a.Host.EndsWith('.');
        }
        catch (FormatException)
        {
            return false;
        }
    }
}

/// <summary>Loads and saves <see cref="MailSettings"/> and keeps delivery counters for the panel.</summary>
public sealed class MailSettingsStore(QuakeDatabase database, ILogger<MailSettingsStore> logger)
{
    public const string Key = "mail";

    private readonly Lock _gate = new();
    private long _sent;
    private long _failed;
    private DateTimeOffset? _lastSentAt;
    private string? _lastError;
    private DateTimeOffset? _lastErrorAt;

    public MailSettings Current { get; private set; } = new();

    public bool IsAvailable => database.ConnectionString is not null;

    public async Task LoadAsync(CancellationToken ct = default)
    {
        try
        {
            Current = await SettingsTable.LoadAsync<MailSettings>(database, Key, ct) ?? new MailSettings();
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            logger.LogWarning(ex, "Mail settings could not be loaded; e-mail is off");
        }
    }

    public async Task SaveAsync(MailSettings settings, CancellationToken ct = default)
    {
        Current = settings;
        await SettingsTable.SaveAsync(database, Key, settings, ct);
    }

    public void Record(int sent, int failed, DateTimeOffset at, string? error)
    {
        lock (_gate)
        {
            _sent += sent;
            _failed += failed;
            if (sent > 0)
            {
                _lastSentAt = at;
            }

            if (error is not null)
            {
                _lastError = error;
                _lastErrorAt = at;
            }
        }
    }

    public (long Sent, long Failed, DateTimeOffset? LastSentAt, string? LastError, DateTimeOffset? LastErrorAt) Stats()
    {
        lock (_gate)
        {
            return (_sent, _failed, _lastSentAt, _lastError, _lastErrorAt);
        }
    }
}
