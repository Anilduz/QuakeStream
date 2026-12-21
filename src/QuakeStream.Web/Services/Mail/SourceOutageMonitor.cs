using System.Globalization;
using QuakeStream.Core.Querying;
using QuakeStream.Core.Sources;

namespace QuakeStream.Web.Services.Mail;

/// <summary>
/// Mails the admin alert address when a data source (AFAD, Kandilli, USGS) has been failing for
/// more than <see cref="OutageAfter"/>, and again when it recovers. At most one outage mail per
/// source per hour; each outage mail is followed by at most one recovery mail.
/// </summary>
public sealed partial class SourceOutageMonitor(
    IServiceProvider services,
    MailSettingsStore settings,
    IMailSender sender,
    TimeProvider time,
    ILogger<SourceOutageMonitor> logger) : BackgroundService
{
    public static readonly TimeSpan OutageAfter = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan MinInterval = TimeSpan.FromHours(1);

    private sealed class Tracked
    {
        public DateTimeOffset? OutageMailAt;
        public bool Down;
    }

    private readonly Dictionary<string, Tracked> _tracked = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _gate = new(1, 1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Only standalone hosting polls the sources in this process.
        if (services.GetService<SourceHealth>() is null)
        {
            return;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1), time);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    await CheckAsync(stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    LogFailed(ex);
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>Compares current source states with what was last mailed; returns the number of mails sent.</summary>
    public async Task<int> CheckAsync(CancellationToken ct = default)
    {
        if (services.GetService<SourceHealth>() is not { } health)
        {
            return 0;
        }

        var to = settings.Current.AdminAddress;
        if (!sender.IsConfigured || !MailAddresses.IsValid(to))
        {
            return 0;
        }

        await _gate.WaitAsync(ct);
        try
        {
            var now = time.GetUtcNow();
            var mails = new List<OutgoingMail>();
            var changes = new List<Action>();
            foreach (var s in health.Snapshot())
            {
                var t = _tracked.TryGetValue(s.Name, out var x) ? x : _tracked[s.Name] = new Tracked();
                if (s.FailingSince is { } since && now - since > OutageAfter)
                {
                    if (!t.Down && (t.OutageMailAt is not { } last || now - last >= MinInterval))
                    {
                        changes.Add(() => (t.Down, t.OutageMailAt) = (true, now));
                        mails.Add(EmailTemplates.Admin(to!,
                            $"Depremler: {s.Name} verisi {Minutes(now - since)} dakikadır alınamıyor",
                            $"{s.Name} kaynağından {Tsi(since)} TSİ'den beri veri alınamıyor (son hata: {s.LastError ?? "bilinmiyor"}). " +
                            $"Son başarılı çekim: {(s.LastSuccess is { } ok ? Tsi(ok) + " TSİ" : "yok")}. Kaynak düzelince ayrıca haber verilecek. Ayrıntı: yönetim paneli › Veri kaynakları."));
                    }
                }
                else if (s.FailingSince is null && t.Down)
                {
                    changes.Add(() => t.Down = false);
                    mails.Add(EmailTemplates.Admin(to!,
                        $"Depremler: {s.Name} verisi yeniden alınıyor",
                        $"{s.Name} kaynağından {(s.LastSuccess is { } ok ? Tsi(ok) : Tsi(now))} TSİ itibarıyla yeniden veri alınıyor."));
                }
            }

            if (mails.Count == 0)
            {
                return 0;
            }

            // State changes only once the server took the mails; otherwise the next check tries again.
            var sent = await sender.SendAsync(mails, ct);
            changes.ForEach(apply => apply());
            return sent;
        }
        finally
        {
            _gate.Release();
        }
    }

    private static string Minutes(TimeSpan span) => ((int)span.TotalMinutes).ToString(CultureInfo.InvariantCulture);

    private static string Tsi(DateTimeOffset t) => QuakeText.ToTurkeyTime(t).ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Source outage check failed")]
    private partial void LogFailed(Exception ex);
}
