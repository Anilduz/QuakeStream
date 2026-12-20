using System.Buffers.Binary;
using System.Buffers.Text;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using QuakeStream.Core;
using QuakeStream.Web.Services.Push;

namespace QuakeStream.Web.Tests;

public sealed class PushTests : IClassFixture<PushTests.Factory>
{
    private readonly Factory _factory;

    public PushTests(Factory factory) => _factory = factory;

    /// <summary>Stands in for the browsers' push services.</summary>
    public sealed class FakePushService : HttpMessageHandler
    {
        public ConcurrentQueue<(Uri Uri, string? Auth, string? Encoding, byte[] Body)> Requests { get; } = new();
        public HttpStatusCode Status { get; set; } = HttpStatusCode.Created;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Enqueue((request.RequestUri!, request.Headers.TryGetValues("Authorization", out var a) ? a.First() : null,
                request.Content!.Headers.ContentEncoding.FirstOrDefault(), await request.Content.ReadAsByteArrayAsync(ct)));
            return new HttpResponseMessage(Status);
        }
    }

    public sealed class Factory : WebApplicationFactory<Program>
    {
        private readonly string _dir = Directory.CreateTempSubdirectory("quakestream-push-").FullName;
        public FakePushService Push { get; } = new();

        protected override void ConfigureWebHost(IWebHostBuilder builder) =>
            builder
                .UseSetting("QuakeStream:Mode", "Standalone")
                .UseSetting("Storage:Path", Path.Combine(_dir, "test.db"))
                .UseSetting("Site:BaseUrl", "https://deprem.example.org")
                .ConfigureServices(services =>
                {
                    services.RemoveAll<IHostedService>();
                    services.AddHttpClient(PushDispatcher.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => Push);
                });

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try { Directory.Delete(_dir, true); } catch (IOException) { }
        }
    }

    /// <summary>A browser's side of a subscription: its key pair and auth secret.</summary>
    private sealed class Browser : IDisposable
    {
        public ECDiffieHellman Key { get; } = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        public byte[] AuthSecret { get; } = RandomNumberGenerator.GetBytes(16);
        public byte[] PublicKey
        {
            get
            {
                var q = Key.ExportParameters(false).Q;
                return [0x04, .. q.X!, .. q.Y!];
            }
        }

        public object Keys => new { p256dh = Base64Url.EncodeToString(PublicKey), auth = Base64Url.EncodeToString(AuthSecret) };

        /// <summary>Decrypts an aes128gcm push body as the browser would (RFC 8291).</summary>
        public string Decrypt(byte[] body)
        {
            var salt = body[..16];
            Assert.Equal(4096u, BinaryPrimitives.ReadUInt32BigEndian(body.AsSpan(16)));
            var idLength = body[20];
            var asPublic = body[21..(21 + idLength)];
            using var sender = ECDiffieHellman.Create(new ECParameters
            {
                Curve = ECCurve.NamedCurves.nistP256,
                Q = new ECPoint { X = asPublic[1..33], Y = asPublic[33..65] },
            });
            var secret = Key.DeriveRawSecretAgreement(sender.PublicKey);
            var (cek, nonce) = WebPushCrypto.DeriveKeys(secret, AuthSecret, PublicKey, asPublic, salt);
            var cipher = body[(21 + idLength)..^16];
            var plain = new byte[cipher.Length];
            using var gcm = new AesGcm(cek, 16);
            gcm.Decrypt(nonce, cipher, body[^16..], plain);
            Assert.Equal(0x02, plain[^1]);
            return Encoding.UTF8.GetString(plain[..^1]);
        }

        public void Dispose() => Key.Dispose();
    }

    [Fact]
    public void Message_is_encrypted_for_the_subscriber_and_signed_with_vapid()
    {
        using var browser = new Browser();
        var body = WebPushCrypto.Encrypt("{\"title\":\"M4.6 deprem\"}"u8.ToArray(), Base64Url.EncodeToString(browser.PublicKey), Base64Url.EncodeToString(browser.AuthSecret));
        Assert.Equal("{\"title\":\"M4.6 deprem\"}", browser.Decrypt(body));

        var keys = VapidKeys.Create();
        var header = WebPushCrypto.VapidAuthorization(keys, "https://fcm.googleapis.com", "https://deprem.example.org", DateTimeOffset.UtcNow);
        var token = header["vapid t=".Length..header.IndexOf(',')];
        var parts = token.Split('.');
        var pub = Base64Url.DecodeFromChars(keys.PublicKey);
        using var verifier = ECDsa.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = pub[1..33], Y = pub[33..65] } });
        Assert.True(verifier.VerifyData(Encoding.ASCII.GetBytes(parts[0] + "." + parts[1]), Base64Url.DecodeFromChars(parts[2]), HashAlgorithmName.SHA256));
        Assert.Contains("\"aud\":\"https://fcm.googleapis.com\"", Encoding.UTF8.GetString(Base64Url.DecodeFromChars(parts[1])));
        Assert.EndsWith("k=" + keys.PublicKey, header);
    }

    [Fact]
    public async Task Subscribing_needs_consent_and_a_real_push_service()
    {
        using var browser = new Browser();
        var client = _factory.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/push/key")).StatusCode);

        var endpoint = "https://fcm.googleapis.com/fcm/send/abc123";
        var noConsent = await client.PostAsJsonAsync("/api/push/subscribe", new { endpoint, keys = browser.Keys, minMagnitude = 4.0, region = "tr", lang = "tr", consent = false });
        Assert.Equal(HttpStatusCode.BadRequest, noConsent.StatusCode);

        var otherHost = await client.PostAsJsonAsync("/api/push/subscribe", new { endpoint = "https://attacker.example/x", keys = browser.Keys, minMagnitude = 4.0, region = "tr", lang = "tr", consent = true });
        Assert.Equal(HttpStatusCode.BadRequest, otherHost.StatusCode);

        var tinyWorld = await client.PostAsJsonAsync("/api/push/subscribe", new { endpoint, keys = browser.Keys, minMagnitude = 3.0, region = "world", lang = "tr", consent = true });
        Assert.Equal(HttpStatusCode.BadRequest, tinyWorld.StatusCode);

        var ok = await client.PostAsJsonAsync("/api/push/subscribe", new { endpoint, keys = browser.Keys, minMagnitude = 4.0, region = "province", province = "malatya", lang = "tr", consent = true });
        Assert.Equal(HttpStatusCode.NoContent, ok.StatusCode);

        var status = await (await client.PostAsJsonAsync("/api/push/status", new { endpoint })).Content.ReadAsStringAsync();
        Assert.Contains("\"subscribed\":true", status);
        Assert.Contains("\"province\":\"malatya\"", status);

        await client.PostAsJsonAsync("/api/push/unsubscribe", new { endpoint });
        status = await (await client.PostAsJsonAsync("/api/push/status", new { endpoint })).Content.ReadAsStringAsync();
        Assert.Contains("\"subscribed\":false", status);
    }

    [Fact]
    public async Task New_earthquake_is_sent_once_to_matching_subscribers()
    {
        using var turkey = new Browser();
        using var izmir = new Browser();
        var client = _factory.CreateClient();
        var trEndpoint = "https://fcm.googleapis.com/fcm/send/tr-" + Guid.NewGuid();
        var izEndpoint = "https://updates.push.services.mozilla.com/wpush/v2/iz-" + Guid.NewGuid();
        Assert.True((await client.PostAsJsonAsync("/api/push/subscribe", new { endpoint = trEndpoint, keys = turkey.Keys, minMagnitude = 4.5, region = "tr", lang = "tr", consent = true })).IsSuccessStatusCode);
        Assert.True((await client.PostAsJsonAsync("/api/push/subscribe", new { endpoint = izEndpoint, keys = izmir.Keys, minMagnitude = 3.0, region = "province", province = "izmir", lang = "en", consent = true })).IsSuccessStatusCode);

        var dispatcher = _factory.Services.GetRequiredService<PushDispatcher>();
        var push = _factory.Push;
        push.Requests.Clear();
        var now = DateTimeOffset.UtcNow;

        var afad = new Earthquake("afad:p1", "AFAD", now.AddMinutes(-3), 4.6, "MW", 11, 39.2185, 28.1702, "Sındırgı (Balıkesir)", "Balıkesir");
        Assert.Equal(1, await dispatcher.AnnounceAsync(afad));
        var sent = Assert.Single(push.Requests);
        Assert.Equal(trEndpoint, sent.Uri.ToString());
        Assert.Equal("aes128gcm", sent.Encoding);
        Assert.StartsWith("vapid t=", sent.Auth);
        var json = turkey.Decrypt(sent.Body);
        Assert.Contains("M4.6 deprem · Sındırgı (Balıkesir)", json);
        Assert.Contains("\"url\":\"/deprem/afad/p1\"", json);

        // Kandilli reports the same event a minute later: no second alert.
        var kandilli = afad with { Id = "kandilli:p1", Provider = "Kandilli", OccurredAt = afad.OccurredAt.AddSeconds(40), Magnitude = 4.7 };
        Assert.Equal(0, await dispatcher.AnnounceAsync(kandilli));

        // Old events and events elsewhere are not sent.
        Assert.Equal(0, await dispatcher.AnnounceAsync(afad with { Id = "afad:old", OccurredAt = now.AddHours(-2), Latitude = 37 }));
        var izmirQuake = new Earthquake("afad:p2", "AFAD", now.AddMinutes(-1), 3.2, "ML", 7, 38.4, 27.1, "Bornova (İzmir)", "İzmir");
        Assert.Equal(1, await dispatcher.AnnounceAsync(izmirQuake));
        Assert.Contains("M3.2 earthquake", izmir.Decrypt(push.Requests.Last().Body));

        // An expired subscription is removed.
        push.Status = HttpStatusCode.Gone;
        await dispatcher.AnnounceAsync(izmirQuake with { Id = "afad:p3", OccurredAt = now, Longitude = 25.0 });
        push.Status = HttpStatusCode.Created;
        var status = await (await client.PostAsJsonAsync("/api/push/status", new { endpoint = izEndpoint })).Content.ReadAsStringAsync();
        Assert.Contains("\"subscribed\":false", status);
    }

    [Fact]
    public async Task Notifications_page_asks_for_separate_consent_and_links_the_notice()
    {
        var html = await _factory.CreateClient().GetStringAsync("/bildirimler");
        Assert.Matches("<input type=\"checkbox\" name=\"consent\"\\s*/?>", html);
        Assert.Contains("href=\"/aydinlatma-metni#bildirim\"", html);
        Assert.Contains("data-action=\"on\" disabled", html);

        var privacy = await _factory.CreateClient().GetStringAsync("/aydinlatma-metni");
        Assert.Contains("id=\"bildirim\"", privacy);
        Assert.Contains("Web Push", privacy);
    }
}
