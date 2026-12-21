using System.Net;
using Microsoft.Extensions.DependencyInjection;
using QuakeStream.Core;
using QuakeStream.Web.Services;

namespace QuakeStream.Web.Tests;

/// <summary>Aftershock selection (pure), the weekly statistics page and the fault data file.</summary>
public sealed class FaultsStatsTests : IClassFixture<SiteTests.Factory>
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 1, 12, 0, 0, TimeSpan.Zero);
    private readonly SiteTests.Factory _factory;

    public FaultsStatsTests(SiteTests.Factory factory) => _factory = factory;

    private static Earthquake Q(string id, double mag, DateTimeOffset at, double lat = 38.0, double lon = 38.0, string provider = "AFAD") =>
        new(id, provider, at, mag, "ML", 10, lat, lon, "Test (Malatya)", "Malatya", null, "TR");

    // About 1 km per 0.009° of latitude.
    private static double North(double km) => 38.0 + km / 111.2;

    [Fact]
    public void Window_follows_gardner_knopoff_and_is_capped_at_30_days()
    {
        Assert.InRange(Aftershocks.RadiusKm(4.5), 34, 36);
        Assert.InRange(Aftershocks.RadiusKm(6.0), 52, 54);
        Assert.InRange(Aftershocks.RadiusKm(7.8), 88, 90);
        Assert.True(Aftershocks.TimeWindow(4.5) > TimeSpan.FromDays(30));

        var main = Q("afad:m", 6.0, T0);
        var (from, to) = Aftershocks.Window(main, T0.AddDays(100));
        Assert.Equal(T0, from);
        Assert.Equal(T0.AddDays(30), to);
        Assert.Equal(T0.AddDays(3), Aftershocks.Window(main, T0.AddDays(3)).To);
    }

    [Fact]
    public void Selects_smaller_later_events_inside_the_window()
    {
        var main = Q("afad:m", 6.0, T0);
        var inside = Q("afad:1", 4.2, T0.AddHours(2), North(20));
        var later = Q("afad:2", 3.1, T0.AddDays(5), North(40));
        var tooFar = Q("afad:3", 3.5, T0.AddHours(3), North(80));
        var tooLate = Q("afad:4", 3.0, T0.AddDays(31));
        var before = Q("afad:5", 3.0, T0.AddHours(-1));
        var duplicate = Q("kandilli:x", 5.9, T0.AddSeconds(40), North(5), provider: "Kandilli");
        var quickAftershock = Q("afad:6", 3.9, T0.AddSeconds(50), North(3));

        var s = Aftershocks.Select(main, [main, inside, later, tooFar, tooLate, before, duplicate, quickAftershock], T0.AddDays(60))!;

        Assert.Equal(["afad:6", "afad:1", "afad:2"], s.Events.Select(q => q.Id));
        Assert.Equal("afad:1", s.Largest!.Id);
        Assert.False(s.Ongoing);
        Assert.Null(s.LargerLater);
        Assert.Equal(30, s.Days);
        Assert.Equal(2, s.DailyCounts[0]);
        Assert.Equal(1, s.DailyCounts[5]);
        Assert.Equal(3, s.DailyCounts.Sum());
    }

    [Fact]
    public void Smaller_mainshocks_have_no_sequence_and_running_windows_stop_at_now()
    {
        Assert.Null(Aftershocks.Select(Q("afad:s", 4.4, T0), [], T0.AddDays(1)));

        var main = Q("afad:m", 5.0, T0);
        var s = Aftershocks.Select(main, [Q("afad:1", 2.0, T0.AddHours(30)), Q("afad:2", 2.5, T0.AddDays(4))], T0.AddDays(2))!;
        Assert.True(s.Ongoing);
        Assert.Equal(2, s.Days);
        Assert.Single(s.Events);
    }

    [Fact]
    public void A_larger_later_event_is_reported_separately()
    {
        var main = Q("afad:m", 5.0, T0);
        var big = Q("afad:big", 6.1, T0.AddDays(2), North(10));
        var s = Aftershocks.Select(main, [big, Q("afad:1", 3.0, T0.AddDays(1))], T0.AddDays(40))!;
        Assert.Equal("afad:big", s.LargerLater?.Id);
        Assert.DoesNotContain(s.Events, q => q.Id == "afad:big");
    }

    [Fact]
    public void Finds_a_larger_earlier_event_whose_window_contains_the_event()
    {
        var q = Q("afad:q", 4.0, T0);
        var parent = Q("afad:p", 6.5, T0.AddDays(-10), North(30));
        var bigger = Q("afad:p2", 7.0, T0.AddDays(-20), North(300));   // too far for M7 (≈ 70 km)
        var small = Q("afad:p3", 3.9, T0.AddDays(-1));                  // not larger
        var dup = Q("kandilli:q", 4.3, T0.AddSeconds(-30), North(2), provider: "Kandilli"); // same event, other agency

        Assert.Equal("afad:p", Aftershocks.FindParent(q, [parent, bigger, small, dup])?.Id);
        Assert.Null(Aftershocks.FindParent(q, [bigger, small, dup]));

        // The M5 window is about 144 days: an M5 200 days earlier does not count, one 60 days earlier does.
        Assert.Null(Aftershocks.FindParent(q, [Q("afad:old", 5.0, T0.AddDays(-200))]));
        Assert.NotNull(Aftershocks.FindParent(q, [Q("afad:recent", 5.0, T0.AddDays(-60))]));
    }

    [Fact]
    public void Weekly_stats_split_weeks_bands_and_provinces()
    {
        var now = T0;
        var quakes = new[]
        {
            Q("afad:a", 4.3, now.AddDays(-1)),
            Q("afad:b", 2.5, now.AddDays(-2)),
            Q("afad:c", 3.2, now.AddDays(-9)),
            new Earthquake("usgs:j", "USGS", now.AddDays(-3), 5.6, "mb", 30, 36, 140, "Honshu, Japan", null, null, "JP"),
            Q("afad:old", 6.0, now.AddDays(-20)),
        };
        var report = WeeklyStats.Build(quakes, now);

        Assert.Equal(2, report.Turkiye.Current.Count);
        Assert.Single(report.Turkiye.Previous);
        Assert.Equal(3, report.World.Current.Count);
        Assert.Equal([0, 1, 0, 1, 0, 0], report.Turkiye.BandCounts(true));
        Assert.Equal("usgs:j", report.World.Largest(1)[0].Id);
        var row = Assert.Single(report.Turkiye.ActiveProvinces(10));
        Assert.Equal(("Malatya", 2, 1), (row.Province.Name, row.Current, row.Previous));
        Assert.Equal(14, report.Turkiye.Daily(14, now, t => t).Count);
        Assert.Equal(3, report.Turkiye.Daily(14, now, t => t).Sum(d => d.Count));
    }

    [Fact]
    public async Task Statistics_page_renders_in_both_languages_and_is_in_the_sitemap()
    {
        var feed = _factory.Services.GetRequiredService<QuakeFeed>();
        var store = _factory.Services.GetRequiredService<EarthquakeStore>();
        var now = DateTimeOffset.UtcNow;
        foreach (var q in new[] { Q("afad:st1", 4.7, now.AddHours(-5)), Q("afad:st2", 2.1, now.AddDays(-8)) })
        {
            feed.Apply(q, false);
            store.Upsert(q);
        }

        var client = _factory.CreateClient();
        var response = await client.GetAsync("/istatistik");
        var html = await response.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("<h1>Haftalık deprem istatistikleri</h1>", html);
        Assert.Contains("<link rel=\"canonical\" href=\"https://deprem.example.org/istatistik\"", html);
        Assert.Contains("property=\"og:title\"", html);
        Assert.Contains("href=\"/deprem/afad/st1\"", html);
        Assert.Contains("href=\"/il/malatya\"", html);
        Assert.Contains("Depremler", html);

        var en = await client.GetStringAsync("/en/statistics");
        Assert.Contains("Weekly earthquake statistics", en);
        Assert.Contains("href=\"/en/earthquake/afad/st1\"", en);

        var sitemap = await client.GetStringAsync("/sitemap-pages.xml");
        Assert.Contains("https://deprem.example.org/istatistik", sitemap);
        Assert.Contains("https://deprem.example.org/en/statistics", sitemap);
    }

    [Fact]
    public async Task Event_page_shows_aftershocks_and_fault_data_is_served()
    {
        var feed = _factory.Services.GetRequiredService<QuakeFeed>();
        var store = _factory.Services.GetRequiredService<EarthquakeStore>();
        var now = DateTimeOffset.UtcNow;
        var main = Q("afad:as-main", 5.4, now.AddDays(-3), 37.5, 37.0);
        var after = Q("afad:as-1", 3.8, now.AddDays(-2), 37.6, 37.1);
        foreach (var q in new[] { main, after })
        {
            feed.Apply(q, false);
            store.Upsert(q);
        }

        var client = _factory.CreateClient();
        var html = await client.GetStringAsync("/deprem/afad/as-main");
        Assert.Contains("Artçı depremler", html);
        Assert.Contains("href=\"/deprem/afad/as-1\"", html);
        Assert.Contains("class=\"chart-dot", html);

        var child = await client.GetStringAsync("/en/earthquake/afad/as-1");
        Assert.Contains("may be an aftershock of the M5.4", child);

        var faults = await client.GetAsync("/data/faults-tr.geojson");
        Assert.Equal(HttpStatusCode.OK, faults.StatusCode);
        Assert.Contains("FeatureCollection", await faults.Content.ReadAsStringAsync());
    }
}
