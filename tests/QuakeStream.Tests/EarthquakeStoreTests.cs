using QuakeStream.Core;

namespace QuakeStream.Tests;

public class EarthquakeStoreTests
{
    [Fact]
    public void Upsert_reports_added_unchanged_and_updated()
    {
        var store = new EarthquakeStore();
        var quake = TestData.Quake("a", 3.0);

        Assert.Equal(UpsertResult.Added, store.Upsert(quake));
        Assert.Equal(UpsertResult.Unchanged, store.Upsert(quake with { }));
        Assert.Equal(UpsertResult.Updated, store.Upsert(quake with { Magnitude = 3.4 }));
        Assert.Equal(3.4, store.Find("a")!.Magnitude);
    }

    [Fact]
    public void Recent_filters_by_magnitude_and_orders_newest_first()
    {
        var store = new EarthquakeStore();
        store.Upsert(TestData.Quake("old", 5.0, minutesAgo: 60));
        store.Upsert(TestData.Quake("new", 4.0, minutesAgo: 1));
        store.Upsert(TestData.Quake("tiny", 1.0, minutesAgo: 2));

        var recent = store.Recent(minMagnitude: 2);

        Assert.Equal(["new", "old"], recent.Select(q => q.Id));
    }

    [Fact]
    public void Capacity_evicts_oldest_events()
    {
        var store = new EarthquakeStore(capacity: 3);
        for (var i = 0; i < 5; i++)
        {
            store.Upsert(TestData.Quake($"q{i}", minutesAgo: 100 - i));
        }

        Assert.Equal(3, store.Count);
        Assert.Null(store.Find("q0"));
        Assert.Null(store.Find("q1"));
        Assert.NotNull(store.Find("q4"));
    }
}
