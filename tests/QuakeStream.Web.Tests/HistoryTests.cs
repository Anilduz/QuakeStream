using System.Net;
using Microsoft.Extensions.DependencyInjection;
using QuakeStream.Core;
using QuakeStream.Web.Services;
using QuakeStream.Web.Services.History;

namespace QuakeStream.Web.Tests;

/// <summary>Fault-system and historic-earthquake pages, their data tables and the fault geometry.</summary>
public sealed class HistoryTests : IClassFixture<SiteTests.Factory>
{
    private readonly SiteTests.Factory _factory;

    public HistoryTests(SiteTests.Factory factory) => _factory = factory;

    [Fact]
    public void Every_historic_quake_has_sources_valid_coordinates_and_known_faults_and_provinces()
    {
        Assert.True(HistoricQuakes.All.Count >= 24);
        Assert.Equal(HistoricQuakes.All.Count, HistoricQuakes.All.Select(q => q.Slug).Distinct().Count());
        foreach (var q in HistoricQuakes.All)
        {
            Assert.NotEmpty(q.Sources);
            Assert.All(q.Sources, s => Assert.False(string.IsNullOrWhiteSpace(s.Title)));
            Assert.All(q.Sources.Where(s => s.Url is not null), s => Assert.StartsWith("https://", s.Url));
            // Türkiye and its coastal waters.
            Assert.InRange(q.Latitude, 35.5, 42.5);
            Assert.InRange(q.Longitude, 25.5, 45.0);
            Assert.InRange(q.Year, 1900, 2026);
            Assert.InRange(q.Magnitude, 5.5, 8.5);
            Assert.InRange((q.Utc.Date - q.LocalDate.ToDateTime(TimeOnly.MinValue)).TotalDays, -1, 0);
            Assert.False(string.IsNullOrWhiteSpace(q.Deaths.Tr));
            Assert.False(string.IsNullOrWhiteSpace(q.Deaths.En));
            Assert.All(q.Faults, slug => Assert.NotNull(FaultSystems.Find(slug)));
            Assert.All(q.Provinces, name => Assert.Equal(name, Provinces.Find(name)?.Name));
            Assert.NotEmpty(q.Provinces);
        }

        Assert.Equal(HistoricQuakes.All.OrderBy(q => q.Utc).Select(q => q.Slug), HistoricQuakes.All.Select(q => q.Slug));
    }

    [Fact]
    public void Every_fault_system_has_sources_a_closed_area_and_traces()
    {
        Assert.Equal(10, FaultSystems.All.Count);
        var traces = FaultGeometry.Parse(File.ReadAllText(FindWebRoot("data/faults-tr.geojson")));
        Assert.True(traces.Count > 500);
        foreach (var f in FaultSystems.All)
        {
            Assert.NotEmpty(f.Sources);
            Assert.True(f.Area.Length >= 3);
            Assert.All(f.Area, p => { Assert.InRange(p.Lat, 33, 43); Assert.InRange(p.Lon, 24, 46); });
            Assert.All(f.Provinces, name => Assert.Equal(name, Provinces.Find(name)?.Name));
            Assert.NotEmpty(FaultGeometry.Select(traces, f.Area));
            // 150–300 words in English; Turkish needs fewer words for the same text.
            Assert.InRange(f.Body.Sum(b => b.En.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length), 145, 300);
            Assert.InRange(f.Body.Sum(b => b.Tr.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length), 100, 300);
        }
    }

    [Fact]
    public void Point_to_polyline_distance()
    {
        // A west–east line along 40°N from 30°E to 31°E.
        (double Lon, double Lat)[] line = [(30.0, 40.0), (30.5, 40.0), (31.0, 40.0)];

        // 0.1° north of the middle: about 11.1 km.
        Assert.InRange(FaultGeometry.DistanceToPolylineKm(40.1, 30.5, line), 11.0, 11.3);
        // On the line.
        Assert.InRange(FaultGeometry.DistanceToPolylineKm(40.0, 30.25, line), 0, 0.01);
        // Beyond the east end: distance to the end point, 0.1° of longitude at 40°N ≈ 8.5 km.
        Assert.InRange(FaultGeometry.DistanceToPolylineKm(40.0, 31.1, line), 8.4, 8.6);
        // Agrees with the haversine distance to the nearest vertex.
        var h = QuakeStream.Core.Querying.Geo.DistanceKm(40.3, 31.2, 40.0, 31.0);
        Assert.InRange(FaultGeometry.DistanceToPolylineKm(40.3, 31.2, line), h * 0.99, h * 1.01);

        Assert.True(FaultGeometry.Inside([(0, 0), (2, 0), (2, 2), (0, 2)], 1, 1));
        Assert.False(FaultGeometry.Inside([(0, 0), (2, 0), (2, 2), (0, 2)], 3, 1));
        Assert.Equal(double.PositiveInfinity, FaultGeometry.DistanceToPolylineKm(40, 30, []));
    }

    [Fact]
    public void Near_keeps_only_quakes_close_to_the_traces()
    {
        var trace = new FaultGeometry.Trace([(30.0, 40.0), (31.0, 40.0)], "Dextral");
        var now = DateTimeOffset.UtcNow;
        Earthquake Q(string id, double lat, double lon, int minutes) => new(id, "AFAD", now.AddMinutes(-minutes), 3.0, "ML", 7, lat, lon, "Test", null, null, "TR");
        var near = FaultGeometry.Near([Q("a", 40.1, 30.5, 10), Q("b", 40.5, 30.5, 5), Q("c", 39.9, 30.9, 1)], [trace], 30);
        Assert.Equal(["c", "a"], near.Select(x => x.Quake.Id));
    }

