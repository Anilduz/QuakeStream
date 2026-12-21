using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using QuakeStream.Core;
using QuakeStream.Core.Storage;
using QuakeStream.Web.Services;
using QuakeStream.Web.Services.Felt;

namespace QuakeStream.Web.Tests;

/// <summary>"Hissettim" reports: consent, coarse location, the display threshold and the 7-day window.</summary>
public sealed partial class FeltTests : IClassFixture<FeltTests.Factory>
{
    private const string AdminUser = "yonetici";
    private const string AdminPassword = "test-sifresi-12345";
    private readonly Factory _factory;

    public FeltTests(Factory factory) => _factory = factory;

    public sealed class Factory : WebApplicationFactory<Program>
    {
        private readonly string _dir = Directory.CreateTempSubdirectory("quakestream-felt-").FullName;

        protected override void ConfigureWebHost(IWebHostBuilder builder) =>
            builder
                .UseSetting("QuakeStream:Mode", "Standalone")
                .UseSetting("Storage:Path", Path.Combine(_dir, "test.db"))
                .UseSetting("Site:BaseUrl", "https://deprem.example.org")
                .UseSetting("Admin:Username", AdminUser)
                .UseSetting("Admin:Password", AdminPassword)
                .UseSetting("Felt:PerAddressPerHour", "1000")
                .ConfigureServices(services => services.RemoveAll<IHostedService>());

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(_dir, true); } catch (IOException) { }
        }
    }

    [GeneratedRegex("name=\"__RequestVerificationToken\" value=\"([^\"]+)\"")]
    private static partial Regex TokenRegex();

    private HttpClient Client() => _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });

    private Earthquake Seed(string id, double daysAgo = 0)
    {
        var q = new Earthquake(id, "AFAD", DateTimeOffset.UtcNow.AddDays(-daysAgo).AddMinutes(-10), 4.8, "MW", 9, 39.2185, 28.1702, "Sındırgı (Balıkesir)", "Balıkesir");
        _factory.Services.GetRequiredService<QuakeFeed>().Apply(q, false);
        _factory.Services.GetRequiredService<EarthquakeStore>().Upsert(q);
        return q;
    }

    private static string PagePath(Earthquake q) => "/deprem/afad/" + q.Id["afad:".Length..];

    private async Task<(HttpStatusCode Status, string? Result)> PostAsync(HttpClient client, Earthquake q, Dictionary<string, string> fields, bool json = true)
    {
        var token = TokenRegex().Match(await client.GetStringAsync(PagePath(q)));
        if (!token.Success)
        {
            // The page shows no form (closed or already reported); any open event's form gives this browser a valid token.
            token = TokenRegex().Match(await client.GetStringAsync(PagePath(Seed("afad:felt-open"))));
        }

        fields["__RequestVerificationToken"] = token.Groups[1].Value;
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/quakes/afad/" + q.Id["afad:".Length..] + "/felt") { Content = new FormUrlEncodedContent(fields) };
        if (json)
        {
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        }

        var response = await client.SendAsync(request);
        if (!json)
        {
            return (response.StatusCode, response.Headers.Location?.OriginalString);
        }

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return (response.StatusCode, doc.RootElement.GetProperty("result").GetString());
    }

    private async Task<List<(int Lat, int Lon, int Mmi)>> RowsAsync(string quakeId)
    {
        var db = _factory.Services.GetRequiredService<QuakeDatabase>();
        await using var c = new SqliteConnection(db.ConnectionString);
        await c.OpenAsync();
        await using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT cell_lat, cell_lon, mmi FROM felt_reports WHERE quake_id = $q";
        cmd.Parameters.AddWithValue("$q", quakeId);
        await using var r = await cmd.ExecuteReaderAsync();
        var list = new List<(int, int, int)>();
        while (await r.ReadAsync())
        {
            list.Add((r.GetInt32(0), r.GetInt32(1), r.GetInt32(2)));
        }

        return list;
    }

    [Fact]
    public async Task Report_without_consent_is_rejected_and_not_stored()
    {
        var q = Seed("afad:felt-1");
        var client = Client();

        var (status, result) = await PostAsync(client, q, new() { ["intensity"] = "orta", ["province"] = "balikesir", ["lang"] = "tr" });

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal(FeltResult.Consent, result);
        Assert.Empty(await RowsAsync(q.Id));
    }

    [Fact]
    public async Task Page_has_the_form_with_an_unticked_consent_box_and_privacy_link()
    {
        var q = Seed("afad:felt-2");
        var html = await Client().GetStringAsync(PagePath(q));

        Assert.Contains("id=\"hissettim\"", html);
        Assert.Contains("name=\"consent\" value=\"true\" required", html);
        Assert.DoesNotMatch("name=\"consent\"[^>]*checked", html);
        Assert.Contains("/aydinlatma-metni#hissettim", html);
        Assert.Contains("Konumumu kullan", html);
        Assert.Contains("action=\"/api/quakes/afad/felt-2/felt\"", html);

        var en = await Client().GetStringAsync("/en/earthquake/afad/felt-2");
        Assert.Contains("Did you feel it?", en);
        Assert.Contains("/en/privacy#hissettim", en);
    }

    [Fact]
    public async Task Coordinates_are_rounded_to_a_coarse_cell_before_storage()
    {
        var q = Seed("afad:felt-3");
        var client = Client();

        var (status, result) = await PostAsync(client, q, new()
        {
            ["intensity"] = "guclu", ["lat"] = "39.48765", ["lon"] = "28.04321", ["consent"] = "true", ["lang"] = "tr",
        });

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(FeltResult.Ok, result);
        Assert.Equal([(395, 280, 6)], await RowsAsync(q.Id));

        // The table has no column that could hold an exact position, an address or a browser.
        var db = _factory.Services.GetRequiredService<QuakeDatabase>();
        await using var c = new SqliteConnection(db.ConnectionString);
        await c.OpenAsync();
        await using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT name FROM pragma_table_info('felt_reports')";
        var columns = new List<string>();
        await using (var r = await cmd.ExecuteReaderAsync())
        {
            while (await r.ReadAsync())
            {
                columns.Add(r.GetString(0));
            }
        }

        Assert.Equal(["id", "quake_id", "cell_lat", "cell_lon", "mmi", "created_at"], columns);

        // Same browser, same event: refused by the cookie flag.
        var (again, againResult) = await PostAsync(client, q, new() { ["intensity"] = "hafif", ["province"] = "balikesir", ["consent"] = "true" });
        Assert.Equal(HttpStatusCode.Conflict, again);
        Assert.Equal(FeltResult.Already, againResult);
        Assert.Single(await RowsAsync(q.Id));
    }

    [Fact]
    public void Cells_round_to_a_tenth_of_a_degree()
    {
        Assert.Equal(new FeltCell(392, 282), FeltCell.From(39.2185, 28.1702));
        Assert.Equal(new FeltCell(-337, -704), FeltCell.From(-33.6543, -70.35));
        Assert.Equal(39.2, FeltCell.From(39.2185, 28.1702).Lat);
        Assert.Equal(81, ProvinceCentres.Count);
        Assert.All(Provinces.All, p => Assert.NotNull(ProvinceCentres.Of(p)));
    }

    [Fact]
    public async Task Province_path_works_without_javascript_and_redirects_back()
    {
        var q = Seed("afad:felt-4");
        var client = Client();

        var (status, location) = await PostAsync(client, q, new() { ["intensity"] = "hafif", ["province"] = "manisa", ["consent"] = "on", ["lang"] = "en" }, json: false);

        Assert.Equal(HttpStatusCode.Redirect, status);
        Assert.Equal("/en/earthquake/afad/felt-4?hissettim=ok#hissettim", location);
        Assert.Equal([(386, 274, 3)], await RowsAsync(q.Id));

        var html = await client.GetStringAsync("/en/earthquake/afad/felt-4?hissettim=ok");
        Assert.Contains("Thank you, your report was received.", html);
        Assert.DoesNotContain("id=\"felt-form\"", html);
    }

    [Fact]
    public async Task Threshold_hides_cells_with_fewer_than_three_reports()
    {
        var q = Seed("afad:felt-5");
        var store = _factory.Services.GetRequiredService<FeltStore>();
        foreach (var mmi in new[] { 3, 5, 6 })
        {
            await store.AddAsync(q.Id, FeltCell.From(39.65, 27.89), mmi);
        }

        await store.AddAsync(q.Id, FeltCell.From(38.42, 27.14), 3);
        await store.AddAsync(q.Id, FeltCell.From(38.42, 27.14), 3);

        var json = await Client().GetStringAsync("/api/quakes/afad/felt-5/felt");
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        Assert.Equal(5, root.GetProperty("total").GetInt32());
        var cells = root.GetProperty("cells").EnumerateArray().ToList();
        var cell = Assert.Single(cells);
        Assert.Equal(39.7, cell.GetProperty("lat").GetDouble());
        Assert.Equal(27.9, cell.GetProperty("lon").GetDouble());
        Assert.Equal(3, cell.GetProperty("count").GetInt32());
        Assert.Equal(5, cell.GetProperty("mmi").GetDouble());
        Assert.DoesNotContain("38.4", json);

        var html = await Client().GetStringAsync(PagePath(q));
        Assert.Contains("5 kişi hissettiğini bildirdi, en uzak", html);
        Assert.Contains("id=\"felt-map\"", html);

        Assert.Equal(HttpStatusCode.NotFound, (await Client().GetAsync("/api/quakes/afad/nope/felt")).StatusCode);
    }

    [Fact]
    public void Summary_applies_the_threshold_and_median()
    {
        var q = new Earthquake("x", "AFAD", DateTimeOffset.UtcNow, 5, "MW", 10, 39, 28, "Test");
        var a = FeltCell.From(39.1, 28.1);
        var b = FeltCell.From(40, 29);
        var s = FeltSummary.Build(q, [(a, 3), (a, 7), (a, 5), (a, 6), (b, 7), (b, 7)]);
        Assert.Equal(6, s.Total);
        var only = Assert.Single(s.Cells);
        Assert.Equal(5.5, only.Mmi);
        Assert.Equal(4, only.Count);
        Assert.Equal(only.DistanceKm, s.FarthestKm);
    }

    [Fact]
    public async Task Reports_for_quakes_older_than_seven_days_are_rejected()
    {
        var q = Seed("afad:felt-6", daysAgo: 8);
        var client = Client();

        var html = await client.GetStringAsync(PagePath(q));
        Assert.DoesNotContain("id=\"felt-form\"", html);
        Assert.Contains("7 günden eski", html);

        var (status, result) = await PostAsync(client, q, new() { ["intensity"] = "orta", ["province"] = "balikesir", ["consent"] = "true" });
        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal(FeltResult.Closed, result);
        Assert.Empty(await RowsAsync(q.Id));
    }

    [Fact]
    public async Task Report_without_a_valid_form_token_is_rejected()
    {
        var q = Seed("afad:felt-7");
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/quakes/afad/felt-7/felt")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["intensity"] = "orta", ["province"] = "balikesir", ["consent"] = "true" }),
        };
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        var response = await Client().SendAsync(request);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(FeltResult.Invalid, await response.Content.ReadAsStringAsync());
        Assert.Empty(await RowsAsync(q.Id));
    }

    [Fact]
    public async Task Admin_lists_counts_and_deletes_reports_of_a_quake()
    {
        var q = Seed("afad:felt-8");
        var store = _factory.Services.GetRequiredService<FeltStore>();
        await store.AddAsync(q.Id, FeltCell.From(39.2, 28.1), 5);
        await store.AddAsync(q.Id, FeltCell.From(39.2, 28.1), 6);

        var client = Client();
        Assert.Equal(HttpStatusCode.Redirect, (await client.GetAsync("/cms/hissettim")).StatusCode);

        var login = TokenRegex().Match(await client.GetStringAsync("/cms/giris")).Groups[1].Value;
        await client.PostAsync("/cms/giris", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "login", ["__RequestVerificationToken"] = login, ["Input.Username"] = AdminUser, ["Input.Password"] = AdminPassword,
        }));

        var page = await client.GetStringAsync("/cms/hissettim");
        Assert.Contains("afad:felt-8", page);

        var response = await client.PostAsync("/cms/hissettim", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "felt-delete", ["__RequestVerificationToken"] = TokenRegex().Match(page).Groups[1].Value, ["quake"] = q.Id,
        }));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("2 bildirim silindi", await response.Content.ReadAsStringAsync());
        Assert.Empty(await RowsAsync(q.Id));
    }
}
