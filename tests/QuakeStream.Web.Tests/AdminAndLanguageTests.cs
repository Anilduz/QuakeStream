using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using QuakeStream.Core;
using QuakeStream.Web.Admin;
using QuakeStream.Web.Services;

namespace QuakeStream.Web.Tests;

/// <summary>English pages, SEO markup and the /cms admin panel over HTTP.</summary>
public sealed partial class AdminAndLanguageTests : IClassFixture<AdminAndLanguageTests.Factory>
{
    private const string AdminUser = "yonetici";
    private const string AdminPassword = "test-sifresi-12345";
    private readonly Factory _factory;

    public AdminAndLanguageTests(Factory factory) => _factory = factory;

    public sealed class Factory : WebApplicationFactory<Program>
    {
        private readonly string _dir = Directory.CreateTempSubdirectory("quakestream-admin-").FullName;

        protected override void ConfigureWebHost(IWebHostBuilder builder) =>
            builder
                .UseSetting("QuakeStream:Mode", "Standalone")
                .UseTestDatabase(_dir)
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

    private HttpClient Client() => _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });

    [GeneratedRegex("name=\"__RequestVerificationToken\" value=\"([^\"]+)\"")]
    private static partial Regex TokenRegex();

    private static async Task<string> TokenAsync(HttpClient client, string url) =>
        TokenRegex().Match(await client.GetStringAsync(url)).Groups[1].Value;

    private async Task<HttpClient> SignedInAsync()
    {
        var client = Client();
        var token = await TokenAsync(client, "/cms/giris");
        var response = await client.PostAsync("/cms/giris", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "login",
            ["__RequestVerificationToken"] = token,
            ["Input.Username"] = AdminUser,
            ["Input.Password"] = AdminPassword,
        }));
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        return client;
    }

    [Fact]
    public async Task Admin_pages_require_login()
    {
        var response = await Client().GetAsync("/cms/loglar");
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.StartsWith("/cms/giris", response.Headers.Location!.PathAndQuery);
    }

    [Fact]
    public async Task Drag_and_drop_order_is_saved_and_rendered()
    {
        Assert.Equal(HttpStatusCode.Redirect, (await Client().PostAsync("/cms/sira", new FormUrlEncodedContent(new Dictionary<string, string> { ["list"] = "nav-records" }))).StatusCode);

        var client = await SignedInAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync("/cms/sira", new FormUrlEncodedContent(
            [new("list", "nav-records"), new("keys", "/cms/hatalar")]))).StatusCode); // no antiforgery token

        var token = await TokenAsync(client, "/cms");
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync("/cms/sira", new FormUrlEncodedContent(
            [new("__RequestVerificationToken", token), new("list", "Bad List!"), new("keys", "a")]))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync("/cms/sira", new FormUrlEncodedContent(
            [new("__RequestVerificationToken", token), new("list", "nav-records"), new("keys", "/cms/hatalar"), new("keys", "/cms/loglar")]))).StatusCode);

        var page = await client.GetStringAsync("/cms");
        Assert.Contains("data-key=\"/cms/hatalar\" style=\"order:0\"", page);
        Assert.Contains("data-key=\"/cms/loglar\" style=\"order:1\"", page);
        Assert.Equal(["/cms/hatalar", "/cms/loglar"], (await SettingsTable.LoadAsync<Dictionary<string, string[]>>(
            _factory.Services.GetRequiredService<QuakeStream.Core.Storage.QuakeDatabase>(), "admin-order"))!["nav-records"]);
    }

    [Fact]
    public async Task Wrong_password_is_rejected()
    {
        var client = Client();
        var token = await TokenAsync(client, "/cms/giris");
        var response = await client.PostAsync("/cms/giris", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "login", ["__RequestVerificationToken"] = token,
            ["Input.Username"] = AdminUser, ["Input.Password"] = "wrong-password-123",
        }));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Kullanıcı adı veya şifre hatalı", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Signed_in_admin_sees_dashboard_logs_and_errors()
    {
        var client = await SignedInAsync();
        var logs = _factory.Services.GetRequiredService<LogStore>();
        logs.Add(DateTimeOffset.UtcNow, LogLevel.Error, "QuakeStream.Test", "Provider exploded", new InvalidOperationException("boom"), "/x");
        logs.Add(DateTimeOffset.UtcNow, LogLevel.Information, "QuakeStream.Test", "Poll fine", null, null);

        var dashboard = await client.GetStringAsync("/cms");
        Assert.Contains("Özet", dashboard);
        Assert.Contains("adm-side", dashboard);
        Assert.Contains("noindex", dashboard);

        var errors = await client.GetStringAsync("/cms/hatalar");
        Assert.Contains("Provider exploded", errors);
        Assert.Contains("InvalidOperationException", errors);
        Assert.DoesNotContain("Poll fine", errors);

        var all = await client.GetStringAsync("/cms/loglar?ara=Poll");
        Assert.Contains("Poll fine", all);
        Assert.DoesNotContain("Provider exploded", all);
    }

    [Fact]
    public async Task English_home_and_event_pages_have_hreflang_and_translated_text()
    {
        var q = new Earthquake("usgs:jp1", "USGS", DateTimeOffset.UtcNow.AddMinutes(-5), 5.4, "mww", 30, 36.1, 140.2, "20 km E of Mito, Japan", Country: "JP");
        _factory.Services.GetRequiredService<QuakeFeed>().Apply(q, false);
        _factory.Services.GetRequiredService<EarthquakeStore>().Upsert(q);
        var client = Client();

        var home = await client.GetStringAsync("/en");
        Assert.Contains("<html lang=\"en\"", home);
        Assert.Contains("hreflang=\"tr\"", home);
        Assert.Contains("Live earthquake map", home);
        Assert.Contains("application/ld+json", home);

        var en = await client.GetStringAsync("/en/earthquake/usgs/jp1");
        Assert.Contains("M5.4 earthquake: 20 km E of Mito, Japan", en);
        Assert.Contains("<link rel=\"canonical\" href=\"https://deprem.example.org/en/earthquake/usgs/jp1\"", en);
        Assert.Contains("Japan", en);

        var tr = await client.GetStringAsync("/deprem/usgs/jp1");
        Assert.Contains("Japonya", tr);
        Assert.Contains("hreflang=\"en\" href=\"https://deprem.example.org/en/earthquake/usgs/jp1\"", tr);

        var sitemap = await client.GetStringAsync("/sitemap-pages.xml");
        Assert.Contains("https://deprem.example.org/en/earthquake/usgs/jp1", sitemap);
        Assert.Contains("xhtml:link", sitemap);

        var rss = await client.GetStringAsync("/feed.xml?lang=en");
        Assert.Contains("/en/earthquake/usgs/jp1", rss);
    }

    [Fact]
    public async Task Robots_hides_admin()
    {
        Assert.Contains("Disallow: /cms", await Client().GetStringAsync("/robots.txt"));
    }

    [Fact]
    public async Task Dashboard_shows_storage_usage()
    {
        var client = await SignedInAsync();
        var html = await client.GetStringAsync("/cms");
        Assert.Contains("Depolama ve kullanım", html);
        Assert.Contains("Toplam kullanılan", html);
        Assert.Contains("Yönetici hesapları", html);
    }

    [Fact]
    public async Task Maintenance_mode_blocks_visitors_but_not_the_panel()
    {
        var client = await SignedInAsync();
        var store = _factory.Services.GetRequiredService<MaintenanceStore>();
        try
        {
            var token = await TokenAsync(client, "/cms/bakim");
            var save = await client.PostAsync("/cms/bakim", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["_handler"] = "maintenance",
                ["__RequestVerificationToken"] = token,
                ["Input.Enabled"] = "true",
                ["Input.MessageTr"] = "Kısa bir bakım yapıyoruz.",
                ["Input.MessageEn"] = "Short maintenance.",
                ["Input.UntilLocal"] = "",
            }));
            Assert.Equal(HttpStatusCode.OK, save.StatusCode);
            Assert.True(store.Current.Enabled);

            var visitor = Client();
            var home = await visitor.GetAsync("/");
            Assert.Equal(HttpStatusCode.ServiceUnavailable, home.StatusCode);
            Assert.NotNull(home.Headers.RetryAfter);
            Assert.Contains("Kısa bir bakım yapıyoruz.", await home.Content.ReadAsStringAsync());

            var en = await visitor.GetAsync("/en");
            Assert.Contains("Short maintenance.", await en.Content.ReadAsStringAsync());

            Assert.Equal(HttpStatusCode.ServiceUnavailable, (await visitor.GetAsync("/api/quakes")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await visitor.GetAsync("/healthz")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await visitor.GetAsync("/cms/giris")).StatusCode);
            Assert.Contains("bakım modunda", await client.GetStringAsync("/cms"));

            // A reload (new process) reads the switch back from SQLite.
            var reloaded = new MaintenanceStore(_factory.Services.GetRequiredService<QuakeStream.Core.Storage.QuakeDatabase>(),
                Microsoft.Extensions.Logging.Abstractions.NullLogger<MaintenanceStore>.Instance);
            Assert.True((await reloaded.LoadAsync()).Enabled);
        }
        finally
        {
            await store.SaveAsync(MaintenanceState.Off);
        }

        Assert.Equal(HttpStatusCode.OK, (await Client().GetAsync("/")).StatusCode);
    }

    [Fact]
    public void Maintenance_ends_by_itself_at_the_end_time()
    {
        var store = new MaintenanceStore(new QuakeStream.Core.Storage.QuakeDatabase(null),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<MaintenanceStore>.Instance);
        var now = DateTimeOffset.UtcNow;
        store.SaveAsync(MaintenanceState.Off with { Enabled = true, Until = now.AddMinutes(5) }).GetAwaiter().GetResult();
        Assert.True(store.IsActive(now));
        Assert.False(store.IsActive(now.AddMinutes(6)));
    }

    [Fact]
    public async Task Gtm_is_set_from_the_panel_and_loads_only_through_consent()
    {
        var visitor = Client();
        var before = await visitor.GetStringAsync("/");
        Assert.DoesNotContain("qs-gtm", before);
        Assert.DoesNotContain("id=\"qs-consent\"", before);

        var client = await SignedInAsync();
        var settings = _factory.Services.GetRequiredService<AnalyticsSettings>();
        try
        {
            var token = await TokenAsync(client, "/cms/analitik");
            var bad = await client.PostAsync("/cms/analitik", Form(token, "UA-123", ""));
            Assert.Contains("GTM kimliği", await bad.Content.ReadAsStringAsync());
            Assert.Null(settings.Current.GtmId);

            token = await TokenAsync(client, "/cms/analitik");
            var ok = await client.PostAsync("/cms/analitik", Form(token, "gtm-abc1234",
                "<meta name=\"google-site-verification\" content=\"AbCdEf0123456789_xyz\" />"));
            Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
            Assert.Equal("GTM-ABC1234", settings.Current.GtmId);
            Assert.Equal("AbCdEf0123456789_xyz", settings.Current.SiteVerification);

            var html = await visitor.GetStringAsync("/");
            Assert.Contains("<meta name=\"qs-gtm\" content=\"GTM-ABC1234\"", html);
            Assert.Contains("<meta name=\"google-site-verification\" content=\"AbCdEf0123456789_xyz\"", html);
            Assert.Contains("id=\"qs-consent\"", html);
            Assert.Contains("data-consent=\"reject\"", html);
            Assert.Contains("Çerez tercihleri", html);
            // The tag manager script itself is never in the markup; consent.js adds it after "Accept".
            Assert.DoesNotContain("googletagmanager.com/gtm.js", html);

            var en = await visitor.GetStringAsync("/en");
            Assert.Contains("Cookie settings", en);
            Assert.DoesNotContain("qs-gtm", await client.GetStringAsync("/cms"));
        }
        finally
        {
            await settings.SaveAsync(AnalyticsState.Empty);
        }

        static FormUrlEncodedContent Form(string token, string gtm, string verification) => new(new Dictionary<string, string>
        {
            ["_handler"] = "analytics",
            ["__RequestVerificationToken"] = token,
            ["Input.GtmId"] = gtm,
            ["Input.SiteVerification"] = verification,
        });
    }

    [Fact]
    public async Task Privacy_notice_covers_analytics()
    {
        var tr = await Client().GetStringAsync("/aydinlatma-metni");
        Assert.Contains("id=\"cerezler\"", tr);
        Assert.Contains("Google Analytics", tr);
        Assert.Contains("açık rıza", tr);
        var en = await Client().GetStringAsync("/en/privacy");
        Assert.Contains("Google Analytics", en);
    }

    [Fact]
    public async Task Light_view_is_static_cached_and_keeps_filters_in_the_address()
    {
        var normal = await Client().GetStringAsync("/");
        Assert.Contains("Blazor:{\"type\":\"server\"", normal);
        Assert.DoesNotContain("id=\"qs-lite\"", normal);

        var first = await Client().GetAsync("/?hafif=1&aralik=24h&min=4");
        var html = await first.Content.ReadAsStringAsync();
        Assert.DoesNotContain("Blazor:{\"type\":\"server\"", html);
        Assert.Contains("id=\"qs-lite\"", html);
        Assert.Contains("js/quakeLite.js", html);
        Assert.Contains("\"hours\":24", html);
        Assert.Contains("\"minMagnitude\":4", html);
        Assert.Contains("hafif görünüm", html);
        Assert.Contains("method=\"get\"", html);

        var second = await Client().GetAsync("/?hafif=1&aralik=24h&min=4");
        Assert.True(second.Headers.Age is not null, "second request should come from the output cache");

        var en = await Client().GetStringAsync("/en?lite=1");
        Assert.Contains("light view", en);
    }

    [Fact]
    public async Task Traffic_page_switches_light_mode_for_everyone()
    {
        var client = await SignedInAsync();
        var guard = _factory.Services.GetRequiredService<TrafficGuard>();
        try
        {
            var token = await TokenAsync(client, "/cms/trafik");
            var save = await client.PostAsync("/cms/trafik", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["_handler"] = "traffic",
                ["__RequestVerificationToken"] = token,
                ["Input.Mode"] = "Always",
                ["Input.MaxLiveVisitors"] = "150",
            }));
            Assert.Equal(HttpStatusCode.OK, save.StatusCode);
            Assert.True(guard.IsLiteNow);
            Assert.Contains("id=\"qs-lite\"", await Client().GetStringAsync("/?x=1"));
        }
        finally
        {
            await guard.SaveAsync(TrafficState.Default);
        }

        Assert.False(guard.IsLiteNow);
    }

    [Fact]
    public async Task Social_page_keeps_secrets_out_of_the_page()
    {
        var client = await SignedInAsync();
        var store = _factory.Services.GetRequiredService<QuakeStream.Web.Services.Social.SocialStore>();
        try
        {
            var token = await TokenAsync(client, "/cms/paylasim");
            var save = await client.PostAsync("/cms/paylasim", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["_handler"] = "social",
                ["__RequestVerificationToken"] = token,
                ["Input.TelegramEnabled"] = "true",
                ["Input.TelegramBotToken"] = "999:gizli-deger",
                ["Input.TelegramChatId"] = "@kanal",
                ["Input.MinMagnitudeTurkey"] = "4",
                ["Input.MinMagnitudeWorld"] = "6.5",
                ["Input.MaxPostsPerHour"] = "6",
            }));
            var html = await save.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.OK, save.StatusCode);
            Assert.Contains("Telegram paylaşımı açık", html);
            Assert.DoesNotContain("gizli-deger", html);
            Assert.True(store.Current.TelegramReady);

            // Saving again with the field empty keeps the stored token.
            token = await TokenAsync(client, "/cms/paylasim");
            var page = await client.GetStringAsync("/cms/paylasim");
            Assert.DoesNotContain("gizli-deger", page);
            Assert.Contains("· kayıtlı", page);
            await client.PostAsync("/cms/paylasim", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["_handler"] = "social", ["__RequestVerificationToken"] = token, ["Input.TelegramEnabled"] = "true",
                ["Input.TelegramChatId"] = "@kanal", ["Input.MinMagnitudeTurkey"] = "4", ["Input.MinMagnitudeWorld"] = "6.5", ["Input.MaxPostsPerHour"] = "6",
            }));
            Assert.Equal("999:gizli-deger", store.Current.TelegramBotToken);

            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/cms/bildirimler")).StatusCode);
        }
        finally
        {
            await store.SaveAsync(new QuakeStream.Web.Services.Social.SocialSettings());
        }
    }

    [Fact]
    public async Task Restart_page_needs_confirmation()
    {
        var client = await SignedInAsync();
        var page = await client.GetStringAsync("/cms/yeniden-baslat");
        Assert.Contains("Çalışma süresi", page);

        var token = await TokenAsync(client, "/cms/yeniden-baslat");
        var post = await client.PostAsync("/cms/yeniden-baslat", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "restart",
            ["__RequestVerificationToken"] = token,
        }));
        Assert.Contains("Önce onay kutusunu işaretleyin.", await post.Content.ReadAsStringAsync());
    }
}
