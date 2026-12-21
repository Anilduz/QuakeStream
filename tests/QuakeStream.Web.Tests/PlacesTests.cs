using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using QuakeStream.Core;
using QuakeStream.Web.Services;
using QuakeStream.Web.Services.Felt;
using QuakeStream.Web.Services.Places;

namespace QuakeStream.Web.Tests;

/// <summary>District pages, "deprem mi oldu?" pages and Turkish place-name endings.</summary>
public sealed class PlacesTests : IClassFixture<PlacesTests.Factory>
{
    private readonly Factory _factory;

    public PlacesTests(Factory factory) => _factory = factory;

    public sealed class Factory : WebApplicationFactory<Program>
    {
        private readonly string _dir = Directory.CreateTempSubdirectory("quakestream-places-").FullName;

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

    private static Earthquake At(string id, TimeSpan ago, double mag, double lat, double lon, string location, string? province, string? country = "TR", string provider = "AFAD") =>
        new(id, provider, DateTimeOffset.UtcNow - ago, mag, "ML", 7, lat, lon, location, province, null, country);

    private static Earthquake Yesilyurt(string id, TimeSpan ago, double mag = 3.1) =>
        At(id, ago, mag, 38.30, 38.25, "Yeşilyurt (Malatya)", "Malatya");

    private HttpClient Client() => _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private static string Text(string html) => WebUtility.HtmlDecode(html);

    // ---- Turkish endings ----

    [Theory]
    [InlineData("İstanbul", "İstanbul'da")]
    [InlineData("İzmir", "İzmir'de")]
    [InlineData("Muş", "Muş'ta")]
    [InlineData("Kars", "Kars'ta")]
    [InlineData("Van", "Van'da")]
    [InlineData("Ağrı", "Ağrı'da")]
    [InlineData("Iğdır", "Iğdır'da")]
    [InlineData("Rize", "Rize'de")]
    [InlineData("Kırşehir", "Kırşehir'de")]
    [InlineData("Tunceli", "Tunceli'de")]
    [InlineData("Bitlis", "Bitlis'te")]
    [InlineData("Sinop", "Sinop'ta")]
    [InlineData("Malatya", "Malatya'da")]
    [InlineData("Yeşilyurt", "Yeşilyurt'ta")]
    [InlineData("Tekirdağ", "Tekirdağ'da")]
    [InlineData("Elazığ", "Elazığ'da")]
    [InlineData("Gaziantep", "Gaziantep'te")]
    [InlineData("Kâhta", "Kâhta'da")]
    [InlineData("19 Mayıs", "19 Mayıs'ta")]
    [InlineData("Hakkari", "Hakkari'de")]
    [InlineData("Bingöl", "Bingöl'de")]
    [InlineData("Karabük", "Karabük'te")]
    public void Locative_follows_vowel_harmony_and_hardening(string name, string expected) =>
        Assert.Equal(expected, TurkishSuffix.Locative(name));

    [Fact]
    public void Locative_is_right_for_all_81_provinces()
    {
        const string expected =
            "Adana'da Adıyaman'da Afyonkarahisar'da Ağrı'da Aksaray'da Amasya'da Ankara'da Antalya'da Ardahan'da Artvin'de Aydın'da " +
            "Balıkesir'de Bartın'da Batman'da Bayburt'ta Bilecik'te Bingöl'de Bitlis'te Bolu'da Burdur'da Bursa'da Çanakkale'de Çankırı'da " +
            "Çorum'da Denizli'de Diyarbakır'da Düzce'de Edirne'de Elazığ'da Erzincan'da Erzurum'da Eskişehir'de Gaziantep'te Giresun'da " +
            "Gümüşhane'de Hakkari'de Hatay'da Iğdır'da Isparta'da İstanbul'da İzmir'de Kahramanmaraş'ta Karabük'te Karaman'da Kars'ta " +
            "Kastamonu'da Kayseri'de Kilis'te Kırıkkale'de Kırklareli'de Kırşehir'de Kocaeli'de Konya'da Kütahya'da Malatya'da Manisa'da " +
            "Mardin'de Mersin'de Muğla'da Muş'ta Nevşehir'de Niğde'de Ordu'da Osmaniye'de Rize'de Sakarya'da Samsun'da Şanlıurfa'da " +
            "Siirt'te Sinop'ta Şırnak'ta Sivas'ta Tekirdağ'da Tokat'ta Trabzon'da Tunceli'de Uşak'ta Van'da Yalova'da Yozgat'ta Zonguldak'ta";
        var expectedByName = expected.Split(' ').ToDictionary(s => s[..s.IndexOf('\'')]);
        Assert.Equal(81, expectedByName.Count);
        foreach (var p in Provinces.All)
        {
            Assert.Equal(expectedByName[p.Name], TurkishSuffix.Locative(p.Name));
        }
    }

