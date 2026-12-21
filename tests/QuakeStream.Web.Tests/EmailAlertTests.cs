using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using QuakeStream.Core;
using QuakeStream.Core.Sources;
using QuakeStream.Core.Storage;
using QuakeStream.Web.Services;
using QuakeStream.Web.Services.Mail;
using QuakeStream.Web.Services.Push;

namespace QuakeStream.Web.Tests;

/// <summary>Records mail instead of sending it.</summary>
public sealed class FakeMailSender : IMailSender
{
    public ConcurrentQueue<OutgoingMail> Sent { get; } = new();
    public bool IsConfigured { get; set; } = true;
    public bool Fail { get; set; }

    public Task<int> SendAsync(IReadOnlyList<OutgoingMail> mails, CancellationToken ct = default)
    {
        if (Fail)
        {
            throw new IOException("SMTP down");
        }

        foreach (var m in mails)
        {
            Sent.Enqueue(m);
        }

        return Task.FromResult(mails.Count);
    }

    public List<OutgoingMail> To(string address) => [.. Sent.Where(m => m.To == address)];
}

public sealed class ManualTime(DateTimeOffset start) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = start;
    public override DateTimeOffset GetUtcNow() => Now;
}

public sealed partial class EmailAlertTests : IClassFixture<EmailAlertTests.Factory>
{
    private const string AdminUser = "yonetici";
    private const string AdminPassword = "test-sifresi-12345";
    private readonly Factory _factory;

    public EmailAlertTests(Factory factory) => _factory = factory;

    public sealed class Factory : WebApplicationFactory<Program>
    {
        private readonly string _dir = Directory.CreateTempSubdirectory("quakestream-mail-").FullName;
        public FakeMailSender Mail { get; } = new();
        public PushTests.FakePushService Push { get; } = new();

