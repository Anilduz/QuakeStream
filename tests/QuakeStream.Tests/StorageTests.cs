using System.Diagnostics.Metrics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using QuakeStream.Core;
using QuakeStream.Core.Ingestion;
using QuakeStream.Core.Querying;
using QuakeStream.Core.Storage;

namespace QuakeStream.Tests;

public sealed class StorageTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("quakestream-").FullName;
    private readonly FakeTimeProvider _time = new(DateTimeOffset.UtcNow);

    private SqlQuakeRepository NewRepository() => new(new QuakeDatabase(Path.Combine(_dir, "App_Data", "test.db")));

    [Fact]
    public async Task Repository_upserts_finds_and_filters()
    {
        var repo = NewRepository();
        await repo.InitializeAsync(default);
        var a = TestData.Quake("afad:1", 4.2) with { Province = "Balıkesir", DepthKm = 8 };
        var b = TestData.Quake("kandilli:2", 2.0) with { Location = "EKINOZU (KAHRAMANMARAS)", DepthKm = 20 };

        await repo.UpsertAsync([a, b], default);
        await repo.UpsertAsync([a with { Magnitude = 4.4 }], default);

        Assert.Equal(4.4, (await repo.FindAsync("afad:1", default))!.Magnitude);
        Assert.Null(await repo.FindAsync("nope", default));
        Assert.Equal(["afad:1"], (await repo.QueryAsync(new QuakeQuery { MinMagnitude = 3 }, default)).Select(q => q.Id));
        Assert.Equal(["kandilli:2"], (await repo.QueryAsync(new QuakeQuery { Province = "Kahramanmaraş" }, default)).Select(q => q.Id));
        Assert.Equal(["afad:1"], (await repo.QueryAsync(new QuakeQuery { MaxDepthKm = 10 }, default)).Select(q => q.Id));
        var roundTrip = (await repo.FindAsync("kandilli:2", default))!;
        Assert.Equal(b.OccurredAt.ToUnixTimeMilliseconds(), roundTrip.OccurredAt.ToUnixTimeMilliseconds());
        Assert.Null(roundTrip.Province);
    }

    [Fact]
    public async Task Restore_reads_the_whole_window_past_the_query_limit()
    {
        var repo = NewRepository();
        await repo.InitializeAsync(default);
        var now = _time.GetUtcNow();
        // 4500 events over 15 days, some sharing a timestamp across a page boundary.
        var quakes = Enumerable.Range(0, 4500).Select(i => TestData.Quake($"afad:{i}", now: now) with { OccurredAt = now.AddMinutes(-(i / 3) * 14) }).ToList();
        await repo.UpsertAsync(quakes, default);

        var store = new EarthquakeStore();
        var count = await CreateWorker(new FakeSource(), store, new RecordingNotifier(), NewRepository()).RestoreAsync(default);

        Assert.Equal(4500, count);
        Assert.Equal(4500, store.All().Count);
    }

    [Fact]
    public async Task Worker_restores_history_after_restart_and_persists_new_events()
    {
        var repo = NewRepository();
        var notifier = new RecordingNotifier();
        var restored = new List<Earthquake>();
        var source = new FakeSource { Next = [TestData.Quake("afad:new", 3.3, now: _time.GetUtcNow())] };

        // First "process": ingest and persist.
        var first = CreateWorker(source, new EarthquakeStore(), notifier, repo);
        await first.RestoreAsync(default);
        await first.PollOnceAsync(default);

        // Second "process": empty memory, restores from the file without re-announcing events.
        var store = new EarthquakeStore();
        var notifier2 = new RestoringNotifier(restored);
        var second = CreateWorker(new FakeSource(), store, notifier2, NewRepository());
        var count = await second.RestoreAsync(default);

        Assert.Equal(1, count);
        Assert.NotNull(store.Find("afad:new"));
        Assert.Equal(["afad:new"], restored.Select(q => q.Id));
        Assert.Empty(notifier2.Published);
    }

    [Fact]
    public async Task Worker_keeps_running_when_storage_fails_and_retries_unsaved_events()
    {
        var repo = new FlakyRepository { Fail = true };
        var source = new FakeSource { Next = [TestData.Quake("afad:1", 3.0, now: _time.GetUtcNow())] };
        var status = new IngestionStatus();
        var worker = CreateWorker(source, new EarthquakeStore(), new RecordingNotifier(), repo, status);

        Assert.Equal(1, await worker.PollOnceAsync(default));
        Assert.NotNull(status.StorageError);
        Assert.Empty(repo.Saved);

        repo.Fail = false;
        _time.Advance(TimeSpan.FromSeconds(30));
        await worker.PollOnceAsync(default);

        Assert.Equal(["afad:1"], repo.Saved.Select(q => q.Id));
        Assert.Null(status.StorageError);
        Assert.NotNull(status.LastSuccess);
    }

    [Fact]
    public async Task Worker_skips_the_same_event_reported_by_a_fallback_provider()
    {
        var now = _time.GetUtcNow();
        var afad = TestData.Quake("afad:1", 4.0, now: now) with { Provider = "AFAD" };
        var source = new FakeSource { Next = [afad] };
        var notifier = new RecordingNotifier();
        var worker = CreateWorker(source, new EarthquakeStore(), notifier, new NullQuakeRepository());
        await worker.PollOnceAsync(default);

        _time.Advance(TimeSpan.FromSeconds(30));
        source.Next = [afad with { Id = "kandilli:1", Provider = "Kandilli", Magnitude = 4.1 }];
        await worker.PollOnceAsync(default);

        Assert.Equal(["afad:1"], notifier.Published.Select(p => p.Quake.Id));
    }

    private IngestionWorker CreateWorker(FakeSource source, EarthquakeStore store, IQuakeNotifier notifier, IQuakeRepository repo, IngestionStatus? status = null)
    {
        var meters = new ServiceCollection().AddMetrics().BuildServiceProvider().GetRequiredService<IMeterFactory>();
        return new IngestionWorker(source, store, notifier, new QuakeTelemetry(meters), _time,
            Options.Create(new IngestionOptions()), NullLogger<IngestionWorker>.Instance, repo, status ?? new IngestionStatus(),
            Options.Create(new StorageOptions()));
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private sealed class RestoringNotifier(List<Earthquake> restored) : IQuakeNotifier
    {
        public List<Earthquake> Published { get; } = [];

        public Task PublishAsync(Earthquake quake, bool isRevision, CancellationToken cancellationToken)
        {
            Published.Add(quake);
            return Task.CompletedTask;
        }

        public Task RestoreAsync(IReadOnlyList<Earthquake> history, CancellationToken cancellationToken)
        {
            restored.AddRange(history);
            return Task.CompletedTask;
        }
    }

    private sealed class FlakyRepository : IQuakeRepository
    {
        public bool Fail { get; set; }
        public List<Earthquake> Saved { get; } = [];
        public bool IsEnabled => true;
        public Task InitializeAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task UpsertAsync(IReadOnlyCollection<Earthquake> quakes, CancellationToken cancellationToken)
        {
            if (Fail) throw new IOException("disk full");
            Saved.AddRange(quakes);
            return Task.CompletedTask;
        }

        public Task<Earthquake?> FindAsync(string id, CancellationToken cancellationToken) => Task.FromResult<Earthquake?>(null);
        public Task<IReadOnlyList<Earthquake>> QueryAsync(QuakeQuery query, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<Earthquake>>([]);
        public Task PingAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