    [Fact]
    public void Alias_addresses_use_the_right_ending()
    {
        Assert.Equal("/istanbul-da-deprem-mi-oldu", QuakeNow.PagePath(Provinces.Find("istanbul")!, "tr"));
        Assert.Equal("/izmir-de-deprem-mi-oldu", QuakeNow.PagePath(Provinces.Find("izmir")!, "tr"));
        Assert.Equal("/kahramanmaras-ta-deprem-mi-oldu", QuakeNow.PagePath(Provinces.Find("kahramanmaras")!, "tr"));
        Assert.Equal("/il/mus/deprem-mi-oldu", QuakeNow.PagePath(Provinces.Find("mus")!, "tr"));
        Assert.Equal("/en/province/istanbul/earthquake-now", QuakeNow.PagePath(Provinces.Find("istanbul")!, "en"));
    }

    // ---- District table ----

    [Fact]
    public void District_table_covers_all_provinces_with_plausible_centres()
    {
        Assert.Equal(973, Districts.All.Count);
        Assert.All(Provinces.All, p => Assert.NotEmpty(Districts.InProvince(p)));
        Assert.Equal(973, Districts.All.Select(d => Districts.PagePath(d, "tr")).Distinct().Count());
        foreach (var d in Districts.All)
        {
            var centre = ProvinceCentres.Of(d.Province);
            Assert.NotNull(centre);
            var km = QuakeStream.Core.Querying.Geo.DistanceKm(centre.Value.Lat, centre.Value.Lon, d.Latitude, d.Longitude);
            Assert.True(km < 200, $"{d.Name} ({d.Province.Name}) is {km:0} km from its province centre");
        }
    }

    [Fact]
    public void District_is_read_from_afad_and_kandilli_places()
    {
        var malatya = Provinces.Find("malatya")!;
        var yesilyurt = Districts.Find(malatya, "yesilyurt")!;
        Assert.Same(yesilyurt, Districts.NamedIn(Yesilyurt("a", TimeSpan.Zero)));
        Assert.Same(yesilyurt, Districts.NamedIn(At("k", TimeSpan.Zero, 2, 38.1, 38.0, "GOKDERE-YESILYURT (MALATYA)", null, null, "Kandilli")));
        Assert.Same(yesilyurt, Districts.NamedIn(new Earthquake("x", "AFAD", DateTimeOffset.UtcNow, 2, "ML", 5, 0, 0, "somewhere", "Malatya", "YEŞİLYURT", "TR")));
        Assert.Equal("Kars", Districts.NamedIn(At("k2", TimeSpan.Zero, 2, 40.6, 43.1, "MERKEZ (KARS)", null, null, "Kandilli"))?.Name);
        Assert.Null(Districts.NamedIn(At("s", TimeSpan.Zero, 2, 38, 26, "Ege Denizi", null, null)));
    }

    // ---- Answers ----

    [Fact]
    public void Answer_says_yes_with_time_place_and_magnitude_for_a_recent_quake()
    {
        var now = DateTimeOffset.UtcNow;
        var q = Yesilyurt("afad:1", TimeSpan.FromMinutes(12)) with { OccurredAt = now.AddMinutes(-12) };
        var answer = QuakeNow.Build([q], now, "tr");

        Assert.True(answer.Recent);
        Assert.StartsWith("Evet, 12 dakika önce (", answer.Sentence);
        Assert.EndsWith(" TSİ) Malatya Yeşilyurt'ta M3.1 büyüklüğünde deprem oldu.", answer.Sentence);

        var en = QuakeNow.Build([q], now, "en");
        Assert.StartsWith("Yes, 12 minutes ago (", en.Sentence);
        Assert.EndsWith("UTC) an M3.1 earthquake struck Yeşilyurt, Malatya.", en.Sentence);
    }

