using Microsoft.Extensions.Logging.Abstractions;
using QuakeStream.Core;
using QuakeStream.Core.Querying;
using QuakeStream.Core.Sources;

namespace QuakeStream.Tests;

public class WorldTests
{
    [Theory]
    [InlineData("12 km SW of Ridgecrest, CA", "US")]
    [InlineData("5 km NNE of Hualien City, Taiwan", "TW")]
    [InlineData("80 km W of Iquique, Chile", "CL")]
    [InlineData("Kermadec Islands region", null)]
    [InlineData("Fiji region", "FJ")]
    [InlineData("south of the Fiji Islands", "FJ")]
    [InlineData("10 km S of Sındırgı, Turkey", "TR")]
    [InlineData("25 km E of Tbilisi, Georgia", "GE")]
    [InlineData("Central Mid-Atlantic Ridge", null)]
    public void Usgs_place_maps_to_country_code(string place, string? expected) =>
        Assert.Equal(expected, Countries.FromUsgsPlace(place));

    [Fact]
    public void Country_names_are_localized()
    {
        Assert.Equal("Japonya", Countries.Name("JP", "tr"));
        Assert.Equal("Japan", Countries.Name("JP", "en"));
        Assert.Equal("GR", Countries.FromName("YUNANISTAN"));
        Assert.Equal("TR", Countries.FromName("Türkiye"));
    }

    [Fact]
    public void Kandilli_marks_foreign_rows_with_their_country()
    {
        var text = "2026.12.20 21:12:45  38.1000   20.5000        9.0      -.-  3.9  -.-   KEFALONYA ADASI (YUNANISTAN)                      İlksel\n" +
                   "2026.12.20 21:10:00  39.2185   28.1702        7.0      -.-  3.4  -.-   SINDIRGI (BALIKESIR)                              İlksel\n";
        var quakes = KandilliEarthquakeSource.Parse(text);

        Assert.Equal("GR", quakes[0].Country);
        Assert.Null(quakes[0].Province);
        Assert.Equal("TR", quakes[1].Country);
        Assert.Equal("BALIKESIR", quakes[1].Province);
    }

    [Fact]
    public async Task Composite_merges_world_data_and_drops_usgs_copies_of_regional_events()
    {
        var now = DateTimeOffset.UtcNow;
        var afad = TestData.Quake("afad:1", 4.5, now: now) with { Provider = "AFAD", Country = "TR" };
        var usgsCopy = afad with { Id = "usgs:a", Provider = "USGS", OccurredAt = afad.OccurredAt.AddSeconds(4) };
        var japan = TestData.Quake("usgs:b", 5.1, now: now) with { Provider = "USGS", Latitude = 36, Longitude = 140, Country = "JP" };
        var source = new CompositeEarthquakeSource(new FakeSource { Next = [afad] }, new FakeSource { Next = [usgsCopy, japan] },
            NullLogger<CompositeEarthquakeSource>.Instance);

        var result = await source.FetchAsync(now.AddHours(-1), now, default);

        Assert.Equal(["afad:1", "usgs:b"], result.Select(q => q.Id).Order());
        Assert.Equal("fake + fake", source.LastProvider);
    }

    [Fact]
    public async Task Composite_still_answers_when_one_side_fails()
    {
        var now = DateTimeOffset.UtcNow;
        var japan = TestData.Quake("usgs:b", 5.1, now: now) with { Provider = "USGS" };
        var source = new CompositeEarthquakeSource(new FakeSource { Throw = new HttpRequestException("AFAD down") }, new FakeSource { Next = [japan] },
            NullLogger<CompositeEarthquakeSource>.Instance);

        Assert.Single(await source.FetchAsync(now.AddHours(-1), now, default));

        var bothDown = new CompositeEarthquakeSource(new FakeSource { Throw = new HttpRequestException() }, new FakeSource { Throw = new HttpRequestException() },
            NullLogger<CompositeEarthquakeSource>.Instance);
        await Assert.ThrowsAsync<AggregateException>(() => bothDown.FetchAsync(now.AddHours(-1), now, default));
    }

    [Fact]
    public void Query_filters_by_country()
    {
        var tr = TestData.Quake("a") with { Country = "TR" };
        var jp = TestData.Quake("b") with { Country = "JP" };
        Assert.Equal(["b"], new QuakeQuery { Country = "jp" }.Apply([tr, jp]).Select(q => q.Id));
    }
}
