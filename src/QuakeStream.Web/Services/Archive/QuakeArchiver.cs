using System.Threading.Channels;
using QuakeStream.Core;
using QuakeStream.Core.Querying;
using QuakeStream.Core.Storage;
using QuakeStream.Web.Admin;
using QuakeStream.Web.Localization;

namespace QuakeStream.Web.Services.Archive;

/// <summary>
/// Archives significant events as they arrive (new reports and revisions from the live feed), and sweeps
/// the feed regularly for events that were loaded silently (restore after a restart, backfill).
/// The first run also goes through the stored history once. New or changed pages go to IndexNow.
/// </summary>
public sealed partial class QuakeArchiver(
    QuakeFeed feed,
    QuakeArchive archive,
    IndexNowSubmitter indexNow,
    QuakeDatabase database,
    IServiceProvider services,
    ILogger<QuakeArchiver> logger) : BackgroundService
{
    public static readonly TimeSpan SweepInterval = TimeSpan.FromMinutes(30);
    private const string BackfillKey = "archive.backfilled";

    private readonly Channel<Earthquake> _queue = Channel.CreateBounded<Earthquake>(new BoundedChannelOptions(5000) { FullMode = BoundedChannelFullMode.DropOldest });

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!archive.IsAvailable)
        {
            return;
        }

        feed.Received += OnReceived;
        try
        {
            var sweeps = SweepLoopAsync(stoppingToken);
            await foreach (var quake in _queue.Reader.ReadAllAsync(stoppingToken))
            {
                await ProcessAsync(quake, stoppingToken);
            }

            await sweeps;
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        finally
        {
            feed.Received -= OnReceived;
        }
    }

    private void OnReceived(Earthquake quake, bool isRevision)
    {
        // Cheap filter here; the archive decides (an already archived event may be revised below the threshold).
        if (quake.Magnitude >= archive.Options.LowestThreshold - 0.5)
        {
            _queue.Writer.TryWrite(quake);
        }
    }

    private async Task SweepLoopAsync(CancellationToken ct)
    {
        // Let the ingestion worker restore history first.
        await Task.Delay(TimeSpan.FromSeconds(30), ct);
        await BackfillFromHistoryAsync(ct);
        while (!ct.IsCancellationRequested)
        {
            await SweepAsync(feed.Snapshot(), ct);
            await Task.Delay(SweepInterval, ct);
        }
    }

    /// <summary>Archives every qualifying event of <paramref name="quakes"/>. Returns the number of new or changed entries.</summary>
    public async Task<int> SweepAsync(IEnumerable<Earthquake> quakes, CancellationToken ct = default)
    {
        var changes = 0;
        foreach (var q in quakes.Where(archive.Options.Qualifies).OrderBy(q => q.OccurredAt))
        {
            changes += await ProcessAsync(q, ct) ? 1 : 0;
        }

        return changes;
    }

    /// <summary>Once per database: significant events stored before the archive existed.</summary>
    private async Task BackfillFromHistoryAsync(CancellationToken ct)
    {
        try
        {
            if (await SettingsTable.LoadAsync<bool>(database, BackfillKey, ct) || services.GetService<IQuakeRepository>() is not { IsEnabled: true } repository)
            {
                return;
            }

            var count = 0;
            DateTimeOffset? to = null;
            while (true)
            {
                var page = await repository.QueryAsync(new QuakeQuery { MinMagnitude = archive.Options.LowestThreshold, To = to, Limit = QuakeQuery.MaxLimit }, ct);
                count += await SweepAsync(page, ct);
                if (page.Count < QuakeQuery.MaxLimit)
                {
                    break;
                }

                var oldest = page[^1].OccurredAt.AddMilliseconds(-1);
                if (to == oldest)
                {
                    break;
                }

                to = oldest;
            }

            await SettingsTable.SaveAsync(database, BackfillKey, true, ct);
            LogBackfilled(count);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogFailed(ex, "history");
        }
    }

    private async Task<bool> ProcessAsync(Earthquake quake, CancellationToken ct)
    {
        try
        {
            if (await archive.ArchiveAsync(quake, ct) is not { } change)
            {
                return false;
            }

            if (change.Created || change.MagnitudeChanged || change.PreviousSlug is not null)
            {
                indexNow.Enqueue([change.Entry.Path(L10n.Tr), change.Entry.Path(L10n.En)]);
            }

            if (change.Created)
            {
                LogArchived(change.Entry.Slug);
            }

            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogFailed(ex, quake.Id);
            return false;
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Archived earthquake page {Slug}")]
    private partial void LogArchived(string slug);

    [LoggerMessage(Level = LogLevel.Information, Message = "Archive backfill from stored history: {Count} entries")]
    private partial void LogBackfilled(int count);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Archiving {QuakeId} failed")]
    private partial void LogFailed(Exception ex, string quakeId);
}
