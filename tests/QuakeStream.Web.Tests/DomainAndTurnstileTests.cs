using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using QuakeStream.Web.Admin;

namespace QuakeStream.Web.Tests;

/// <summary>Main-domain switch (301 from the old host) and Cloudflare Turnstile on the admin sign-in.</summary>
public sealed partial class DomainAndTurnstileTests : IClassFixture<DomainAndTurnstileTests.Factory>
{
    private const string AdminUser = "yonetici";
    private const string AdminPassword = "test-sifresi-12345";
    private readonly Factory _factory;

    public DomainAndTurnstileTests(Factory factory) => _factory = factory;

    /// <summary>Stands in for Cloudflare: accepts the token "ok", refuses anything else.</summary>
    public sealed class FakeCloudflare : HttpMessageHandler
    {
        public int Calls;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Calls);
            var form = await request.Content!.ReadAsStringAsync(cancellationToken);
            var ok = form.Contains("response=ok", StringComparison.Ordinal) && form.Contains("secret=gizli", StringComparison.Ordinal);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(ok ? """{"success":true}""" : """{"success":false,"error-codes":["invalid-input-response"]}""",
                    System.Text.Encoding.UTF8, "application/json"),
            };
        }
    }

    public sealed class Factory : WebApplicationFactory<Program>
    {
        private readonly string _dir = Directory.CreateTempSubdirectory("quakestream-domain-").FullName;
        public FakeCloudflare Cloudflare { get; } = new();

        protected override void ConfigureWebHost(IWebHostBuilder builder) =>
            builder
                .UseSetting("QuakeStream:Mode", "Standalone")
                .UseSetting("Storage:Path", Path.Combine(_dir, "test.db"))
                .UseSetting("Site:BaseUrl", "https://deprem.example.org")
                .UseSetting("Admin:Username", AdminUser)
                .UseSetting("Admin:Password", AdminPassword)
                .ConfigureServices(services =>
                {
                    services.RemoveAll<IHostedService>();
                    services.AddHttpClient(Turnstile.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => Cloudflare);
                });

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

    private async Task<HttpResponseMessage> LoginAsync(HttpClient client, string? turnstileToken)
    {
        var token = TokenRegex().Match(await client.GetStringAsync("/cms/giris")).Groups[1].Value;
        var fields = new Dictionary<string, string>
        {
            ["_handler"] = "login", ["__RequestVerificationToken"] = token,
            ["Input.Username"] = AdminUser, ["Input.Password"] = AdminPassword,
        };
        if (turnstileToken is not null) fields[Turnstile.ResponseField] = turnstileToken;
        return await client.PostAsync("/cms/giris", new FormUrlEncodedContent(fields));
    }

    [Theory]
    [InlineData("Depremler.site", "depremler.site")]
    [InlineData("https://www.depremler.site/", "www.depremler.site")]
    [InlineData("  depremler.site.  ", "depremler.site")]
    [InlineData("depremler", null)]
    [InlineData("bad host.site", null)]
    [InlineData("", null)]
    public void Domain_input_is_normalized(string input, string? expected) =>
        Assert.Equal(expected, SiteDomain.Normalize(input));

    [Fact]
    public async Task Active_domain_redirects_other_hosts_and_becomes_the_base_url()
    {
        var domain = _factory.Services.GetRequiredService<SiteDomain>();
        var client = Client();
        try
        {
            await domain.SaveAsync(new SiteDomain.Settings("depremler.site", true, DateTimeOffset.UtcNow, "test"));

            var request = new HttpRequestMessage(HttpMethod.Get, "/deprem-arsivi?sayfa=2");
            request.Headers.Host = "deprem.example.org";
            var response = await client.SendAsync(request);
            Assert.Equal(HttpStatusCode.MovedPermanently, response.StatusCode);
            Assert.Equal("https://depremler.site/deprem-arsivi?sayfa=2", response.Headers.Location!.ToString());

            // The health check stays on every host, so the deploy and the domain check keep working.
            var health = new HttpRequestMessage(HttpMethod.Get, "/healthz");
            health.Headers.Host = "deprem.example.org";
            Assert.NotEqual(HttpStatusCode.MovedPermanently, (await client.SendAsync(health)).StatusCode);

            var robots = new HttpRequestMessage(HttpMethod.Get, "/robots.txt");
            robots.Headers.Host = "depremler.site";
            Assert.Contains("Sitemap: https://depremler.site/sitemap.xml", await (await client.SendAsync(robots)).Content.ReadAsStringAsync());
        }
        finally
        {
            await domain.SaveAsync(new SiteDomain.Settings("depremler.site", false, DateTimeOffset.UtcNow, "test"));
        }

        var robotsAfter = await client.GetStringAsync("/robots.txt");
        Assert.Contains("Sitemap: https://deprem.example.org/sitemap.xml", robotsAfter);
    }

    [Fact]
    public async Task Turnstile_guards_sign_in_only_once_enabled()
    {
        var turnstile = _factory.Services.GetRequiredService<Turnstile>();

        // Keys saved but not yet tested: sign-in works as before and shows no widget.
        await turnstile.SaveAsync(new Turnstile.Settings("site-key-1", "gizli", false, null, null));
        var plain = await Client().GetStringAsync("/cms/giris");
        Assert.DoesNotContain("cf-turnstile", plain);
        Assert.Matches("admin(\\.[a-z0-9]+)?\\.css", plain);
        Assert.Equal(HttpStatusCode.Redirect, (await LoginAsync(Client(), null)).StatusCode);

        await turnstile.SaveAsync(turnstile.Current with { Enabled = true });
        try
        {
            var page = await Client().GetStringAsync("/cms/giris");
            Assert.Contains("data-sitekey=\"site-key-1\"", page);
            Assert.Contains("challenges.cloudflare.com/turnstile", page);
            // The widget script must not replace the admin layout's stylesheet.
            Assert.Matches("admin(\\.[a-z0-9]+)?\\.css", page);

            var missing = await LoginAsync(Client(), null);
            Assert.Equal(HttpStatusCode.OK, missing.StatusCode);
            Assert.Contains("kutucuğunu onaylayın", await missing.Content.ReadAsStringAsync());

            var wrong = await LoginAsync(Client(), "sahte");
            Assert.Equal(HttpStatusCode.OK, wrong.StatusCode);
            Assert.Contains("Güvenlik doğrulaması geçmedi", await wrong.Content.ReadAsStringAsync());

            Assert.Equal(HttpStatusCode.Redirect, (await LoginAsync(Client(), "ok")).StatusCode);
        }
        finally
        {
            await turnstile.SaveAsync(turnstile.Current with { Enabled = false });
        }
    }
}
