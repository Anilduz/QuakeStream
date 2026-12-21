using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using QuakeStream.Core;
using QuakeStream.Core.Storage;
using QuakeStream.Web.Services;
using QuakeStream.Web.Services.Archive;

namespace QuakeStream.Web.Tests;

/// <summary>Permanent pages for significant earthquakes: rule, slugs, redirects, sitemaps and IndexNow.</summary>
public sealed partial class ArchiveTests : IClassFixture<ArchiveTests.Factory>
{
    private readonly Factory _factory;

    public ArchiveTests(Factory factory) => _factory = factory;

    public sealed class Factory : WebApplicationFactory<Program>
    {
        private readonly string _dir = Directory.CreateTempSubdirectory("quakestream-archive-").FullName;

        protected override void ConfigureWebHost(IWebHostBuilder builder) =>
            builder
                .UseSetting("QuakeStream:Mode", "Standalone")
                .UseSetting("Storage:Path", Path.Combine(_dir, "test.db"))
                .UseSetting("Site:BaseUrl", "https://deprem.example.org")
                .UseSetting("Admin:Username", AdminUser)
                .UseSetting("Admin:Password", AdminPassword)
                .ConfigureServices(services => services.RemoveAll<IHostedService>());

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try { Directory.Delete(_dir, true); } catch (IOException) { }
        }
    }

    // 21:30 UTC on 20 December is 00:30 on 21 December in Türkiye: the slug carries the Turkish date.
    private static readonly DateTimeOffset LateEvening = new(2026, 12, 20, 21, 30, 0, TimeSpan.Zero);

    private static Earthquake Afad(string id, double mag, DateTimeOffset? at = null, double lat = 38.30, double lon = 38.25) =>
        new($"afad:{id}", "AFAD", at ?? LateEvening, mag, "MW", 7.2, lat, lon, "Yeşilyurt (Malatya)", "Malatya", "Yeşilyurt", "TR");

    private static Earthquake Kandilli(DateTimeOffset at, double mag, double lat = 38.31, double lon = 38.26) =>
        new($"kandilli:{at:yyyyMMddHHmmss}-{Math.Round(lat * 100)}-{Math.Round(lon * 100)}", "Kandilli", at.AddSeconds(4), mag, "ML", 5.0, lat, lon,
            "KALE-YESILYURT (MALATYA)", "MALATYA", null, "TR");

    private static Earthquake Usgs(string id, double mag, DateTimeOffset at, double lat, double lon, string place, string? country) =>
        new($"usgs:{id}", "USGS", at, mag, "mww", 10, lat, lon, place, null, null, country);

    private sealed class TestDb : IDisposable
    {
        private readonly string _dir = Directory.CreateTempSubdirectory("quakestream-archive-unit-").FullName;
        public QuakeDatabase Database => new(Path.Combine(_dir, "a.db"));

        public QuakeArchive Archive() =>
            new(Database, Options.Create(new ArchiveOptions()), TimeProvider.System, NullLogger<QuakeArchive>.Instance);

        public void Dispose()
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try { Directory.Delete(_dir, true); } catch (IOException) { }
        }
    }

    [Fact]
    public async Task Rule_keeps_region_M4_and_world_M6()
    {
        using var db = new TestDb();
        var archive = db.Archive();
        var at = LateEvening.AddDays(-3);

        Assert.NotNull(await archive.ArchiveAsync(Afad("1", 4.0, at)));
        Assert.Null(await archive.ArchiveAsync(Afad("2", 3.9, at.AddHours(1))));
        // Crete is "nearby" (inside the region box); Japan is not.
        Assert.NotNull(await archive.ArchiveAsync(Usgs("crete", 4.3, at.AddHours(2), 35.3, 25.6, "15 km S of Crete, Greece", "GR")));
        Assert.Null(await archive.ArchiveAsync(Usgs("jp1", 5.9, at.AddHours(3), 36.1, 140.1, "Honshu, Japan", "JP")));
        var japan = await archive.ArchiveAsync(Usgs("jp2", 6.4, at.AddHours(4), 36.1, 140.1, "Honshu, Japan", "JP"));

        Assert.NotNull(japan);
        Assert.Equal("2026-12-18-japonya-6-4", japan.Entry.Slug);
        Assert.Equal(3, (await archive.ListAsync()).Total);
    }

    [Fact]
    public void Slug_folds_turkish_letters_and_uses_turkish_date()
    {
        Assert.Equal("2026-12-21-malatya-yesilyurt-4-8", ArchiveSlug.For(Afad("1", 4.8)));
        Assert.Equal("2026-12-21-kahramanmaras-pazarcik-7-7",
            ArchiveSlug.For(Afad("2", 7.7) with { Province = "Kahramanmaraş", District = "Pazarcık", Location = "Pazarcık (Kahramanmaraş)" }));
        // Kandilli: upper-case ASCII, nearest village first.
        Assert.Equal("2026-12-21-malatya-yesilyurt-4-6", ArchiveSlug.For(Kandilli(LateEvening, 4.6)));
        Assert.Equal("2026-12-21-ege-denizi-4-1", ArchiveSlug.For(new Earthquake("afad:3", "AFAD", LateEvening, 4.1, "ML", 10, 38.5, 26.0, "Ege Denizi")));
        Assert.True(ArchiveSlug.IsVariantOf("2026-12-21-malatya-4-8-2", "2026-12-21-malatya-4-8"));
        Assert.False(ArchiveSlug.IsVariantOf("2026-12-21-malatya-4-8", "2026-12-21-malatya-4-9"));
    }

    [Fact]
    public async Task Same_event_from_three_agencies_is_one_entry_and_prefers_afad()
    {
        using var db = new TestDb();
        var archive = db.Archive();

        var first = await archive.ArchiveAsync(Kandilli(LateEvening, 4.6));
        var afad = await archive.ArchiveAsync(Afad("500", 4.8));
        var usgs = await archive.ArchiveAsync(Usgs("us1", 4.9, LateEvening.AddSeconds(10), 38.28, 38.2, "5 km N of Yeşilyurt, Turkey", "TR"));

        Assert.True(first!.Created);
        Assert.NotNull(afad);
        Assert.False(afad.Created);
        Assert.Equal("afad:500", afad.Entry.Quake.Id);
        Assert.Equal("2026-12-21-malatya-yesilyurt-4-8", afad.Entry.Slug);
        Assert.Equal("2026-12-21-malatya-yesilyurt-4-6", afad.PreviousSlug);
        Assert.Null(usgs);

        Assert.Equal(1, (await archive.ListAsync()).Total);
        foreach (var id in new[] { first.Entry.Quake.Id, "afad:500", "usgs:us1" })
        {
            Assert.Equal(afad.Entry.Id, (await archive.FindByQuakeIdAsync(id))!.Id);
        }

        // A second, unrelated event the same day with the same name gets a numbered slug.
        var other = await archive.ArchiveAsync(Afad("501", 4.8, LateEvening.AddHours(5)));
        Assert.Equal("2026-12-21-malatya-yesilyurt-4-8-2", other!.Entry.Slug);
    }

    [Fact]
    public async Task Magnitude_revision_moves_the_slug_and_keeps_the_old_one()
    {
        using var db = new TestDb();
        var archive = db.Archive();
        await archive.ArchiveAsync(Afad("600", 4.8));

        var revised = await archive.ArchiveAsync(Afad("600", 5.0));

        Assert.True(revised!.MagnitudeChanged);
        Assert.Equal("2026-12-21-malatya-yesilyurt-5-0", revised.Entry.Slug);
        Assert.Equal("2026-12-21-malatya-yesilyurt-5-0", (await archive.FindBySlugAsync("2026-12-21-malatya-yesilyurt-4-8"))!.Slug);
        Assert.Null(await archive.ArchiveAsync(Afad("600", 5.0)));

        // Revised back: the old slug belongs to this entry, so it is reused rather than numbered.
        Assert.Equal("2026-12-21-malatya-yesilyurt-4-8", (await archive.ArchiveAsync(Afad("600", 4.8)))!.Entry.Slug);
    }

    [Fact]
    public async Task Archived_event_outlives_the_history_window_and_pruning()
    {
        // The event is in neither the live feed nor the quakes table (as after the 30-day window or a prune):
        // the archive's own copy still serves the page.
        var archive = _factory.Services.GetRequiredService<QuakeArchive>();
        var repository = _factory.Services.GetRequiredService<IQuakeRepository>();
        var old = Afad("700", 5.2, new DateTimeOffset(2025, 3, 2, 10, 0, 0, TimeSpan.Zero));
        await repository.InitializeAsync(CancellationToken.None);
        await repository.UpsertAsync([old], CancellationToken.None);
        await archive.ArchiveAsync(old);

        // Prune the history row, whatever the retention policy: the archive keeps its own copy.
        await using (var c = new Microsoft.Data.Sqlite.SqliteConnection(_factory.Services.GetRequiredService<QuakeDatabase>().ConnectionString))
        {
            await c.OpenAsync();
            await using var cmd = c.CreateCommand();
            cmd.CommandText = "DELETE FROM quakes WHERE occurred_at < $cutoff";
            cmd.Parameters.AddWithValue("$cutoff", DateTimeOffset.UtcNow.AddDays(-30).ToUnixTimeMilliseconds());
            Assert.Equal(1, await cmd.ExecuteNonQueryAsync());
        }

        Assert.Null(_factory.Services.GetRequiredService<QuakeFeed>().Find(old.Id));
        Assert.Null(await repository.FindAsync(old.Id, CancellationToken.None));

        var response = await _factory.CreateClient().GetAsync("/deprem/2025-03-02-malatya-yesilyurt-5-2");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Slug_page_has_title_canonical_hreflang_and_event_json_ld()
    {
        var archive = _factory.Services.GetRequiredService<QuakeArchive>();
        await archive.ArchiveAsync(Afad("800", 4.7, new DateTimeOffset(2026, 11, 3, 12, 0, 0, TimeSpan.Zero)));
        var client = _factory.CreateClient();

        var html = await client.GetStringAsync("/deprem/2026-11-03-malatya-yesilyurt-4-7");

        Assert.Contains("<title>3 Kasım 2026 Malatya depremi: M4.7, Yeşilyurt · Depremler</title>", html);
        Assert.Contains("<link rel=\"canonical\" href=\"https://deprem.example.org/deprem/2026-11-03-malatya-yesilyurt-4-7\"", html);
        Assert.Contains("hreflang=\"en\" href=\"https://deprem.example.org/en/earthquake/2026-11-03-malatya-yesilyurt-4-7\"", html);
        Assert.Contains("15:00 TSİ", html);
        Assert.Contains("7.2 km derinlikte", html);
        Assert.Contains("Kaynak: AFAD", html);

        var start = html.IndexOf("<script type=\"application/ld+json\">", StringComparison.Ordinal) + "<script type=\"application/ld+json\">".Length;
        using var json = JsonDocument.Parse(html[start..html.IndexOf("</script>", start, StringComparison.Ordinal)]);
        var ev = json.RootElement.GetProperty("@graph")[0];
        Assert.Equal("Event", ev.GetProperty("@type").GetString());
        Assert.Equal("2026-11-03T12:00:00Z", ev.GetProperty("startDate").GetString());
        Assert.Equal(38.3, ev.GetProperty("location").GetProperty("geo").GetProperty("latitude").GetDouble());
        Assert.Equal("Malatya", ev.GetProperty("location").GetProperty("address").GetProperty("addressRegion").GetString());

        var en = await client.GetStringAsync("/en/earthquake/2026-11-03-malatya-yesilyurt-4-7");
        Assert.Contains("<title>Malatya earthquake, 3 November 2026: M4.7, Yeşilyurt · QuakeStream</title>", en);
    }

    [Fact]
    public async Task Old_addresses_redirect_permanently_to_the_slug_page()
    {
        var archive = _factory.Services.GetRequiredService<QuakeArchive>();
        var at = new DateTimeOffset(2026, 10, 5, 8, 0, 0, TimeSpan.Zero);
        await archive.ArchiveAsync(Afad("900", 4.4, at));
        await archive.ArchiveAsync(Afad("900", 4.5, at));
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        async Task AssertRedirect(string from, string to)
        {
            var r = await client.GetAsync(from);
            Assert.Equal(HttpStatusCode.MovedPermanently, r.StatusCode);
            Assert.Equal(to, r.Headers.Location?.OriginalString);
        }

        await AssertRedirect("/deprem/afad/900", "/deprem/2026-10-05-malatya-yesilyurt-4-5");
        await AssertRedirect("/en/earthquake/afad/900", "/en/earthquake/2026-10-05-malatya-yesilyurt-4-5");
        await AssertRedirect("/deprem/2026-10-05-malatya-yesilyurt-4-4", "/deprem/2026-10-05-malatya-yesilyurt-4-5");
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/deprem/2026-10-05-malatya-yesilyurt-4-5")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/deprem/2026-10-05-nowhere-9-9")).StatusCode);

        // Small events keep the provider page.
        var small = Afad("901", 2.1, DateTimeOffset.UtcNow.AddMinutes(-5));
        _factory.Services.GetRequiredService<QuakeFeed>().Apply(small, false);
        _factory.Services.GetRequiredService<EarthquakeStore>().Upsert(small);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/deprem/afad/901")).StatusCode);
    }

    [Fact]
    public async Task Sitemap_is_an_index_of_pages_and_yearly_quake_files()
    {
        var archive = _factory.Services.GetRequiredService<QuakeArchive>();
        var recent = Afad("950", 4.9, DateTimeOffset.UtcNow.AddHours(-2));
        await archive.ArchiveAsync(recent);
        _factory.Services.GetRequiredService<QuakeFeed>().Apply(recent, false);
        _factory.Services.GetRequiredService<EarthquakeStore>().Upsert(recent);
        var entry = (await archive.FindByQuakeIdAsync("afad:950"))!;
        var client = _factory.CreateClient();

        var index = await client.GetStringAsync("/sitemap.xml");
        Assert.Contains("<sitemapindex", index);
        Assert.Contains("<loc>https://deprem.example.org/sitemap-pages.xml</loc>", index);
        Assert.Contains($"<loc>https://deprem.example.org/sitemap-quakes-{entry.Year}.xml</loc>", index);
        Assert.Contains("<lastmod>", index);

        var year = await client.GetStringAsync($"/sitemap-quakes-{entry.Year}.xml");
        Assert.Contains($"<loc>https://deprem.example.org/deprem/{entry.Slug}</loc>", year);
        Assert.Contains($"<loc>https://deprem.example.org/en/earthquake/{entry.Slug}</loc>", year);
        Assert.Contains($"<loc>https://deprem.example.org/deprem-arsivi/{entry.Year}/{entry.Month:00}</loc>", year);

        // The provider address redirects now, so the pages sitemap leaves it out.
        var pages = await client.GetStringAsync("/sitemap-pages.xml");
        Assert.DoesNotContain("/deprem/afad/950<", pages);
        Assert.Contains("<loc>https://deprem.example.org/deprem-arsivi</loc>", pages);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/sitemap-quakes-1901.xml")).StatusCode);
        Assert.Contains("Sitemap: https://deprem.example.org/sitemap.xml", await client.GetStringAsync("/robots.txt"));
    }

    [Fact]
    public async Task Archive_listings_and_province_page_link_to_slug_pages()
    {
        var archive = _factory.Services.GetRequiredService<QuakeArchive>();
        await archive.ArchiveAsync(Afad("990", 4.3, new DateTimeOffset(2026, 9, 9, 9, 0, 0, TimeSpan.Zero)));
        var client = _factory.CreateClient();

        Assert.Contains("/deprem-arsivi/2026", await client.GetStringAsync("/deprem-arsivi"));
        Assert.Contains("/deprem-arsivi/2026/09", await client.GetStringAsync("/deprem-arsivi/2026"));
        var month = await client.GetStringAsync("/deprem-arsivi/2026/09");
        Assert.Contains("Eylül 2026 depremleri", month);
        Assert.Contains("/deprem/2026-09-09-malatya-yesilyurt-4-3", month);
        Assert.Contains("/en/earthquake/2026-09-09-malatya-yesilyurt-4-3", await client.GetStringAsync("/en/earthquake-archive/2026/09"));
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/deprem-arsivi/1999/01")).StatusCode);

        var province = await client.GetStringAsync("/il/malatya");
        Assert.Contains("Bu ildeki önemli depremler", province);
        Assert.Contains("/deprem/2026-09-09-malatya-yesilyurt-4-3", province);
        Assert.Contains("href=\"/deprem-arsivi\"", await client.GetStringAsync("/"));
    }

    [Fact]
    public async Task IndexNow_key_file_is_served()
    {
        var key = (await _factory.Services.GetRequiredService<IndexNowStore>().GetAsync()).Key;
        var client = _factory.CreateClient();

        Assert.Matches("^[0-9a-f]{32}$", key);
        Assert.Equal(key, await client.GetStringAsync($"/{key}.txt"));
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/0123456789abcdef0123456789abcdef.txt")).StatusCode);
        // Generated once: the same key after a reload from the settings table.
        var again = new IndexNowStore(_factory.Services.GetRequiredService<QuakeDatabase>(), NullLogger<IndexNowStore>.Instance);
        Assert.Equal(key, (await again.GetAsync()).Key);
    }

    private const string AdminUser = "yonetici";
    private const string AdminPassword = "test-sifresi-12345";

    [GeneratedRegex("name=\"__RequestVerificationToken\" value=\"([^\"]+)\"")]
    private static partial Regex TokenRegex();

    [Fact]
    public async Task Admin_page_shows_the_key_and_switches_indexnow_off_and_on()
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        var login = TokenRegex().Match(await client.GetStringAsync("/cms/giris")).Groups[1].Value;
        await client.PostAsync("/cms/giris", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "login", ["__RequestVerificationToken"] = login, ["Input.Username"] = AdminUser, ["Input.Password"] = AdminPassword,
        }));
        var store = _factory.Services.GetRequiredService<IndexNowStore>();
        var key = (await store.GetAsync()).Key;

        var page = await client.GetStringAsync("/cms/indexnow");
        Assert.Contains(key, page);
        Assert.Contains("Tüm arşiv adreslerini gönder", page);

        async Task<string> Post(string handler, string field, string value, string html) =>
            await (await client.PostAsync("/cms/indexnow", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["_handler"] = handler, ["__RequestVerificationToken"] = TokenRegex().Match(html).Groups[1].Value, [field] = value,
            }))).Content.ReadAsStringAsync();

        var off = await Post("indexnow-toggle", "enabled", "0", page);
        Assert.Contains("IndexNow kapatıldı", off);
        Assert.False((await store.GetAsync()).Enabled);
        var on = await Post("indexnow-toggle", "enabled", "1", off);
        Assert.True((await store.GetAsync()).Enabled);
        Assert.Contains("sıraya alındı", await Post("indexnow-all", "all", "1", on));
        Assert.True(_factory.Services.GetRequiredService<IndexNowSubmitter>().Pending > 0 || (await _factory.Services.GetRequiredService<QuakeArchive>().ListAsync()).Total == 0);
    }

    // ---- IndexNow submission ------------------------------------------------------------------------

    private sealed class ManualTime(DateTimeOffset start) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = start;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class Recorder : HttpMessageHandler
    {
        public List<JsonDocument> Bodies { get; } = [];
        public List<Uri> Targets { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Targets.Add(request.RequestUri!);
            Bodies.Add(JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken)));
            return new HttpResponseMessage(HttpStatusCode.Accepted);
        }
    }

    private sealed class Clients(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed class Env(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "test";
        public string ContentRootPath { get; set; } = Path.GetTempPath();
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private static IndexNowSubmitter Submitter(TestDb db, Recorder handler, ManualTime time, string environment = "Production", string? baseUrl = "https://deprem.example.org")
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Site:BaseUrl"] = baseUrl }).Build();
        return new IndexNowSubmitter(new IndexNowStore(db.Database, NullLogger<IndexNowStore>.Instance), new SiteAddress(config),
            new Clients(handler), new Env(environment), time, NullLogger<IndexNowSubmitter>.Instance);
    }

    [Fact]
    public async Task IndexNow_batches_addresses_at_most_once_a_minute()
    {
        using var db = new TestDb();
        var handler = new Recorder();
        var time = new ManualTime(DateTimeOffset.UtcNow);
        var submitter = Submitter(db, handler, time);

        submitter.Enqueue(["/deprem/a", "/en/earthquake/a"]);
        submitter.Enqueue(["/deprem/b", "/deprem/a"]);
        Assert.Equal(3, await submitter.FlushAsync());

        submitter.Enqueue(["/deprem/c"]);
        time.Now += TimeSpan.FromSeconds(30);
        Assert.Equal(0, await submitter.FlushAsync());
        Assert.Single(handler.Bodies);

        time.Now += TimeSpan.FromSeconds(31);
        Assert.Equal(1, await submitter.FlushAsync());

        Assert.Equal(2, handler.Bodies.Count);
        Assert.Equal(IndexNowSubmitter.Endpoint, handler.Targets[0]);
        var first = handler.Bodies[0].RootElement;
        Assert.Equal("deprem.example.org", first.GetProperty("host").GetString());
        Assert.Equal(["https://deprem.example.org/deprem/a", "https://deprem.example.org/en/earthquake/a", "https://deprem.example.org/deprem/b"],
            first.GetProperty("urlList").EnumerateArray().Select(u => u.GetString()));
        var key = first.GetProperty("key").GetString();
        Assert.Equal($"https://deprem.example.org/{key}.txt", first.GetProperty("keyLocation").GetString());

        var log = await new IndexNowStore(db.Database, NullLogger<IndexNowStore>.Instance).RecentAsync();
        Assert.Equal(2, log.Count);
        Assert.All(log, s => Assert.Equal(202, s.StatusCode));
    }

    [Fact]
    public async Task IndexNow_stays_quiet_in_development_without_an_address_or_when_switched_off()
    {
        using var db = new TestDb();
        var handler = new Recorder();
        var time = new ManualTime(DateTimeOffset.UtcNow);

        var dev = Submitter(db, handler, time, environment: "Development");
        dev.Enqueue(["/deprem/a"]);
        Assert.Equal(0, await dev.FlushAsync());

        var noAddress = Submitter(db, handler, time, baseUrl: null);
        noAddress.Enqueue(["/deprem/a"]);
        Assert.Equal(0, await noAddress.FlushAsync());
        Assert.Equal(1, noAddress.Pending);

        var off = Submitter(db, handler, time);
        await new IndexNowStore(db.Database, NullLogger<IndexNowStore>.Instance).SetEnabledAsync(false);
        off.Enqueue(["/deprem/a"]);
        Assert.Equal(0, await off.FlushAsync());

        Assert.Empty(handler.Bodies);
    }
}
