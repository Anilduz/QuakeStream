using System.Globalization;
using System.Reflection;
using QuakeStream.Core.Querying;
using QuakeStream.Core.Storage;
using QuakeStream.Web.Admin;

namespace QuakeStream.Web.Services.Mail;

/// <summary>
/// Mails the admin alert address once when the site starts with a new build ("yeni sürüm yayında"),
/// so every deploy is confirmed by mail, successful or not. Nothing is sent until SMTP and the admin
/// address are set in /cms/e-posta; the build is then reported on the next start.
/// </summary>
public sealed partial class ReleaseNotifier(
    QuakeDatabase database,
    MailSettingsStore settings,
    IMailSender sender,
    SiteAddress site,
    IHostEnvironment env,
    ILogger<ReleaseNotifier> logger) : BackgroundService
{
    private const string Key = "release.notified";

    /// <summary>Wait so the first visitors (and the deploy's health check) teach the site its address.</summary>
    public static TimeSpan StartDelay { get; set; } = TimeSpan.FromSeconds(45);

    private sealed record Notified(string Build, DateTimeOffset At);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (env.IsDevelopment() || env.IsEnvironment("Testing"))
        {
            return;
        }

        try
        {
            await Task.Delay(StartDelay, stoppingToken);
            await NotifyAsync(stoppingToken);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            LogFailed(ex);
        }
    }

    /// <summary>Sends the mail if this build has not been reported yet; returns whether a mail went out.</summary>
    public async Task<bool> NotifyAsync(CancellationToken ct = default)
    {
        var to = settings.Current.AdminAddress;
        if (database.ConnectionString is null || !sender.IsConfigured || !MailAddresses.IsValid(to))
        {
            return false;
        }

        var (version, commit, build) = Identity();
        var last = await SettingsTable.LoadAsync<Notified>(database, Key, ct);
        if (last?.Build == build)
        {
            return false;
        }

        var started = QuakeText.ToTurkeyTime(DateTimeOffset.UtcNow).ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture);
        var body = $"Depremler yeni sürümle açıldı ({started} TSİ). Sürüm: {version}" +
            (commit is null ? "." : $", değişiklik: https://github.com/Anilduz/QuakeStream/commit/{commit}") +
            (site.Current is { } url ? $" Site: {url}" : "");
        var sent = await sender.SendAsync([EmailTemplates.Admin(to!, $"Depremler: yeni sürüm yayında ({started} TSİ)", body)], ct);
        if (sent > 0)
        {
            await SettingsTable.SaveAsync(database, Key, new Notified(build, DateTimeOffset.UtcNow), ct);
        }

        return sent > 0;
    }

    /// <summary>Version text, commit (from the SDK's source revision, if any) and a value unique to this build.</summary>
    internal static (string Version, string? Commit, string Build) Identity()
    {
        var asm = typeof(ReleaseNotifier).Assembly;
        var info = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "1.0.0";
        var plus = info.IndexOf('+', StringComparison.Ordinal);
        var commit = plus >= 0 ? info[(plus + 1)..] : null;
        var version = plus >= 0 ? info[..plus] : info;
        if (commit is { Length: > 12 })
        {
            version += " (" + commit[..7] + ")";
        }

        return (version, commit, asm.ManifestModule.ModuleVersionId.ToString("N"));
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Release mail could not be sent")]
    private partial void LogFailed(Exception ex);
}
