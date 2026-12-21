using System.Threading.Channels;
using QuakeStream.Core;

namespace QuakeStream.Web.Services.Mail;

/// <summary>
/// Sends confirmation mails and earthquake alert mails in the background, and deletes unconfirmed
/// sign-ups after 48 hours. The feed and the sign-up form never wait for the SMTP server.
/// </summary>
public sealed partial class EmailAlertDispatcher(
    QuakeFeed feed,
    EmailAlertStore store,
    MailSettingsStore settings,
    IMailSender sender,
    SiteAddress site,
    TimeProvider time,
    ILogger<EmailAlertDispatcher> logger) : BackgroundService
{
    /// <summary>Older events (backlog after a restart, late reports) are not mailed.</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(20);

    /// <summary>Alert mails per address per hour; an aftershock storm must not flood an inbox.</summary>
    public const int MaxPerHour = 3;

    /// <summary>Events at least this large are mailed even when the hourly limit is reached.</summary>
    public const double AlwaysSendMagnitude = 6.0;

    private readonly Channel<object> _queue = Channel.CreateBounded<object>(new BoundedChannelOptions(1000) { FullMode = BoundedChannelFullMode.DropOldest });
    private readonly EventDeduplicator _announced = new(MaxAge * 2);
    private readonly Dictionary<long, List<DateTimeOffset>> _recent = [];

    private sealed record ConfirmationJob(EmailConfirmation Confirmation, string BaseUrl);

    public bool Enabled => settings.Current.AlertsEnabled && sender.IsConfigured && store.IsAvailable;

    /// <summary>Queues the confirmation mail of a sign-up.</summary>
    public void EnqueueConfirmation(EmailConfirmation confirmation, string baseUrl) =>
        _queue.Writer.TryWrite(new ConfirmationJob(confirmation, baseUrl));

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        feed.Received += OnReceived;
        var expiry = ExpireLoopAsync(stoppingToken);
        try
        {
            await foreach (var job in _queue.Reader.ReadAllAsync(stoppingToken))
            {
                try
                {
                    await (job switch
                    {
                        Earthquake q => AnnounceAsync(q, stoppingToken),
                        ConfirmationJob c => SendConfirmationAsync(c.Confirmation, c.BaseUrl, stoppingToken),
                        _ => Task.CompletedTask,
                    });
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    LogJobFailed(ex);
                }
            }
        }
        finally
        {
            feed.Received -= OnReceived;
            await expiry;
        }
    }

    private async Task ExpireLoopAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(30), time);
        do
        {
            try
            {
                if (store.IsAvailable)
                {
                    await store.ExpireAsync(time.GetUtcNow(), ct);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogJobFailed(ex);
            }
        }
        while (await WaitAsync(timer, ct));
    }

    private static async Task<bool> WaitAsync(PeriodicTimer timer, CancellationToken ct)
    {
        try
        {
            return await timer.WaitForNextTickAsync(ct);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    private void OnReceived(Earthquake quake, bool isRevision)
    {
        if (!isRevision && Enabled)
        {
            _queue.Writer.TryWrite(quake);
        }
    }

    public async Task<bool> SendConfirmationAsync(EmailConfirmation c, string baseUrl, CancellationToken ct = default)
    {
        var mail = EmailTemplates.Confirmation(c, baseUrl, store.UnsubscribeToken(c.Id, c.Email));
        return await sender.SendAsync([mail], ct) == 1;
    }

    /// <summary>Mails <paramref name="quake"/> to matching confirmed subscribers; returns how many were sent.</summary>
    public async Task<int> AnnounceAsync(Earthquake quake, CancellationToken ct = default)
    {
        var now = time.GetUtcNow();
        if (!Enabled || now - quake.OccurredAt > MaxAge || site.Current is not { } baseUrl)
        {
            return 0;
        }

        // A second report of the same event only reaches those whose threshold the first one missed.
        var announcedAt = _announced.Seen(quake, now);
        var mails = new List<OutgoingMail>();
        foreach (var s in await store.ForMagnitudeAsync(quake.Magnitude, ct))
        {
            if (AlertFilter.InRegion(s.Prefs.Region, s.Prefs.Provinces, quake)
                && (announcedAt is not { } m || s.Prefs.MinMagnitude > m)
                && Allow(s.Id, quake.Magnitude, now))
            {
                mails.Add(EmailTemplates.Alert(quake, s, baseUrl, store.UnsubscribeToken(s.Id, s.Email)));
            }
        }

        if (mails.Count == 0)
        {
            return 0;
        }

        var sent = await sender.SendAsync(mails, ct);
        LogAnnounced(quake.Id, sent, mails.Count);
        return sent;
    }

    /// <summary>Hourly limit per address; large events always go through.</summary>
    private bool Allow(long id, double magnitude, DateTimeOffset now)
    {
        lock (_recent)
        {
            if (_recent.Count > 1000)
            {
                foreach (var key in _recent.Where(e => e.Value.TrueForAll(t => now - t >= TimeSpan.FromHours(1))).Select(e => e.Key).ToList())
                {
                    _recent.Remove(key);
                }
            }

            var times = _recent.TryGetValue(id, out var list) ? list : _recent[id] = [];
            times.RemoveAll(t => now - t >= TimeSpan.FromHours(1));
            if (times.Count >= MaxPerHour && magnitude < AlwaysSendMagnitude)
            {
                return false;
            }

            times.Add(now);
            return true;
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Mail: {QuakeId} sent to {Sent} of {Total} subscribers")]
    private partial void LogAnnounced(string quakeId, int sent, int total);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Mail: background job failed")]
    private partial void LogJobFailed(Exception ex);
}
