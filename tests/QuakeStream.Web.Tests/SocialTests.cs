using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using QuakeStream.Core;
using QuakeStream.Web.Services.Social;

namespace QuakeStream.Web.Tests;

public sealed class SocialTests : IClassFixture<SocialTests.Factory>
{
    private readonly Factory _factory;

    public SocialTests(Factory factory) => _factory = factory;

    public sealed class Factory : WebApplicationFactory<Program>
    {
        private readonly string _dir = Directory.CreateTempSubdirectory("quakestream-social-").FullName;
        public PushTests.FakePushService Api { get; } = new();

        protected override void ConfigureWebHost(IWebHostBuilder builder) =>
            builder
                .UseSetting("QuakeStream:Mode", "Standalone")
                .UseSetting("Storage:Path", Path.Combine(_dir, "test.db"))
                .UseSetting("Site:BaseUrl", "https://deprem.example.org")
                .ConfigureServices(services =>
                {
                    services.RemoveAll<IHostedService>();
                    services.AddHttpClient(SocialPoster.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => Api);
                });

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try { Directory.Delete(_dir, true); } catch (IOException) { }
        }
    }

    [Fact]
    public void Post_text_has_place_time_link_and_hashtag()
    {
        var q = new Earthquake("afad:s1", "AFAD", new DateTimeOffset(2026, 12, 20, 16, 9, 0, TimeSpan.Zero), 4.6, "MW", 11, 39.2, 28.1, "Sındırgı (Balıkesir)", "Balıkesir");
        var text = SocialPoster.Text(q, "https://deprem.example.org");
        Assert.Equal("M4.6 deprem: Sındırgı (Balıkesir)\n20 Aralık 2026 19:09 TSİ · derinlik 11 km · kaynak AFAD\nhttps://deprem.example.org/deprem/afad/s1\n#deprem #Balıkesir", text);
        Assert.True(text.Length < 280);
    }

    [Fact]
    public void OAuth_header_is_signed_and_has_every_field()
    {
        var header = OAuth1.Header(HttpMethod.Post, new Uri("https://api.x.com/2/tweets"), "ck", "cs", "tk", "ts", "nonce", DateTimeOffset.FromUnixTimeSeconds(1700000000));
        foreach (var field in new[] { "oauth_consumer_key=\"ck\"", "oauth_nonce=\"nonce\"", "oauth_signature_method=\"HMAC-SHA1\"", "oauth_timestamp=\"1700000000\"", "oauth_token=\"tk\"", "oauth_version=\"1.0\"", "oauth_signature=\"" })
        {
            Assert.Contains(field, header);
        }

        // Same input, same signature; a different secret changes it.
        Assert.Equal(header, OAuth1.Header(HttpMethod.Post, new Uri("https://api.x.com/2/tweets"), "ck", "cs", "tk", "ts", "nonce", DateTimeOffset.FromUnixTimeSeconds(1700000000)));
        Assert.NotEqual(header, OAuth1.Header(HttpMethod.Post, new Uri("https://api.x.com/2/tweets"), "ck", "other", "tk", "ts", "nonce", DateTimeOffset.FromUnixTimeSeconds(1700000000)));
    }

    [Fact]
    public async Task Notable_new_events_go_to_telegram_and_x_once()
    {
        var store = _factory.Services.GetRequiredService<SocialStore>();
        var poster = _factory.Services.GetRequiredService<SocialPoster>();
        var api = _factory.Api;
        await store.SaveAsync(new SocialSettings
        {
            TelegramEnabled = true, TelegramBotToken = "123:test", TelegramChatId = "@kanal",
            XEnabled = true, XApiKey = "a", XApiSecret = "b", XAccessToken = "c", XAccessSecret = "d",
            MinMagnitudeTurkey = 4.0, MinMagnitudeWorld = 6.5, MaxPostsPerHour = 6,
        });
        api.Requests.Clear();
        var now = DateTimeOffset.UtcNow;

        var small = new Earthquake("afad:s2", "AFAD", now.AddMinutes(-2), 3.4, "ML", 7, 38.4, 27.1, "Bornova (İzmir)", "İzmir");
        Assert.Equal(0, await poster.AnnounceAsync(small));

        var big = new Earthquake("afad:s3", "AFAD", now.AddMinutes(-2), 4.8, "MW", 9, 37.0, 35.3, "Sarıçam (Adana)", "Adana");
        Assert.Equal(2, await poster.AnnounceAsync(big));
        var requests = api.Requests.ToList();
        Assert.Contains(requests, r => r.Uri.ToString() == "https://api.telegram.org/bot123:test/sendMessage");
        var x = Assert.Single(requests, r => r.Uri.Host == "api.x.com");
        Assert.StartsWith("OAuth ", x.Auth);
        Assert.Contains("Sarıçam (Adana)", System.Text.Encoding.UTF8.GetString(x.Body).Replace("\\u0131", "ı").Replace("\\u00E7", "ç"));

        // Kandilli's report of the same event is not posted again; a moderate world event is skipped.
        Assert.Equal(0, await poster.AnnounceAsync(big with { Id = "kandilli:s3", Magnitude = 4.9, OccurredAt = big.OccurredAt.AddSeconds(30) }));
        Assert.Equal(0, await poster.AnnounceAsync(new Earthquake("usgs:s4", "USGS", now, 6.0, "mww", 30, 36, 140, "Japan", Country: "JP")));
        await store.SaveAsync(new SocialSettings());
    }
}