    [Fact]
    public async Task Index_and_detail_pages_render_in_both_languages()
    {
        var feed = _factory.Services.GetRequiredService<QuakeFeed>();
        var store = _factory.Services.GetRequiredService<EarthquakeStore>();
        // Close to the North Anatolian Fault near Düzce.
        var q = new Earthquake("afad:hist1", "AFAD", DateTimeOffset.UtcNow.AddHours(-3), 3.4, "ML", 9, 40.8, 31.2, "Merkez (Düzce)", "Düzce", null, "TR");
        feed.Apply(q, false);
        store.Upsert(q);

        var client = _factory.CreateClient();

        var faults = await client.GetStringAsync("/fay-hatlari");
        Assert.Contains("<h1>Fay hatları</h1>", faults);
        Assert.Contains("href=\"/fay-hatlari/kuzey-anadolu-fay-zonu\"", faults);
        Assert.Contains("href=\"/tarihi-depremler\"", faults);
        Assert.Contains("rel=\"canonical\" href=\"https://deprem.example.org/fay-hatlari\"", faults);

        var faultsEn = await client.GetStringAsync("/en/faults");
        Assert.Contains("North Anatolian Fault Zone", faultsEn);
        Assert.Contains("href=\"/en/faults/dogu-anadolu-fay-zonu\"", faultsEn);

        var naf = await client.GetAsync("/fay-hatlari/kuzey-anadolu-fay-zonu");
        var nafHtml = await naf.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, naf.StatusCode);
        Assert.Contains("Kuzey Anadolu Fay Zonu", nafHtml);
        Assert.Contains("Kaynaklar", nafHtml);
        Assert.Contains("href=\"/deprem/afad/hist1\"", nafHtml);
        Assert.Contains("href=\"/tarihi-depremler/1999-golcuk\"", nafHtml);
        Assert.Contains("href=\"/il/duzce\"", nafHtml);
        Assert.Contains("id=\"history-map\"", nafHtml);
        Assert.Contains("AFAD", nafHtml);

        var nafEn = await client.GetStringAsync("/en/faults/kuzey-anadolu-fay-zonu");
        Assert.Contains("Right-lateral strike-slip", nafEn);
        Assert.Contains("href=\"/en/earthquake/afad/hist1\"", nafEn);
        Assert.Contains("Sources", nafEn);

        var history = await client.GetStringAsync("/tarihi-depremler");
        Assert.Contains("<h1>Tarihi depremler</h1>", history);
        Assert.Matches("1990(&#x27;|')lar", history);
        Assert.Contains("href=\"/tarihi-depremler/2023-kahramanmaras-pazarcik\"", history);
        Assert.Contains("href=\"/fay-hatlari\"", history);

        var historyEn = await client.GetStringAsync("/en/historic-earthquakes");
        Assert.Contains("Historic earthquakes", historyEn);
        Assert.Contains("1990s", historyEn);

        var golcuk = await client.GetAsync("/tarihi-depremler/1999-golcuk");
        var golcukHtml = await golcuk.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, golcuk.StatusCode);
        Assert.Contains("\"@type\":\"Event\"", golcukHtml);
        Assert.Contains("\"startDate\":\"1999-08-17T00:01Z\"", golcukHtml);
        Assert.Contains("href=\"/fay-hatlari/kuzey-anadolu-fay-zonu\"", golcukHtml);
        Assert.Contains("href=\"/il/kocaeli\"", golcukHtml);
        Assert.Contains("Kaynaklar", golcukHtml);
        Assert.Contains("Resmî bilgi kaynağı AFAD", golcukHtml);

        var golcukEn = await client.GetStringAsync("/en/historic-earthquakes/1999-golcuk");
        Assert.Contains("Gölcük (İzmit) earthquake", golcukEn);
        Assert.Contains("href=\"/en/province/kocaeli\"", golcukEn);

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/tarihi-depremler/yok-boyle-deprem")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/en/faults/no-such-fault")).StatusCode);
    }

    [Fact]
    public async Task Every_detail_page_renders()
    {
        var client = _factory.CreateClient();
        foreach (var f in FaultSystems.All)
        {
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(FaultSystems.PagePath(f, "en"))).StatusCode);
        }

        foreach (var q in HistoricQuakes.All)
        {
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(HistoricQuakes.PagePath(q, "tr"))).StatusCode);
        }
    }

    [Fact]
    public async Task Province_page_lists_historic_quakes_and_sitemap_has_the_pages()
    {
        var feed = _factory.Services.GetRequiredService<QuakeFeed>();
        var q = new Earthquake("afad:hist2", "AFAD", DateTimeOffset.UtcNow.AddHours(-1), 3.1, "ML", 7, 40.76, 29.9, "İzmit (Kocaeli)", "Kocaeli", null, "TR");
        feed.Apply(q, false);
        _factory.Services.GetRequiredService<EarthquakeStore>().Upsert(q);

        var client = _factory.CreateClient();
        var html = await client.GetStringAsync("/il/kocaeli");
        Assert.Contains("Bu ildeki tarihi depremler", html);
        Assert.Contains("href=\"/tarihi-depremler/1999-golcuk\"", html);

        var home = await client.GetStringAsync("/");
        Assert.Contains("href=\"/tarihi-depremler\"", home);

        var sitemap = await client.GetStringAsync("/sitemap-pages.xml");
        Assert.Contains("https://deprem.example.org/fay-hatlari/ana-marmara-fayi", sitemap);
        Assert.Contains("https://deprem.example.org/en/historic-earthquakes/1939-erzincan", sitemap);
        Assert.Contains("https://deprem.example.org/tarihi-depremler", sitemap);
    }

    private static string FindWebRoot(string relative)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "src", "QuakeStream.Web", "wwwroot", relative);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new FileNotFoundException(relative);
    }
}
