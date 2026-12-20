using System.Diagnostics.Metrics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using QuakeStream.Core;
using QuakeStream.Core.Ingestion;
using QuakeStream.Core.Sources;

namespace QuakeStream.Tests;

public class IngestionWorkerTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.Zero));
    private readonly FakeSource _source = new();
    private readonly RecordingNotifier _notifier = new();
    private readonly EarthquakeStore _store = new();
    private readonly IngestionOptions _options = new();

    private IngestionWorker CreateWorker()
    {
        var meters = new ServiceCollection().AddMetrics().BuildServiceProvider().GetRequiredService<IMeterFactory>();
        return new IngestionWorker(_source, _store, _notifier, new QuakeTelemetry(meters), _time,
            Options.Create(_options), NullLogger<IngestionWorker>.Instance);
    }

    [Fact]
    public async Task First_poll_uses_initial_lookback_and_publishes_in_chronological_order()
    {
        var now = _time.GetUtcNow();
        _source.Next = [TestData.Quake("late", minutesAgo: 1, now: now), TestData.Quake("early", minutesAgo: 30, now: now)];
        var worker = CreateWorker();

        var changes = await worker.PollOnceAsync(CancellationToken.None);

        Assert.Equal(2, changes);
        Assert.Equal(now - _options.InitialLookback, _source.Calls[0].From);
        Assert.Equal(["early", "late"], _notifier.Published.Select(p => p.Quake.Id));
        Assert.All(_notifier.Published, p => Assert.False(p.IsRevision));
    }

    [Fact]
    public async Task Later_polls_reread_revision_window_and_only_publish_changes()
    {
        var now = _time.GetUtcNow();
        var quake = TestData.Quake("a", 3.1, now: now);
        _source.Next = [quake];
        var worker = CreateWorker();
        await worker.PollOnceAsync(CancellationToken.None);

        _time.Advance(TimeSpan.FromSeconds(30));
        _source.Next = [quake, TestData.Quake("b", now: now)];
        await worker.PollOnceAsync(CancellationToken.None);

        _time.Advance(TimeSpan.FromSeconds(30));
        _source.Next = [quake with { Magnitude = 3.5 }];
        await worker.PollOnceAsync(CancellationToken.None);

        Assert.Equal(now - _options.RevisionWindow, _source.Calls[1].From);
        Assert.Equal(
            [("a", false), ("b", false), ("a", true)],
            _notifier.Published.Select(p => (p.Quake.Id, p.IsRevision)));
    }

    [Fact]
    public async Task Provider_failure_is_contained_and_retried_from_the_same_point()
    {
        _source.Throw = new HttpRequestException("AFAD down");
        var worker = CreateWorker();

        var changes = await worker.PollOnceAsync(CancellationToken.None);

        Assert.Equal(0, changes);
        _source.Throw = null;
        _time.Advance(TimeSpan.FromSeconds(30));
        await worker.PollOnceAsync(CancellationToken.None);

        // Still no successful poll before, so the window starts from the initial lookback again.
        Assert.Equal(_time.GetUtcNow() - _options.InitialLookback, _source.Calls[1].From);
    }

    private sealed class WindowSource(List<Earthquake> all) : IEarthquakeSource
    {
        public int Calls { get; private set; }
        public string Name => "window";

        public Task<IReadOnlyList<Earthquake>> FetchAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult<IReadOnlyList<Earthquake>>(all.Where(q => q.OccurredAt >= from && q.OccurredAt <= to).ToList());
        }
    }

    [Fact]
    public async Task Backfill_fills_the_history_window_one_day_at_a_time()
    {
        var now = _time.GetUtcNow();
        var source = new WindowSource(
        [
            TestData.Quake("recent", now: now, minutesAgo: 60),
            TestData.Quake("tenDays", 6.7, now: now, minutesAgo: 10 * 1440),
            TestData.Quake("twentyDays", now: now, minutesAgo: 20 * 1440),
            TestData.Quake("tooOld", now: now, minutesAgo: 40 * 1440),
        ]);
        _options.BackfillPause = TimeSpan.Zero;
        _store.Upsert(TestData.Quake("recent", now: now, minutesAgo: 60));
        var meters = new ServiceCollection().AddMetrics().BuildServiceProvider().GetRequiredService<IMeterFactory>();
        var worker = new IngestionWorker(source, _store, _notifier, new QuakeTelemetry(meters), _time, Options.Create(_options), NullLogger<IngestionWorker>.Instance);

        var added = await worker.BackfillAsync(CancellationToken.None);

        Assert.Equal(2, added);
        Assert.NotNull(_store.Find("tenDays"));
        Assert.Null(_store.Find("tooOld"));
        Assert.Equal(28, source.Calls);
        Assert.Empty(_notifier.Published);

        // Once the window is covered there is nothing more to do.
        Assert.Equal(0, await worker.BackfillAsync(CancellationToken.None));
        Assert.Equal(28, source.Calls);
    }
}
