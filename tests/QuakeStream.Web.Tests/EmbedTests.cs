using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using QuakeStream.Core;
using QuakeStream.Web.Admin;
using QuakeStream.Web.Services;

namespace QuakeStream.Web.Tests;

/// <summary>Embeddable widgets, the generator page, open API headers and share images.</summary>
public sealed class EmbedTests : IClassFixture<EmbedTests.Factory>
{
    private readonly Factory _factory;

    public EmbedTests(Factory factory) => _factory = factory;

    public sealed class Factory : WebApplicationFactory<Program>
    {
        private readonly string _dir = Directory.CreateTempSubdirectory("quakestream-embed-").FullName;

        protected override void ConfigureWebHost(IWebHostBuilder builder) =>
            builder
                .UseSetting("QuakeStream:Mode", "Standalone")
                .UseSetting("Storage:Path", Path.Combine(_dir, "test.db"))
                .UseSetting("Site:BaseUrl", "https://deprem.example.org")
                .ConfigureServices(services => services.RemoveAll<IHostedService>());

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try { Directory.Delete(_dir, true); } catch (IOException) { }
        }
    }

    internal static void Seed(IServiceProvider services, params Earthquake[] quakes)
    {
        var feed = services.GetRequiredService<QuakeFeed>();
        var store = services.GetRequiredService<EarthquakeStore>();
        foreach (var q in quakes)
        {
            feed.Apply(q, false);
            store.Upsert(q);
        }
    }

    internal static Earthquake Quake(string id, double mag = 4.6, string place = "Sındırgı (Balıkesir)", string? province = "Balıkesir", string country = "TR") =>
        new(id, "AFAD", DateTimeOffset.UtcNow.AddMinutes(-10), mag, "MW", 11, 39.2185, 28.1702, place, province, null, country);

    [Theory]
    [InlineData("/embed/son-depremler?count=5&min=3")]
    [InlineData("/embed/harita?region=world&theme=dark&lang=en")]
    public async Task Widgets_can_be_framed_anywhere_and_load_no_analytics_or_service_worker(string url)
    {
        Seed(_factory.Services, Quake("afad:e1"), Quake("afad:e2", 2.1, "Bornova (İzmir)", "İzmir"));
        // Analytics is configured for the site: the widgets must still not carry it.
        await _factory.Services.GetRequiredService<AnalyticsSettings>().SaveAsync(new AnalyticsState("GTM-TEST123", null, null, null));
        var client = _factory.CreateClient();

        var response = await client.GetAsync(url);
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        var csp = Assert.Single(response.Headers.GetValues("Content-Security-Policy"));
        Assert.Contains("frame-ancestors *", csp);
        Assert.False(response.Headers.Contains("X-Frame-Options"));
        Assert.False(response.Headers.Contains("Set-Cookie"));
        Assert.Contains("max-age=60", response.Headers.CacheControl?.ToString());
        foreach (var banned in new[] { "qs-gtm", "GTM-TEST123", "googletagmanager", "consent.js", "sw.js", "serviceWorker", "blazor.web.js", "manifest.webmanifest" })
        {
            Assert.DoesNotContain(banned, html);
        }

        Assert.Contains("target=\"_blank\" rel=\"noopener\"", html);
        Assert.Contains("AFAD", html);
        Assert.Contains("afad:e1", html); // first view rendered on the server
        Assert.Contains("/js/embed.js", html);

        // The same site's own pages keep their analytics; only the widgets are excluded.
        Assert.Contains("qs-gtm", await client.GetStringAsync("/gomulebilir"));
    }

    [Fact]
    public async Task List_widget_applies_its_filters_and_language()
    {
        Seed(_factory.Services, Quake("afad:f1", 4.2), Quake("afad:f2", 1.2, "Küçük (Balıkesir)"), Quake("afad:f3", 3.3, "Bornova (İzmir)", "İzmir"));
        var client = _factory.CreateClient();

        var tr = await client.GetStringAsync("/embed/son-depremler?min=2&province=balikesir&count=500");
        Assert.Contains(">Depremler ↗</a>", tr);
        Assert.Contains("https://deprem.example.org/deprem/afad/f1", tr);
        Assert.DoesNotContain("/deprem/afad/f2", tr); // below the minimum magnitude
        Assert.DoesNotContain("/deprem/afad/f3", tr); // another province
        Assert.Contains("province=balikesir", tr);
        Assert.Contains("limit=50", tr); // count is capped at 50

        var en = await client.GetStringAsync("/embed/son-depremler?lang=en");
        Assert.Contains("<html lang=\"en\"", en);
        Assert.Contains(">QuakeStream ↗</a>", en);
        Assert.Contains("https://deprem.example.org/en/earthquake/afad/f1", en);
    }

    [Fact]
    public async Task Generator_page_is_public_in_both_languages_and_in_the_sitemap()
    {
        var client = _factory.CreateClient();

        var tr = await client.GetStringAsync("/gomulebilir");
        Assert.Contains("Sitenize ekleyin", tr);
        Assert.Contains("/embed/son-depremler?", tr);
        Assert.Contains("GET /api/quakes", tr);
        Assert.Contains("erken uyarı sistemi değildir", tr);

        var en = await client.GetStringAsync("/en/embed");
        Assert.Contains("Embed on your site", en);
        Assert.Contains("not an early-warning system", en);
        Assert.Contains("429 Too Many Requests", en);

        var sitemap = await client.GetStringAsync("/sitemap-pages.xml");
        Assert.Contains("https://deprem.example.org/gomulebilir", sitemap);
        Assert.Contains("https://deprem.example.org/en/embed", sitemap);
    }

    [Fact]
    public async Task Open_api_allows_any_origin()
    {
        Seed(_factory.Services, Quake("afad:c1"));
        var client = _factory.CreateClient();

        foreach (var url in new[] { "/api/quakes?limit=1", "/api/quakes.geojson?limit=1", "/feed.xml" })
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Add("Origin", "https://news.example.com");
            var response = await client.SendAsync(request);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("*", Assert.Single(response.Headers.GetValues("Access-Control-Allow-Origin")));
        }
    }

    [Fact]
    public async Task Share_image_is_a_1200x630_png_and_the_event_page_points_to_it()
    {
        Seed(_factory.Services, Quake("afad:og1", 5.1, "Pazarcık (Kahramanmaraş)", "Kahramanmaraş"));
        var client = _factory.CreateClient();

        foreach (var url in new[] { "/og/afad/og1.png", "/og/afad/og1.png?lang=en" })
        {
            var response = await client.GetAsync(url);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("image/png", response.Content.Headers.ContentType?.MediaType);
            var bytes = await response.Content.ReadAsByteArrayAsync();
            Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, bytes[..4]);
            // IHDR: width and height, big-endian, at bytes 16-23.
            Assert.Equal(1200, (bytes[16] << 24) | (bytes[17] << 16) | (bytes[18] << 8) | bytes[19]);
            Assert.Equal(630, (bytes[20] << 24) | (bytes[21] << 16) | (bytes[22] << 8) | bytes[23]);
        }

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/og/afad/does-not-exist.png")).StatusCode);

        var page = await client.GetStringAsync("/deprem/afad/og1");
        Assert.Contains("property=\"og:image\" content=\"https://deprem.example.org/og/afad/og1.png\"", page);
        Assert.Contains("name=\"twitter:image\" content=\"https://deprem.example.org/og/afad/og1.png\"", page);
        var en = await client.GetStringAsync("/en/earthquake/afad/og1");
        Assert.Contains("property=\"og:image\" content=\"https://deprem.example.org/og/afad/og1.png?lang=en\"", en);
    }
}

