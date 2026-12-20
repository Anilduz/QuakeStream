using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using QuakeStream.Core;
using QuakeStream.Web.Services;

namespace QuakeStream.Web.Tests;

/// <summary>Server-rendered pages and endpoints of the standalone site, end to end over HTTP.</summary>
public sealed class SiteTests : IClassFixture<SiteTests.Factory>
{
    private readonly Factory _factory;

    public SiteTests(Factory factory) => _factory = factory;

    public sealed class Factory : WebApplicationFactory<Program>
    {
        private readonly string _dir = Directory.CreateTempSubdirectory("quakestream-web-").FullName;

        protected override void ConfigureWebHost(IWebHostBuilder builder) =>
            builder
                .UseSetting("QuakeStream:Mode", "Standalone")
                .UseSetting("Storage:Path", Path.Combine(_dir, "test.db"))
                .UseSetting("Site:BaseUrl", "https://deprem.example.org")
                .ConfigureServices(services =>
                {
                    // No polling and no outbound HTTP in tests.
                    services.RemoveAll<IHostedService>();
                });

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try { Directory.Delete(_dir, true); } catch (IOException) { }
        }
    }

    private void Seed(params Earthquake[] quakes)
    {
        var feed = _factory.Services.GetRequiredService<QuakeFeed>();
        var store = _factory.Services.GetRequiredService<EarthquakeStore>();
        foreach (var q in quakes)
        {
            feed.Apply(q, false);
            store.Upsert(q);
        }
    }

    private static Earthquake Quake(string id, double mag = 4.6) =>
        new(id, "AFAD", DateTimeOffset.UtcNow.AddMinutes(-10), mag, "MW", 11, 39.2185, 28.1702, "Sındırgı (Balıkesir)", "Balıkesir");

    [Fact]
    public async Task Event_page_has_share_metadata_and_a_canonical_url()
    {
        Seed(Quake("afad:777"), Quake("afad:778", 3.1));
        var client = _factory.CreateClient();

        var response = await client.GetAsync("/deprem/afad/777");
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("<link rel=\"canonical\" href=\"https://deprem.example.org/deprem/afad/777\"", html);
        Assert.Contains("property=\"og:title\" content=\"M4.6 deprem: Sındırgı (Balıkesir)", html);
        Assert.Contains("property=\"og:image\" content=\"https://deprem.example.org/og-image.png\"", html);
        Assert.Contains("Yakın bölgedeki diğer depremler", html);
        Assert.Contains("/deprem/afad/778", html);
    }

    [Fact]
    public async Task Unknown_event_returns_404()
    {
        var response = await _factory.CreateClient().GetAsync("/deprem/afad/does-not-exist");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Contains("Sayfa bulunamadı", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Privacy_notice_page_is_served()
    {
        var html = await _factory.CreateClient().GetStringAsync("/aydinlatma-metni");
        Assert.Contains("Aydınlatma Metni", html);
        Assert.Contains("açık rıza", html);
    }

    [Fact]
    public async Task Robots_and_sitemap_use_the_configured_base_url()
    {
        Seed(Quake("afad:900", 3.5));
        var client = _factory.CreateClient();

        Assert.Contains("Sitemap: https://deprem.example.org/sitemap.xml", await client.GetStringAsync("/robots.txt"));
        var sitemap = await client.GetStringAsync("/sitemap.xml");
        Assert.Contains("<loc>https://deprem.example.org/deprem/afad/900</loc>", sitemap);
    }

    [Fact]
    public async Task Public_api_rss_and_health_are_available_in_standalone_mode()
    {
        Seed(Quake("afad:901", 5.0));
        var client = _factory.CreateClient();

        Assert.Contains("afad:901", await client.GetStringAsync("/api/quakes?minMagnitude=5"));
        Assert.Contains("https://deprem.example.org/deprem/afad/901", await client.GetStringAsync("/feed.xml"));
        Assert.Contains("\"storage\"", await client.GetStringAsync("/healthz"));
        Assert.Contains("/api/quakes", await client.GetStringAsync("/openapi/v1.json"));
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/quakes/nope")).StatusCode);
    }

    [Fact]
    public async Task Unknown_page_shows_friendly_404()
    {
        var response = await _factory.CreateClient().GetAsync("/boyle-bir-sayfa-yok");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Contains("Sayfa bulunamadı", await response.Content.ReadAsStringAsync());
    }
}
