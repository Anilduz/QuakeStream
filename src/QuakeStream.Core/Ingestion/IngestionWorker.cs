using System.Diagnostics;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using QuakeStream.Core.Sources;

namespace QuakeStream.Core.Ingestion;

/// <summary>Polls the configured providers, upserts into the store and pushes changes to clients.</summary>
public sealed partial class IngestionWorker(
    IEarthquakeSource source,
    EarthquakeStore store,
    IQuakeNotifier notifier,
    QuakeTelemetry telemetry,
    TimeProvider time,
    IOptions<IngestionOptions> options,
    ILogger<IngestionWorker> logger) : BackgroundService
{
    private DateTimeOffset? _lastSuccess;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(options.Value.PollInterval, time);
        do
        {
            await PollOnceAsync(stoppingToken);
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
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
            var changes = 0;

            // Oldest first so clients receive them in chronological order.
            foreach (var quake in quakes.OrderBy(q => q.OccurredAt))
            {
                var result = store.Upsert(quake);
                if (result == UpsertResult.Unchanged)
                {
                    continue;
                }

                changes++;
                (result == UpsertResult.Added ? telemetry.Ingested : telemetry.Revised).Add(1);
                await notifier.PublishAsync(quake, isRevision: result == UpsertResult.Updated, cancellationToken);
            }

            _lastSuccess = now;
            activity?.SetTag("quakestream.fetched", quakes.Count);
            activity?.SetTag("quakestream.changes", changes);
            LogPoll(quakes.Count, changes);
            return changes;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            telemetry.PollFailures.Add(1);
            activity?.SetStatus(ActivityStatusCode.Error, ex.Message);
            LogPollFailed(ex);
            return 0;
        }
        finally
        {
            telemetry.PollDuration.Record(Stopwatch.GetElapsedTime(started).TotalSeconds);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Poll fetched {Fetched} events, {Changes} new or revised")]
    private partial void LogPoll(int fetched, int changes);

    [LoggerMessage(Level = LogLevel.Error, Message = "Poll failed")]
    private partial void LogPollFailed(Exception ex);
}
