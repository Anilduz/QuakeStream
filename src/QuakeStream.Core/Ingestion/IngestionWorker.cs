using System.Diagnostics;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using QuakeStream.Core.Querying;
using QuakeStream.Core.Sources;
using QuakeStream.Core.Storage;

namespace QuakeStream.Core.Ingestion;

/// <summary>
/// Polls the configured providers, upserts into the store, saves changes to the database
/// and pushes them to clients. On startup it first restores recent history from the database.
/// </summary>
public sealed partial class IngestionWorker(
    IEarthquakeSource source,
    EarthquakeStore store,
    IQuakeNotifier notifier,
    QuakeTelemetry telemetry,
    TimeProvider time,
    IOptions<IngestionOptions> options,
    ILogger<IngestionWorker> logger,
    IQuakeRepository? repository = null,
    IngestionStatus? status = null,
    IOptions<StorageOptions>? storageOptions = null) : BackgroundService
{
    private readonly IQuakeRepository _repository = repository ?? new NullQuakeRepository();
    private readonly IngestionStatus _status = status ?? new IngestionStatus();
    private readonly Dictionary<string, Earthquake> _unsaved = new(StringComparer.Ordinal);
    private DateTimeOffset? _lastSuccess;
    private bool _backfilled;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await RestoreAsync(stoppingToken);
        await PollOnceAsync(stoppingToken);
        await BackfillAsync(stoppingToken);

        using var timer = new PeriodicTimer(options.Value.PollInterval, time);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            await PollOnceAsync(stoppingToken);
        }
    }

    /// <summary>Creates the database if needed and loads recent history into memory.</summary>
    public async Task<int> RestoreAsync(CancellationToken cancellationToken)
    {
        if (!_repository.IsEnabled)
        {
            return 0;
        }

        try
        {
            await _repository.InitializeAsync(cancellationToken);
            var window = storageOptions?.Value.HistoryWindow ?? TimeSpan.FromDays(30);
            var history = await LoadHistoryAsync(time.GetUtcNow() - window, cancellationToken);
            foreach (var quake in history)
            {
                store.Upsert(quake);
            }

            await notifier.RestoreAsync(history, cancellationToken);
            _status.Restored(history.Count);
            _status.StorageFailed(null);
            LogRestored(history.Count);
            return history.Count;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // A missing write permission on App_Data must not take the site down; it just runs in memory.
            _status.StorageFailed(ex);
            LogStorageFailed(ex);
            return 0;
        }
    }

    /// <summary>Every stored event since <paramref name="from"/>, read in pages (one query is capped at <see cref="QuakeQuery.MaxLimit"/>).</summary>
    private async Task<List<Earthquake>> LoadHistoryAsync(DateTimeOffset from, CancellationToken cancellationToken)
    {
        var all = new Dictionary<string, Earthquake>(StringComparer.Ordinal);
        DateTimeOffset? to = null;
        while (true)
        {
            var page = await _repository.QueryAsync(new QuakeQuery { From = from, To = to, Limit = QuakeQuery.MaxLimit }, cancellationToken);
            var added = page.Count(q => all.TryAdd(q.Id, q));
            if (page.Count < QuakeQuery.MaxLimit || added == 0 || all.Count >= store.Capacity)
            {
                break;
            }

            // Inclusive bound: events sharing the oldest timestamp are read again and skipped above.
            var oldest = page[^1].OccurredAt;
            to = to == oldest ? oldest.AddMilliseconds(-1) : oldest;
        }

        return all.Values.OrderByDescending(q => q.OccurredAt).ToList();
    }

    /// <summary>
    /// Fills the history window when storage does not reach back that far (a new install, or a
    /// database that was started recently). Reads one day at a time, since providers cap a single
    /// answer; adds only events that are not known yet, without live notifications.
    /// </summary>
    public async Task<int> BackfillAsync(CancellationToken cancellationToken)
    {
        var window = storageOptions?.Value.HistoryWindow ?? TimeSpan.FromDays(30);
        var now = time.GetUtcNow();
        var start = now - window;
        var end = now - options.Value.InitialLookback;
        var oldest = store.All().Select(q => q.OccurredAt).DefaultIfEmpty(now).Min();
        if (_backfilled || !options.Value.Backfill || oldest <= start + TimeSpan.FromDays(1) || end <= start)
        {
            return 0;
        }

        _backfilled = true;

        var added = new List<Earthquake>();
        for (var day = start; day < end; day = day.AddDays(1))
        {
            var dayEnd = day.AddDays(1) < end ? day.AddDays(1) : end;
            try
            {
                foreach (var quake in await source.FetchAsync(day, dayEnd, cancellationToken))
                {
                    if (store.Find(quake.Id) is null && store.FindDuplicate(quake) is null && store.Upsert(quake) == UpsertResult.Added)
                    {
                        added.Add(quake);
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogBackfillFailed(ex, day);
            }

            // Be gentle with the providers: this runs once, it does not need to be fast.
            if (options.Value.BackfillPause > TimeSpan.Zero)
            {
                await Task.Delay(options.Value.BackfillPause, time, cancellationToken);
            }
        }

        if (added.Count > 0)
        {
            await PersistAsync(added, cancellationToken);
            await notifier.RestoreAsync(store.All().OrderByDescending(q => q.OccurredAt).ToList(), cancellationToken);
        }

        LogBackfilled(added.Count);
        return added.Count;
    }

    /// <summary>Runs a single poll. Public so it can be driven directly from tests.</summary>
    public async Task<int> PollOnceAsync(CancellationToken cancellationToken)
    {
        using var activity = QuakeTelemetry.ActivitySource.StartActivity("poll");
        var started = Stopwatch.GetTimestamp();
        var now = time.GetUtcNow();
        var from = _lastSuccess is { } last
            ? last - options.Value.RevisionWindow
            : now - options.Value.InitialLookback;

        try
        {
            var quakes = await source.FetchAsync(from, now, cancellationToken);
            var changed = new List<Earthquake>();

            // Oldest first so clients receive them in chronological order.
            foreach (var quake in quakes.OrderBy(q => q.OccurredAt))
            {
                // After a provider switch the same event can arrive under another id; keep the first one.
                if (store.Find(quake.Id) is null && store.FindDuplicate(quake) is not null)
                {
                    continue;
                }

                var result = store.Upsert(quake);
                if (result == UpsertResult.Unchanged)
                {
                    continue;
                }

                changed.Add(quake);
                (result == UpsertResult.Added ? telemetry.Ingested : telemetry.Revised).Add(1);
                await notifier.PublishAsync(quake, isRevision: result == UpsertResult.Updated, cancellationToken);
            }

            await PersistAsync(changed, cancellationToken);
            var changes = changed.Count;
            _lastSuccess = now;
            _status.Succeeded(now, (source as IProviderReport)?.LastProvider ?? source.Name);
            activity?.SetTag("quakestream.fetched", quakes.Count);
            activity?.SetTag("quakestream.changes", changes);
            LogPoll(quakes.Count, changes);
            return changes;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            telemetry.PollFailures.Add(1);
            _status.Failed(now, ex);
            activity?.SetStatus(ActivityStatusCode.Error, ex.Message);
            LogPollFailed(ex);
            return 0;
        }
        finally
        {
            telemetry.PollDuration.Record(Stopwatch.GetElapsedTime(started).TotalSeconds);
        }
    }

    private async Task PersistAsync(List<Earthquake> changed, CancellationToken cancellationToken)
    {
        if (!_repository.IsEnabled)
        {
            return;
        }

        foreach (var quake in changed)
        {
            _unsaved[quake.Id] = quake;
        }

        if (_unsaved.Count == 0)
        {
            return;
        }

        try
        {
            await _repository.UpsertAsync(_unsaved.Values.ToList(), cancellationToken);
            _unsaved.Clear();
            _status.StorageFailed(null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Memory and clients are already up to date; unsaved events are retried on the next poll.
            if (_unsaved.Count > 5_000)
            {
                _unsaved.Clear();
            }

            _status.StorageFailed(ex);
            LogStorageFailed(ex);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Backfill added {Count} earthquakes to the history window")]
    private partial void LogBackfilled(int count);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Backfill of the day starting {Day} failed")]
    private partial void LogBackfillFailed(Exception ex, DateTimeOffset day);

    [LoggerMessage(Level = LogLevel.Information, Message = "Restored {Count} earthquakes from storage")]
    private partial void LogRestored(int count);

    [LoggerMessage(Level = LogLevel.Error, Message = "Earthquake storage failed; continuing in memory")]
    private partial void LogStorageFailed(Exception ex);

    [LoggerMessage(Level = LogLevel.Information, Message = "Poll fetched {Fetched} events, {Changes} new or revised")]
    private partial void LogPoll(int fetched, int changes);

    [LoggerMessage(Level = LogLevel.Error, Message = "Poll failed")]
    private partial void LogPollFailed(Exception ex);
}
