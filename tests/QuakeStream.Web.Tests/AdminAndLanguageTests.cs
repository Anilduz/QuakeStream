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

        var sitemap = await client.GetStringAsync("/sitemap.xml");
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
}
