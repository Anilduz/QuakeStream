using System.Text;
using QuakeStream.Core;
using QuakeStream.Core.Querying;
using QuakeStream.Core.Sources;

namespace QuakeStream.Tests;

public class KandilliAndTextTests
{
    private static string Fixture() => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "kandilli.txt"));

    [Fact]
    public void Kandilli_parses_rows_prefers_mw_and_converts_turkish_time_to_utc()
    {
        var quakes = KandilliEarthquakeSource.Parse(Fixture());

        // The third row has no magnitude at all and is skipped.
        Assert.Equal(2, quakes.Count);

        var first = quakes[0];
        Assert.Equal("Kandilli", first.Provider);
        Assert.Equal(new DateTimeOffset(2026, 12, 20, 18, 12, 45, TimeSpan.Zero), first.OccurredAt);
        Assert.Equal(3.4, first.Magnitude);
        Assert.Equal("ML", first.MagnitudeType);
        Assert.Equal(39.2185, first.Latitude);
        Assert.Equal(7.0, first.DepthKm);
        Assert.Equal("SINDIRGI (BALIKESIR)", first.Location);
        Assert.Equal("BALIKESIR", first.Province);
        Assert.StartsWith("kandilli:20261220181245-", first.Id);

        var second = quakes[1];
        Assert.Equal(2.3, second.Magnitude);
        Assert.Equal("MW", second.MagnitudeType);
        Assert.Equal("EGE DENIZI", second.Location);
        Assert.Null(second.Province);
    }

    [Fact]
    public void Kandilli_decodes_windows_1254_and_utf8()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var text = "Çözüm Niteliği İlksel";
        Assert.Equal(text, KandilliEarthquakeSource.DecodeTurkish(Encoding.GetEncoding(1254).GetBytes(text)));
        Assert.Equal(text, KandilliEarthquakeSource.DecodeTurkish(Encoding.UTF8.GetBytes(text)));
    }

    [Theory]
    [InlineData("Balıkesir", "BALIKESIR")]
    [InlineData("İzmir", "IZMIR")]
    [InlineData("Kahramanmaraş", "KAHRAMANMARAS")]
    [InlineData("Muğla", "mugla")]
    public void Province_names_fold_the_same_regardless_of_case_and_accents(string a, string b) =>
        Assert.Equal(QuakeText.Fold(a), QuakeText.Fold(b));

    [Fact]
    public void Event_paths_round_trip_to_ids()
    {
        var quake = TestData.Quake("afad:654321");
        Assert.Equal("/deprem/afad/654321", QuakeText.PathFor(quake));
        Assert.Equal("afad:654321", QuakeText.IdFromPath("afad", "654321"));
        Assert.Equal("/deprem/usgs/us7000abcd", QuakeText.PathFor("usgs:us7000abcd"));
    }

    [Fact]
    public void Query_filters_by_depth_province_and_time()
    {
        var now = DateTimeOffset.UtcNow;
        var shallow = TestData.Quake("a", 3.0, minutesAgo: 10) with { DepthKm = 5, Province = "Balıkesir" };
        var deep = TestData.Quake("b", 3.0, minutesAgo: 10) with { DepthKm = 40, Location = "X (BALIKESIR)" };
        var old = TestData.Quake("c", 3.0, minutesAgo: 60 * 24 * 10) with { DepthKm = 5, Province = "Balıkesir" };

        var query = new QuakeQuery { Province = "balikesir", MaxDepthKm = 10, From = now.AddDays(-7) };

        Assert.Equal(["a"], query.Apply([shallow, deep, old]).Select(q => q.Id));
        Assert.Equal(["a", "b"], (query with { MaxDepthKm = null }).Apply([shallow, deep, old]).Select(q => q.Id).Order());
    }

    [Fact]
    public void Store_finds_the_same_event_from_another_provider()
    {
        var store = new EarthquakeStore();
        var afad = TestData.Quake("afad:1", 4.1) with { Provider = "AFAD", Latitude = 39.21, Longitude = 28.17 };
        store.Upsert(afad);

        var kandilli = afad with { Id = "kandilli:x", Provider = "Kandilli", Magnitude = 4.0, OccurredAt = afad.OccurredAt.AddSeconds(20), Latitude = 39.25 };
        var elsewhere = kandilli with { Id = "kandilli:y", Latitude = 41.0, Longitude = 29.0 };

        Assert.Same(afad, store.FindDuplicate(kandilli));
        Assert.Null(store.FindDuplicate(elsewhere));
    }
}
