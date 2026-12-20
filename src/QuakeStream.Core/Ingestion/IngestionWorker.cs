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

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await RestoreAsync(stoppingToken);

        using var timer = new PeriodicTimer(options.Value.PollInterval, time);
        do
        {
            await PollOnceAsync(stoppingToken);
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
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
            var history = await _repository.QueryAsync(
                new QuakeQuery { From = time.GetUtcNow() - window, Limit = QuakeQuery.MaxLimit }, cancellationToken);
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
            _status.Succeeded(now, (source as FallbackEarthquakeSource)?.LastProvider ?? source.Name);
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

    [LoggerMessage(Level = LogLevel.Information, Message = "Restored {Count} earthquakes from storage")]
    private partial void LogRestored(int count);

    [LoggerMessage(Level = LogLevel.Error, Message = "Earthquake storage failed; continuing in memory")]
    private partial void LogStorageFailed(Exception ex);

    [LoggerMessage(Level = LogLevel.Information, Message = "Poll fetched {Fetched} events, {Changes} new or revised")]
    private partial void LogPoll(int fetched, int changes);

    [LoggerMessage(Level = LogLevel.Error, Message = "Poll failed")]
    private partial void LogPollFailed(Exception ex);
}