/// <summary>The per-client API limit, with a tiny limit so the test stays fast.</summary>
public sealed class ApiRateLimitTests : IClassFixture<ApiRateLimitTests.Factory>
{
    private readonly Factory _factory;

    public ApiRateLimitTests(Factory factory) => _factory = factory;

    public sealed class Factory : WebApplicationFactory<Program>
    {
        private readonly string _dir = Directory.CreateTempSubdirectory("quakestream-ratelimit-").FullName;

        protected override void ConfigureWebHost(IWebHostBuilder builder) =>
            builder
                .UseSetting("QuakeStream:Mode", "Standalone")
                .UseSetting("Storage:Path", Path.Combine(_dir, "test.db"))
                .UseSetting("Site:BaseUrl", "https://deprem.example.org")
                .UseSetting("PublicApi:PermitLimit", "3")
                .UseSetting("PublicApi:WindowSeconds", "60")
                .ConfigureServices(services => services.RemoveAll<IHostedService>());

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try { Directory.Delete(_dir, true); } catch (IOException) { }
        }
    }

    [Fact]
    public async Task Too_many_api_requests_get_429_with_retry_after_while_other_endpoints_keep_working()
    {
        var client = _factory.CreateClient();
        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/quakes?limit={i + 1}")).StatusCode);
        }

        var limited = await client.GetAsync("/api/quakes?limit=9");
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        var retry = Assert.Single(limited.Headers.GetValues("Retry-After"));
        Assert.InRange(int.Parse(retry, System.Globalization.CultureInfo.InvariantCulture), 1, 60);

        // Not rate limited: the push key, health and the site's own pages.
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/healthz")).StatusCode);
        Assert.NotEqual(HttpStatusCode.TooManyRequests, (await client.GetAsync("/api/push/key")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/gomulebilir")).StatusCode);
    }
}