    [Fact]
    public void Answer_says_no_and_names_the_latest_when_nothing_recent()
    {
        var now = DateTimeOffset.UtcNow;
        var older = At("afad:2", TimeSpan.Zero, 2.7, 36.7, 27.7, "Datça (Muğla)", "Muğla") with { OccurredAt = now.AddHours(-3) };
        var tiny = Yesilyurt("afad:3", TimeSpan.Zero, 1.4) with { OccurredAt = now.AddMinutes(-5) };
        var abroad = At("us:1", TimeSpan.Zero, 5.0, 35, 139, "Honshu, Japan", null, "JP", "USGS") with { OccurredAt = now.AddMinutes(-2) };

        var answer = QuakeNow.Build([older, tiny, abroad], now, "tr");
        Assert.False(answer.Recent);
        Assert.StartsWith("Son 1 saatte Türkiye'de M2.5 ve üzeri deprem kaydedilmedi; en son 3 saat önce (", answer.Sentence);
        Assert.EndsWith("Muğla Datça'da M2.7 büyüklüğünde deprem oldu.", answer.Sentence);
        Assert.Equal(2, answer.Last24h.Count);

        // A province answer counts every event, however small.
        var malatya = QuakeNow.Build([older, tiny], now, "tr", Provinces.Find("malatya"));
        Assert.True(malatya.Recent);
        Assert.StartsWith("Evet, 5 dakika önce", malatya.Sentence);

        var muş = QuakeNow.Build([older], now, "tr", Provinces.Find("mus"));
        Assert.Equal("Son 30 günde Muş'ta deprem kaydedilmedi.", muş.Sentence);
        Assert.Equal("Son 30 günde Türkiye'de M2.5 ve üzeri deprem kaydedilmedi.", QuakeNow.Build([], now, "tr").Sentence);
        Assert.Equal("No earthquake of M2.5 or more was recorded in Türkiye in the last 30 days.", QuakeNow.Build([], now, "en").Sentence);
    }

    [Fact]
    public void Faq_json_ld_is_valid_json_with_questions_and_answers()
    {
        var now = DateTimeOffset.UtcNow;
        var answer = QuakeNow.Build([Yesilyurt("afad:4", TimeSpan.Zero) with { OccurredAt = now.AddMinutes(-3) }], now, "tr");
        var json = QuakeNow.FaqJsonLd(QuakeNow.Faqs(answer, "tr", null));
        using var doc = JsonDocument.Parse(json);
        Assert.Equal("FAQPage", doc.RootElement.GetProperty("@type").GetString());
        var items = doc.RootElement.GetProperty("mainEntity").EnumerateArray().ToList();
        Assert.InRange(items.Count, 2, 4);
        Assert.All(items, i =>
        {
            Assert.Equal("Question", i.GetProperty("@type").GetString());
            Assert.False(string.IsNullOrWhiteSpace(i.GetProperty("name").GetString()));
            Assert.Equal("Answer", i.GetProperty("acceptedAnswer").GetProperty("@type").GetString());
        });
        Assert.Equal(answer.Sentence, items[0].GetProperty("acceptedAnswer").GetProperty("text").GetString());
        Assert.Contains("Son 24 saatte Türkiye'de 1 deprem kaydedildi", items[1].GetProperty("acceptedAnswer").GetProperty("text").GetString());
        Assert.Contains("AFAD", items[2].GetProperty("acceptedAnswer").GetProperty("text").GetString());
    }

    // ---- Pages ----

    [Fact]
    public async Task District_page_lists_named_and_nearby_events_and_is_indexable()
    {
        Seed(Yesilyurt("afad:p1", TimeSpan.FromHours(2), 3.4),
            At("kandilli:p2", TimeSpan.FromDays(10), 2.1, 38.31, 38.27, "GOKDERE-YESILYURT (MALATYA)", null, null, "Kandilli"));
        var client = Client();

        var html = await client.GetStringAsync("/il/malatya/yesilyurt");
        Assert.Contains("<h1>Yeşilyurt depremleri</h1>", html);
        Assert.Contains("<link rel=\"canonical\" href=\"https://deprem.example.org/il/malatya/yesilyurt\"", html);
        Assert.Contains("hreflang=\"en\" href=\"https://deprem.example.org/en/province/malatya/yesilyurt\"", html);
        Assert.Contains("/deprem/afad/p1", html);
        Assert.Contains("/deprem/kandilli/p2", html);
        Assert.Contains("href=\"/il/malatya\"", html);
        Assert.Contains("href=\"/malatya-da-deprem-mi-oldu\"", html);
        Assert.DoesNotContain("noindex", html);
        AssertJsonLdParses(html);

        Assert.Contains("Earthquakes in Yeşilyurt", await client.GetStringAsync("/en/province/malatya/yesilyurt"));

        var redirect = await client.GetAsync("/il/MALATYA/Yeşilyurt");
        Assert.Equal("/il/malatya/yesilyurt", redirect.Headers.Location?.AbsolutePath);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/il/malatya/atlantis")).StatusCode);

        var province = await client.GetStringAsync("/il/malatya");
        Assert.Contains("href=\"/il/malatya/yesilyurt\"", province);
        Assert.Contains("href=\"/il/malatya/battalgazi\"", province);

        var sitemap = await client.GetStringAsync("/sitemap-pages.xml");
        Assert.Contains("<loc>https://deprem.example.org/il/malatya/yesilyurt</loc>", sitemap);
        Assert.Contains("<loc>https://deprem.example.org/malatya-da-deprem-mi-oldu</loc>", sitemap);
        Assert.Contains("<loc>https://deprem.example.org/az-once-deprem-mi-oldu</loc>", sitemap);
        Assert.DoesNotContain("/il/ardahan/", sitemap);
    }