        protected override void ConfigureWebHost(IWebHostBuilder builder) =>
            builder
                .UseSetting("QuakeStream:Mode", "Standalone")
                .UseSetting("Storage:Path", Path.Combine(_dir, "test.db"))
                .UseSetting("Site:BaseUrl", "https://deprem.example.org")
                .UseSetting("EmailAlerts:SubscribeLimit", "1000")
                .UseSetting("Admin:Username", AdminUser)
                .UseSetting("Admin:Password", AdminPassword)
                .ConfigureServices(services =>
                {
                    services.RemoveAll<IHostedService>();
                    services.RemoveAll<IMailSender>();
                    services.AddSingleton<IMailSender>(Mail);
                    // The mail queue runs, so confirmation mails go out as in production.
                    services.AddHostedService(sp => sp.GetRequiredService<EmailAlertDispatcher>());
                    services.AddHttpClient(PushDispatcher.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => Push);
                });

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(_dir, true); } catch (IOException) { }
        }
    }

    [GeneratedRegex(@"\?t=([A-Za-z0-9_\-]+)")]
    private static partial Regex ConfirmToken();

    private static string NewAddress() => $"abone-{Guid.NewGuid():N}@example.org";

    private static object Body(string email, bool consent = true, string region = "tr", double min = 4.0, string[]? provinces = null, string lang = "tr") =>
        new { email, minMagnitude = min, region, provinces, lang, consent };

    private async Task<OutgoingMail> WaitForMailAsync(string to, int count = 1)
    {
        for (var i = 0; i < 100; i++)
        {
            var mails = _factory.Mail.To(to);
            if (mails.Count >= count)
            {
                return mails[count - 1];
            }

            await Task.Delay(50);
        }

        throw new TimeoutException("No mail to " + to);
    }

    private async Task<HttpResponseMessage> ConfirmAsync(HttpClient client, OutgoingMail confirmation)
    {
        var token = ConfirmToken().Match(confirmation.Text).Groups[1].Value;
        var page = await client.GetStringAsync(EmailTemplates.ConfirmPath + "?t=" + token);
        Assert.Contains("<form method=\"post\"", page);
        return await client.PostAsync(EmailTemplates.ConfirmPath + "?t=" + token, null);
    }

    private static Earthquake Quake(string id, double mag, string location, string province, DateTimeOffset at, double lat = 39.2) =>
        new($"afad:{id}", "AFAD", at, mag, "ML", 7, lat, 28.1, location, province);

    [Fact]
    public async Task Sign_up_needs_explicit_consent_and_a_valid_address()
    {
        var client = _factory.CreateClient();
        var email = NewAddress();

        var noConsent = await client.PostAsJsonAsync("/api/alerts/email/subscribe", Body(email, consent: false));
        Assert.Equal(HttpStatusCode.BadRequest, noConsent.StatusCode);
        Assert.Contains("consent", await noConsent.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/alerts/email/subscribe", Body("not-an-address"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/alerts/email/subscribe", Body(email, region: "world", min: 3.0))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/alerts/email/subscribe", Body(email, region: "province"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/alerts/email/subscribe", Body(email, region: "province", provinces: ["atlantis"]))).StatusCode);

        await Task.Delay(200);
        Assert.Empty(_factory.Mail.To(email));
    }

    [Fact]
    public async Task Confirmed_addresses_get_alerts_and_unsubscribing_deletes_them()
    {
        var client = _factory.CreateClient();
        var dispatcher = _factory.Services.GetRequiredService<EmailAlertDispatcher>();
        var email = NewAddress();
        var now = DateTimeOffset.UtcNow;

        Assert.Equal(HttpStatusCode.Accepted, (await client.PostAsJsonAsync("/api/alerts/email/subscribe", Body(email, min: 4.0))).StatusCode);
        var confirmation = await WaitForMailAsync(email);
        Assert.Contains("onay", confirmation.Subject, StringComparison.OrdinalIgnoreCase);
        Assert.NotNull(confirmation.UnsubscribeUrl);

        // Not confirmed yet: no alerts.
        Assert.Equal(0, await CountTo(dispatcher, email, Quake("c1", 4.6, "Sındırgı (Balıkesir)", "Balıkesir", now.AddMinutes(-1))));

        // Asking again for the same address answers the same way but sends nothing new right away.
        Assert.Equal(HttpStatusCode.Accepted, (await client.PostAsJsonAsync("/api/alerts/email/subscribe", Body(email, min: 3.0))).StatusCode);
        await Task.Delay(200);
        Assert.Single(_factory.Mail.To(email));

        var confirmed = await ConfirmAsync(client, confirmation);
        Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);
        Assert.Contains("E-posta uyarıları açık", await confirmed.Content.ReadAsStringAsync());
        // The link works once.
        Assert.Equal(HttpStatusCode.NotFound, (await ConfirmAsync(client, confirmation)).StatusCode);

        Assert.Equal(1, await CountTo(dispatcher, email, Quake("c2", 4.7, "Bornova (İzmir)", "İzmir", now.AddMinutes(-1), lat: 36.0)));
        var alert = _factory.Mail.To(email).Last();
        Assert.Contains("M4.7 deprem · Bornova (İzmir)", alert.Subject);
        Assert.Contains("https://deprem.example.org/deprem/afad/c2", alert.Text);
        Assert.StartsWith("https://deprem.example.org" + EmailTemplates.UnsubscribePath + "?id=", alert.UnsubscribeUrl);
        Assert.Contains(alert.UnsubscribeUrl!, alert.Text);

        // Below the threshold: nothing.
        Assert.Equal(0, await CountTo(dispatcher, email, Quake("c3", 3.5, "Bornova (İzmir)", "İzmir", now, lat: 41.5)));

        // A tampered link deletes nothing; the real one deletes the row.
        var path = new Uri(alert.UnsubscribeUrl!).PathAndQuery;
        Assert.Contains("<form method=\"post\"", await client.GetStringAsync(path));
        await client.PostAsync(path[..^3] + "xyz", null);
        Assert.Equal(1, await CountTo(dispatcher, email, Quake("c4", 4.8, "Kale (Malatya)", "Malatya", now, lat: 33.0)));
        var gone = await client.PostAsync(path, new FormUrlEncodedContent(new Dictionary<string, string> { ["List-Unsubscribe"] = "One-Click" }));
        Assert.Equal(HttpStatusCode.OK, gone.StatusCode);
        Assert.Equal(0, await CountTo(dispatcher, email, Quake("c5", 5.5, "Kale (Malatya)", "Malatya", now, lat: 30.0)));

        await using var c = new SqliteConnection(_factory.Services.GetRequiredService<QuakeDatabase>().ConnectionString);
        await c.OpenAsync();
        await using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM email_alerts WHERE email = $e";
        cmd.Parameters.AddWithValue("$e", email);
        Assert.Equal(0L, (long)(await cmd.ExecuteScalarAsync())!);
    }

    private async Task<int> CountTo(EmailAlertDispatcher dispatcher, string email, Earthquake q)
    {
        var before = _factory.Mail.To(email).Count;
        await dispatcher.AnnounceAsync(q);
        return _factory.Mail.To(email).Count - before;
    }

    [Fact]
    public async Task Province_subscribers_get_only_their_provinces_and_storms_are_capped()
    {
        var store = _factory.Services.GetRequiredService<EmailAlertStore>();
        var dispatcher = _factory.Services.GetRequiredService<EmailAlertDispatcher>();
        var email = NewAddress();
        var now = DateTimeOffset.UtcNow;
        var c = await store.SubscribeAsync(email, new EmailAlertPrefs(3.0, AlertFilter.Province, ["Manisa", "İzmir"], "en"), now);
        Assert.NotNull(await store.ConfirmAsync(c!.Token, now));

        Assert.Equal(0, await CountTo(dispatcher, email, Quake("p1", 4.0, "Sındırgı (Balıkesir)", "Balıkesir", now, lat: 20)));
        Assert.Equal(1, await CountTo(dispatcher, email, Quake("p2", 3.2, "Soma (Manisa)", "Manisa", now, lat: 22)));
        Assert.Contains("M3.2 earthquake", _factory.Mail.To(email).Last().Subject);
        Assert.Equal(1, await CountTo(dispatcher, email, Quake("p3", 3.4, "Bornova (İzmir)", "İzmir", now, lat: 24)));
        Assert.Equal(1, await CountTo(dispatcher, email, Quake("p4", 3.5, "Bornova (İzmir)", "İzmir", now, lat: 26)));
        // Aftershock storm: the fourth mail within the hour is held back, a large one still goes out.
        Assert.Equal(0, await CountTo(dispatcher, email, Quake("p5", 3.6, "Bornova (İzmir)", "İzmir", now, lat: 28)));
        Assert.Equal(1, await CountTo(dispatcher, email, Quake("p6", 6.1, "Bornova (İzmir)", "İzmir", now, lat: 30)));
    }

    [Fact]
    public async Task Unconfirmed_sign_ups_expire_after_48_hours()
    {
        var store = _factory.Services.GetRequiredService<EmailAlertStore>();
        var email = NewAddress();
        var then = DateTimeOffset.UtcNow.AddHours(-49);
        var c = await store.SubscribeAsync(email, new EmailAlertPrefs(4.0, AlertFilter.Turkey, [], "tr"), then);
        await store.ExpireAsync(DateTimeOffset.UtcNow);
        Assert.Null(await store.ConfirmAsync(c!.Token, then.AddHours(1)));
        Assert.Null(await store.UnsubscribeAsync(c.Id, store.UnsubscribeToken(c.Id, email)));
    }

    [Fact]
    public void Sign_ups_are_rate_limited_per_visitor()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["EmailAlerts:SubscribeLimit"] = "2" }).Build();
        var time = new ManualTime(DateTimeOffset.UtcNow);
        var limiter = new SubscribeLimiter(config, time);
        var ip = IPAddress.Parse("203.0.113.7");
        Assert.True(limiter.TryAcquire(ip));
        Assert.True(limiter.TryAcquire(ip));
        Assert.False(limiter.TryAcquire(ip));
        Assert.True(limiter.TryAcquire(IPAddress.Parse("203.0.113.8")));
        time.Now += SubscribeLimiter.Window;
        Assert.True(limiter.TryAcquire(ip));
    }

    [Fact]
    public async Task Push_subscribers_can_pick_several_provinces()
    {
        var client = _factory.CreateClient();
        var endpoint = "https://fcm.googleapis.com/fcm/send/multi-" + Guid.NewGuid();
        using var key = System.Security.Cryptography.ECDiffieHellman.Create(System.Security.Cryptography.ECCurve.NamedCurves.nistP256);
        var q = key.ExportParameters(false).Q;
        var keys = new
        {
            p256dh = System.Buffers.Text.Base64Url.EncodeToString([0x04, .. q.X!, .. q.Y!]),
            auth = System.Buffers.Text.Base64Url.EncodeToString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16)),
        };
        var ok = await client.PostAsJsonAsync("/api/push/subscribe", new { endpoint, keys, minMagnitude = 3.0, region = "province", provinces = new[] { "manisa", "izmir" }, lang = "tr", consent = true });
        Assert.Equal(HttpStatusCode.NoContent, ok.StatusCode);
        var status = await (await client.PostAsJsonAsync("/api/push/status", new { endpoint })).Content.ReadAsStringAsync();
        Assert.Contains("\"provinces\":[\"manisa\",\"izmir\"]", status);

        var store = _factory.Services.GetRequiredService<PushStore>();
        var s = (await store.FindAsync(endpoint))!;
        var now = DateTimeOffset.UtcNow;
        Assert.True(PushDispatcher.Wants(s, Quake("m1", 3.2, "Soma (Manisa)", "Manisa", now)));
        Assert.True(PushDispatcher.Wants(s, Quake("m2", 3.2, "Bornova (İzmir)", "İzmir", now)));
        Assert.False(PushDispatcher.Wants(s, Quake("m3", 4.2, "Sındırgı (Balıkesir)", "Balıkesir", now)));

        // Older rows: one province in the old column; no province at all means all of Türkiye.
        var legacy = new PushSubscription(endpoint, "k", "a", 3.0, PushRegion.Province, "Malatya", "tr", now);
        Assert.True(PushDispatcher.Wants(legacy, Quake("m4", 3.2, "Kale (Malatya)", "Malatya", now)));
        Assert.False(PushDispatcher.Wants(legacy, Quake("m5", 3.2, "Soma (Manisa)", "Manisa", now)));
        Assert.True(PushDispatcher.Wants(legacy with { Province = null }, Quake("m6", 3.2, "Soma (Manisa)", "Manisa", now)));

        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/push/subscribe", new { endpoint, keys, minMagnitude = 3.0, region = "province", provinces = new[] { "atlantis" }, lang = "tr", consent = true })).StatusCode);
    }

    [Fact]
    public async Task Push_table_without_the_provinces_column_is_migrated()
    {
        var dir = Directory.CreateTempSubdirectory("quakestream-migrate-").FullName;
        try
        {
            var db = new QuakeDatabase(Path.Combine(dir, "old.db"));
            await using (var c = new SqliteConnection(db.ConnectionString))
            {
                await c.OpenAsync();
                await using var cmd = c.CreateCommand();
                cmd.CommandText = """
                    CREATE TABLE push_subscriptions (endpoint TEXT PRIMARY KEY, p256dh TEXT NOT NULL, auth TEXT NOT NULL, min_magnitude REAL NOT NULL,
                        region TEXT NOT NULL, province TEXT NULL, lang TEXT NOT NULL, consent_at INTEGER NOT NULL, failures INTEGER NOT NULL DEFAULT 0);
                    INSERT INTO push_subscriptions VALUES ('https://fcm.googleapis.com/x', 'k', 'a', 4.0, 'province', 'Malatya', 'tr', 0, 0);
                    """;
                await cmd.ExecuteNonQueryAsync();
            }

            var store = new PushStore(db, NullLogger<PushStore>.Instance);
            var old = await store.FindAsync("https://fcm.googleapis.com/x");
            Assert.Equal(["Malatya"], old!.ProvinceList);
            Assert.True(await store.UpsertAsync(old with { Province = "İzmir", Provinces = ["İzmir", "Manisa"] }));
            Assert.Equal(["İzmir", "Manisa"], (await store.FindAsync("https://fcm.googleapis.com/x"))!.ProvinceList);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public async Task Source_outage_mails_are_sent_once_and_throttled()
    {
        var start = new DateTimeOffset(2026, 12, 21, 10, 0, 0, TimeSpan.Zero);
        var time = new ManualTime(start);
        var health = new SourceHealth();
        var services = new ServiceCollection().AddSingleton(health).BuildServiceProvider();
        var settings = new MailSettingsStore(new QuakeDatabase(null), NullLogger<MailSettingsStore>.Instance);
        await settings.SaveAsync(new MailSettings { Host = "smtp.example.org", FromAddress = "bildirim@example.org", AdminAddress = "yonetim@example.org" });
        var mail = new FakeMailSender();
        var monitor = new SourceOutageMonitor(services, settings, mail, time, NullLogger<SourceOutageMonitor>.Instance);

        async Task<int> At(int minutes)
        {
            time.Now = start.AddMinutes(minutes);
            return await monitor.CheckAsync();
        }

        health.Succeeded("AFAD", start);
        health.Failed("AFAD", start.AddMinutes(1), new HttpRequestException());
        health.Succeeded("USGS", start.AddMinutes(1));
        Assert.Equal(0, await At(10));
        Assert.Equal(1, await At(17));
        Assert.Contains("AFAD", mail.Sent.Last().Subject);
        Assert.Equal("yonetim@example.org", mail.Sent.Last().To);
        Assert.Equal(0, await At(30));

        health.Succeeded("AFAD", start.AddMinutes(35));
        Assert.Equal(1, await At(36));
        Assert.Contains("yeniden", mail.Sent.Last().Subject);
        Assert.Equal(0, await At(37));

        // Fails again soon after: no second outage mail within the hour.
        health.Failed("AFAD", start.AddMinutes(40), new HttpRequestException());
        Assert.Equal(0, await At(60));
        Assert.Equal(1, await At(78));

        // When the SMTP server is down the state is kept, so the mail goes out on a later check.
        health.Succeeded("AFAD", start.AddMinutes(80));
        mail.Fail = true;
        await Assert.ThrowsAsync<IOException>(() => At(81));
        mail.Fail = false;
        Assert.Equal(1, await At(82));
        Assert.Equal(4, mail.Sent.Count);
    }

    [Fact]
    public async Task Notifications_page_has_a_separate_unticked_consent_box_and_links_the_notice()
    {
        var html = await _factory.CreateClient().GetStringAsync("/bildirimler");
        Assert.Matches("<input type=\"checkbox\" name=\"emailConsent\" required\\s*/?>", html);
        Assert.DoesNotContain("name=\"emailConsent\" checked", html);
        Assert.Contains("id=\"email-form\"", html);
        // Push and e-mail consent boxes both link the notice.
        Assert.Equal(2, Regex.Matches(html, "href=\"/aydinlatma-metni#bildirim\"").Count);
        Assert.Contains("name=\"provinces\" value=\"kahramanmaras\"", html);

        var en = await _factory.CreateClient().GetStringAsync("/en/notifications");
        Assert.Contains("href=\"/en/privacy#bildirim\"", en);

        var privacy = await _factory.CreateClient().GetStringAsync("/aydinlatma-metni");
        Assert.Contains("E-posta ile uyarı", privacy);
        Assert.Contains("48 saat", privacy);
        var privacyEn = await _factory.CreateClient().GetStringAsync("/en/privacy");
        Assert.Contains("Alerts by e-mail", privacyEn);
    }

    [Fact]
    public async Task Mail_settings_page_keeps_the_password_out_of_the_page()
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });
        var token = await TokenAsync(client, "/cms/giris");
        var login = await client.PostAsync("/cms/giris", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "login", ["__RequestVerificationToken"] = token, ["Input.Username"] = AdminUser, ["Input.Password"] = AdminPassword,
        }));
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
        var store = _factory.Services.GetRequiredService<MailSettingsStore>();

        var fields = new Dictionary<string, string>
        {
            ["_handler"] = "mail", ["Input.Host"] = "smtp.example.org", ["Input.Port"] = "587", ["Input.Security"] = "starttls",
            ["Input.Username"] = "kullanici", ["Input.FromAddress"] = "bildirim@example.org", ["Input.FromName"] = "Depremler",
            ["Input.AdminAddress"] = "yonetim@example.org", ["Input.AlertsEnabled"] = "true",
        };
        fields["__RequestVerificationToken"] = await TokenAsync(client, "/cms/e-posta");
        var save = await client.PostAsync("/cms/e-posta", new FormUrlEncodedContent(new Dictionary<string, string>(fields) { ["Input.Password"] = "smtp-gizli-sifre" }));
        var html = await save.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, save.StatusCode);
        Assert.Contains("Kaydedildi", html);
        Assert.DoesNotContain("smtp-gizli-sifre", html);
        Assert.Equal("smtp-gizli-sifre", store.Current.Password);

        // A blank password keeps the saved one; the page never shows it.
        fields["__RequestVerificationToken"] = await TokenAsync(client, "/cms/e-posta");
        await client.PostAsync("/cms/e-posta", new FormUrlEncodedContent(fields));
        Assert.Equal("smtp-gizli-sifre", store.Current.Password);
        var page = await client.GetStringAsync("/cms/e-posta");
        Assert.DoesNotContain("smtp-gizli-sifre", page);
        Assert.Contains("· kayıtlı", page);
        Assert.Contains("Onaylı abone", page);

        var test = await client.PostAsync("/cms/e-posta", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "mail-test", ["__RequestVerificationToken"] = await TokenAsync(client, "/cms/e-posta"),
        }));
        Assert.Contains("Deneme e-postası yonetim@example.org adresine gönderildi", await test.Content.ReadAsStringAsync());
        Assert.Contains(_factory.Mail.Sent, m => m.To == "yonetim@example.org" && m.Subject.Contains("deneme"));
    }

    [GeneratedRegex("name=\"__RequestVerificationToken\" value=\"([^\"]+)\"")]
    private static partial Regex TokenRegex();

    private static async Task<string> TokenAsync(HttpClient client, string url) =>
        TokenRegex().Match(await client.GetStringAsync(url)).Groups[1].Value;
}
