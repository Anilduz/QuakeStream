using System.Text.Json;
using QuakeStream.Core;
using QuakeStream.Core.Sources;

namespace QuakeStream.Tests;

public class SourceParsingTests
{
    private static JsonElement Load(string name) =>
        JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name))).RootElement;

    [Fact]
    public void Afad_parses_string_and_number_fields_and_skips_broken_rows()
    {
        var quakes = AfadEarthquakeSource.Parse(Load("afad.json"));

        Assert.Equal(2, quakes.Count);

        var first = quakes[0];
        Assert.Equal("afad:654321", first.Id);
        Assert.Equal(4.6, first.Magnitude);
        Assert.Equal("MW", first.MagnitudeType);
        Assert.Equal(39.2185, first.Latitude);
        Assert.Equal(28.1702, first.Longitude);
        Assert.Equal(11.02, first.DepthKm);
        Assert.Equal("Balıkesir", first.Province);
        Assert.Equal(new DateTimeOffset(2026, 12, 18, 21, 4, 12, TimeSpan.Zero), first.OccurredAt);
        Assert.Equal(QuakeSeverity.Strong, first.Severity);

        var second = quakes[1];
        Assert.Equal("afad:654300", second.Id);
        Assert.Equal(2.1, second.Magnitude);
        Assert.Null(second.Province);
    }

    [Fact]
    public void Usgs_parses_geojson_coordinates_in_lon_lat_depth_order()
    {
        var quake = Assert.Single(UsgsEarthquakeSource.Parse(Load("usgs.json")));

        Assert.Equal("usgs:us7000abcd", quake.Id);
        Assert.Equal(39.20, quake.Latitude);
        Assert.Equal(28.15, quake.Longitude);
        Assert.Equal(10.0, quake.DepthKm);
        Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(1797627852000), quake.OccurredAt);
    }

    [Fact]
    public void Unexpected_payloads_yield_no_events()
    {
        Assert.Empty(AfadEarthquakeSource.Parse(JsonDocument.Parse("{}").RootElement));
        Assert.Empty(UsgsEarthquakeSource.Parse(JsonDocument.Parse("[]").RootElement));
    }
}
