using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using QuakeStream.Core;
using QuakeStream.Web.Components.Pages;
using QuakeStream.Web.Components.Shared;
using QuakeStream.Web.Services;

namespace QuakeStream.Web.Tests;

/// <summary>UI tests for the live map page, rendered with bUnit (JS interop is stubbed).</summary>
public sealed class HomeTests : BunitContext
{
    private readonly QuakeFeed _feed = new();
    private readonly BunitJSModuleInterop _map;

    public HomeTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        _map = JSInterop.SetupModule("./js/quakeMap.js");
        _map.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton(_feed);
        Services.AddSingleton(Options.Create(new MapOptions()));
        Services.AddSingleton<Microsoft.Extensions.Configuration.IConfiguration>(new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build());
        Services.AddSingleton(new QuakeStream.Web.Admin.AnalyticsSettings(new QuakeStream.Core.Storage.QuakeDatabase(null), new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build(), Microsoft.Extensions.Logging.Abstractions.NullLogger<QuakeStream.Web.Admin.AnalyticsSettings>.Instance));
        _feed.Load([
            Quake("afad:1", 4.6, "Sındırgı (Balıkesir)", "Balıkesir", depth: 8, hoursAgo: 1),
            Quake("afad:2", 2.4, "Datça (Muğla)", "Muğla", depth: 15, hoursAgo: 30),
            Quake("afad:3", 1.2, "Kula (Manisa)", "Manisa", depth: 5, hoursAgo: 2),
            Quake("kandilli:4", 3.1, "SINDIRGI (BALIKESIR)", null, depth: 40, hoursAgo: 24 * 10),
        ]);
        _feed.SetState(FeedState.Live);
    }

    private static Earthquake Quake(string id, double mag, string location, string? province, double depth, int hoursAgo) =>
        new(id, id.StartsWith("afad") ? "AFAD" : "Kandilli", DateTimeOffset.UtcNow.AddHours(-hoursAgo), mag, "ML", depth, 39.2, 28.1, location, province);

    private static string[] ListedIds(IRenderedComponent<MapApp> page) =>
        page.FindAll("ol[aria-label=Depremler] li a.share").Select(a => a.GetAttribute("href")!).ToArray();

    [Fact]
    public void Lists_events_in_the_default_window_above_the_default_magnitude()
    {
        var page = Render<MapApp>();

        // Default: last 7 days, M2.0+. The M1.2 event and the 10-day-old event are filtered out.
        Assert.Equal(["/deprem/afad/1", "/deprem/afad/2"], ListedIds(page));
        Assert.Contains("● canlı", page.Find(".state").TextContent);
    }

    [Fact]
    public void Time_range_and_depth_filters_update_the_list()
    {
        var page = Render<MapApp>();

        page.FindAll(".seg button").Single(b => b.TextContent == "30 gün").Click();
        Assert.Equal(3, ListedIds(page).Length);

        page.Find("select.f-depth").Change("deep");
        Assert.Equal(["/deprem/kandilli/4"], ListedIds(page));
    }

    [Fact]
    public void Province_filter_groups_afad_and_kandilli_spellings()
    {
        var page = Render<MapApp>();
        page.FindAll(".seg button").Single(b => b.TextContent == "30 gün").Click();

        var options = page.Find("select.f-province").QuerySelectorAll("option").Select(o => o.TextContent).ToList();
        Assert.Contains("Balıkesir (2)", options);
        Assert.DoesNotContain(options, o => o.StartsWith("BALIKESIR"));

        page.Find("select.f-province").Change("balikesir");
        Assert.Equal(["/deprem/afad/1", "/deprem/kandilli/4"], ListedIds(page));
    }

    [Fact]
    public void Location_needs_a_separate_unticked_consent_box_and_links_the_privacy_notice()
    {
        var page = Render<MapApp>();

        var consent = page.FindAll(".consent input[type=checkbox]").First();
        Assert.False(consent.HasAttribute("checked"));
        var button = page.FindAll("button").Single(b => b.TextContent.Contains("Konumumu kullan"));
        Assert.True(button.HasAttribute("disabled"));
        Assert.NotNull(page.Find("a[href='/aydinlatma-metni']"));

        consent.Change(true);
        button = page.FindAll("button").Single(b => b.TextContent.Contains("Konumumu kullan"));
        Assert.False(button.HasAttribute("disabled"));
    }

    [Fact]
    public void Shows_nearby_events_with_distance_after_location_is_shared()
    {
        _map.Setup<GeoPosition>("requestLocation").SetResult(new GeoPosition(39.2, 28.1, null));
        var page = Render<MapApp>();

        page.FindAll(".consent input[type=checkbox]").First().Change(true);
        page.FindAll("button").Single(b => b.TextContent.Contains("Konumumu kullan")).Click();

        page.WaitForAssertion(() => Assert.Contains("km uzakta", page.Markup));
        Assert.NotNull(page.FindAll("button").SingleOrDefault(b => b.TextContent.Contains("Konumu unut")));
    }

    [Fact]
    public void New_strong_event_shows_an_alert_and_joins_the_list()
    {
        var page = Render<MapApp>();

        _feed.Apply(Quake("afad:9", 5.2, "Akhisar (Manisa)", "Manisa", depth: 10, hoursAgo: 0), isRevision: false);

        page.WaitForAssertion(() => Assert.Contains("Akhisar", page.Find(".alert").TextContent));
        Assert.Equal("/deprem/afad/9", ListedIds(page)[0]);
    }

    [Fact]
    public void Mobile_sheet_handle_toggles_the_panel()
    {
        var page = Render<MapApp>();
        var handle = page.Find(".sheet-handle");
        Assert.Equal("false", handle.GetAttribute("aria-expanded"));

        handle.Click();
        Assert.Contains("open", page.Find("aside.panel").ClassList);
        Assert.Equal("true", page.Find(".sheet-handle").GetAttribute("aria-expanded"));
    }
}