    [Fact]
    public async Task Quiet_district_page_renders_but_is_noindex()
    {
        var response = await Client().GetAsync("/il/ardahan/posof");
        var html = await response.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("<h1>Posof depremleri</h1>", html);
        Assert.Contains("<meta name=\"robots\" content=\"noindex, follow\"", html);
        Assert.Contains("Son 30 günde bu ilçede ve yakınında kayıtlı deprem yok.", html);
    }

    [Fact]
    public async Task Question_page_answers_on_top_with_faq_and_a_short_cache()
    {
        Seed(At("afad:q1", TimeSpan.FromMinutes(7), 3.8, 40.98, 28.9, "Bakırköy (İstanbul)", "İstanbul"));
        var client = Client();

        var response = await client.GetAsync("/az-once-deprem-mi-oldu");
        var html = Text(await response.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("<h1>Az önce deprem mi oldu?</h1>", html);
        Assert.Matches(new Regex("Evet, \\d+ dakika önce \\([^)]*TSİ\\) İstanbul Bakırköy'de M3.8 büyüklüğünde deprem oldu."), html);
        Assert.Contains("\"@type\":\"FAQPage\"", html);
        Assert.Contains("Deprem olduğunu nereden öğrenebilirim?", html);
        Assert.Contains("max-age=30", response.Headers.CacheControl?.ToString());
        AssertJsonLdParses(html);
        var again = await client.GetAsync("/az-once-deprem-mi-oldu");
        Assert.NotNull(again.Headers.Age); // served from the output cache
        Assert.False(again.Headers.Contains("Set-Cookie"));

        var city = Text(await client.GetStringAsync("/istanbul-da-deprem-mi-oldu"));
        Assert.Contains("<h1>İstanbul'da deprem mi oldu?</h1>", city);
        Assert.Contains("<link rel=\"canonical\" href=\"https://deprem.example.org/istanbul-da-deprem-mi-oldu\"", city);
        Assert.Contains("hreflang=\"en\" href=\"https://deprem.example.org/en/province/istanbul/earthquake-now\"", city);

        var long_ = await client.GetAsync("/il/istanbul/deprem-mi-oldu");
        Assert.Equal("/istanbul-da-deprem-mi-oldu", long_.Headers.Location?.AbsolutePath);

        var en = Text(await client.GetStringAsync("/en/was-there-an-earthquake-just-now"));
        Assert.Contains("Yes, ", en);
        Assert.Contains("an M3.8 earthquake struck Bakırköy, İstanbul.", en);
    }

    [Fact]
    public async Task Province_question_page_says_no_when_the_last_event_is_old()
    {
        Seed(At("afad:q2", TimeSpan.FromHours(3), 2.2, 42.0, 35.1, "Sinop (Sinop)", "Sinop"));
        var html = Text(await Client().GetStringAsync("/il/sinop/deprem-mi-oldu"));
        Assert.Contains("<h1>Sinop'ta deprem mi oldu?</h1>", html);
        Assert.Contains("Son 1 saatte Sinop'ta deprem kaydedilmedi; en son 3 saat önce (", html);
        Assert.DoesNotContain("noindex", html);

        var quiet = Text(await Client().GetStringAsync("/il/kilis/deprem-mi-oldu"));
        Assert.Contains("Son 30 günde Kilis'te deprem kaydedilmedi.", quiet);
        Assert.Contains("noindex", quiet);
        Assert.Equal(HttpStatusCode.NotFound, (await Client().GetAsync("/il/atlantis/deprem-mi-oldu")).StatusCode);
    }

    [Fact]
    public async Task Map_footer_links_to_the_question_page()
    {
        var html = await Client().GetStringAsync("/");
        Assert.Contains("href=\"/az-once-deprem-mi-oldu\"", html);
    }

    private static void AssertJsonLdParses(string html)
    {
        var blocks = Regex.Matches(html, "<script type=\"application/ld\\+json\">(.*?)</script>", RegexOptions.Singleline);
        Assert.NotEmpty(blocks);
        foreach (Match m in blocks)
        {
            using var doc = JsonDocument.Parse(m.Groups[1].Value);
            Assert.Equal("https://schema.org", doc.RootElement.GetProperty("@context").GetString());
        }
    }
}
