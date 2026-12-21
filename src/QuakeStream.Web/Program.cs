using Microsoft.Extensions.DependencyInjection.Extensions;
using QuakeStream.Core.Hosting;
using QuakeStream.Core.Ingestion;
using QuakeStream.Core.Storage;
using QuakeStream.Web.Admin;
using QuakeStream.Web.Components;
using QuakeStream.Web.Services;
using QuakeStream.Web.Services.Mail;
using QuakeStream.Web.Services.Felt;
using QuakeStream.Web.Services.Embed;
using QuakeStream.Web.Services.Push;
using QuakeStream.Web.Services.Places;
using QuakeStream.Web.Services.Social;
using QuakeStream.Web.Services.Archive;

var builder = WebApplication.CreateBuilder(args);

// Server-only overrides (for example Map:CartoApiKey). Not in the repo, never overwritten by a deploy.
// The file is edited by hand on the server, so a typo must not keep the whole site from starting:
// an unreadable file is skipped and reported in the admin log instead.
var localSettingsError = LocalSettings.Add(builder.Configuration, builder.Environment.ContentRootPath);

builder.AddServiceDefaults();

// Write Turkish characters as-is ("Balıkesir", not "Bal&#x131;kesir"): readable source and cleaner previews.
builder.Services.AddSingleton(System.Text.Encodings.Web.HtmlEncoder.Create(System.Text.Unicode.UnicodeRanges.All));

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

builder.Services.Configure<MapOptions>(builder.Configuration.GetSection("Map"));
builder.Services.AddSingleton<QuakeFeed>();

// Standalone: poll AFAD/Kandilli/USGS inside this process, no separate API. Used for single-site hosting.
var standalone = string.Equals(builder.Configuration["QuakeStream:Mode"], "Standalone", StringComparison.OrdinalIgnoreCase);
if (standalone)
{
    builder.Services.AddOpenTelemetry()
        .WithMetrics(m => m.AddMeter(QuakeTelemetry.Name))
        .WithTracing(t => t.AddSource(QuakeTelemetry.Name));
    builder.Services.AddQuakeIngestion(builder.Configuration);
    builder.Services.AddSingleton<IQuakeNotifier>(sp => sp.GetRequiredService<QuakeFeed>());
    builder.Services.AddQuakePublicApi();
    builder.Services.AddOpenApi();
}
else
{
    builder.Services.AddHostedService<HubFeedConnection>();
}

// Admin panel (/cms): cookie login, accounts and the application log in the same SQLite file.
builder.Services.TryAddSingleton(new QuakeDatabase(null));
builder.Services.AddHttpContextAccessor();
builder.Services.AddSingleton(new LocalSettingsProblem(localSettingsError));
builder.Services.AddSingleton<LogStore>();
builder.Services.TryAddSingleton(TimeProvider.System);
builder.Services.AddSingleton<StorageUsage>();
builder.Services.AddSingleton<MaintenanceStore>();
builder.Services.AddSingleton<AppRestarter>();
builder.Services.AddSingleton<AnalyticsSettings>();

// Light mode for traffic spikes: count interactive visitors, cache the static map page briefly.
builder.Services.AddSingleton<TrafficGuard>();
builder.Services.AddScoped<Microsoft.AspNetCore.Components.Server.Circuits.CircuitHandler, TrafficCircuitHandler>();
builder.Services.AddOutputCache(o => o.AddPolicy(LitePageCachePolicy.Name, new LitePageCachePolicy()));
// Web Push: alerts reach subscribers even when the site is closed (only with their explicit consent).
builder.Services.AddSingleton<SiteAddress>();
builder.Services.AddSingleton<PushStore>();
builder.Services.AddSingleton<PushDispatcher>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<PushDispatcher>());
// No request logging: push addresses identify a subscriber's browser.
builder.Services.AddHttpClient(PushDispatcher.HttpClientName, c => c.Timeout = TimeSpan.FromSeconds(15)).RemoveAllLoggers();
// Telegram and X: notable new earthquakes are posted once the owner enters the keys in /cms/paylasim.
builder.Services.AddSingleton<SocialStore>();
builder.Services.AddSingleton<SocialPoster>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<SocialPoster>());
// No request logging: Telegram puts the bot token in the address.
builder.Services.AddHttpClient(SocialPoster.HttpClientName, c => c.Timeout = TimeSpan.FromSeconds(20)).RemoveAllLoggers();
// E-mail alerts (double opt-in) and source outage mails; SMTP settings in /cms/e-posta.
builder.Services.AddMailAlerts();
// "Hissettim" reports: a 0.1° cell and an intensity per report, only with explicit consent; deleted after 90 days.
builder.Services.AddSingleton<FeltStore>();
builder.Services.AddSingleton<FeltLimiter>();
builder.Services.AddHostedService<FeltCleanup>();
builder.Services.AddSingleton<ILoggerProvider, LogStoreProvider>();
builder.Services.AddAdminPanel(builder.Configuration, builder.Environment);
// Embeddable widgets (/embed/...) and per-event share images (/og/...).
builder.Services.AddEmbeds();
// Permanent pages for significant earthquakes (/deprem/2026-12-21-malatya-yesilyurt-4-8), sitemaps per year, IndexNow.
builder.Services.AddQuakeArchive(builder.Configuration);

// Compress HTML, JSON, XML and RSS made at request time (static assets are precompressed at build).
// Admin pages are left out: they carry antiforgery tokens and are not worth the BREACH risk.
builder.Services.AddResponseCompression(o =>
{
    o.EnableForHttps = true;
    o.Providers.Add<Microsoft.AspNetCore.ResponseCompression.BrotliCompressionProvider>();
    o.Providers.Add<Microsoft.AspNetCore.ResponseCompression.GzipCompressionProvider>();
    o.MimeTypes = Microsoft.AspNetCore.ResponseCompression.ResponseCompressionDefaults.MimeTypes
        .Concat(["application/rss+xml", "application/geo+json", "image/svg+xml"]);
});
builder.Services.Configure<Microsoft.AspNetCore.ResponseCompression.BrotliCompressionProviderOptions>(o => o.Level = System.IO.Compression.CompressionLevel.Fastest);
builder.Services.Configure<Microsoft.AspNetCore.ResponseCompression.GzipCompressionProviderOptions>(o => o.Level = System.IO.Compression.CompressionLevel.Fastest);

var app = builder.Build();

// Moving to SQL Server: copy the old SQLite file over once, before anything reads settings.
await QuakeStream.Web.Admin.SqliteImport.RunAsync(app.Services);

await app.Services.GetRequiredService<TrafficGuard>().LoadAsync();
await app.Services.GetRequiredService<QuakeStream.Web.Admin.SiteDomain>().LoadAsync();
await app.Services.GetRequiredService<QuakeStream.Web.Admin.Turnstile>().LoadAsync();
await app.Services.GetRequiredService<QuakeStream.Web.Admin.AdminOrder>().LoadAsync();
await app.Services.GetRequiredService<PushStore>().LoadAsync();
await app.Services.GetRequiredService<SocialStore>().LoadAsync();
await app.Services.LoadMailAlertsAsync();

if (localSettingsError is not null)
{
    app.Logger.LogError("{Problem}", localSettingsError);
}

if (standalone)
{
    // The worker pushes straight into the feed, so it is live from the first request.
    app.Services.GetRequiredService<QuakeFeed>().SetState(FeedState.Live);
}

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    app.UseHsts();
}

// Old address and www go to the main domain once it is switched on in /cms/alan-adi.
app.UseSiteDomainRedirect();

// Friendly 404 page for the site; API callers keep plain status codes.
app.UseWhen(
    ctx => !ctx.Request.Path.StartsWithSegments("/api") && !ctx.Request.Path.StartsWithSegments("/healthz"),
    branch => branch.UseStatusCodePagesWithReExecute("/bulunamadi"));

app.UseWhen(
    ctx => !ctx.Request.Path.StartsWithSegments("/cms") && !ctx.Request.Path.StartsWithSegments("/hubs") && !ctx.Request.Path.StartsWithSegments("/_blazor"),
    branch => branch.UseResponseCompression());

// Routing must come after the re-execute middleware so the 404 page is routed on re-execution.
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();

app.UseHttpsRedirection();

app.Use((ctx, next) =>
{
    ctx.RequestServices.GetRequiredService<SiteAddress>().Learn(ctx.Request);
    return next(ctx);
});

// Visitors get a 503 page while maintenance is on; /cms, /healthz and static files stay available.
app.UseMaintenanceMode();
app.UseQuakeArchiveRedirects();
if (standalone)
{
    app.UseQuakePublicApi();
}
else
{
    app.UseOutputCache();
}

app.UseAntiforgery();
app.MapStaticAssets();
app.MapGet("/cms/bakim/onizleme", async (MaintenanceStore store, string? lang) =>
        Results.Content(MaintenanceMiddleware.Page(await store.LoadAsync(), lang == "en"), "text/html; charset=utf-8"))
    .RequireAuthorization()
    .ExcludeFromDescription();

// Drag and drop order of the panel's menus and cards (form post, so the antiforgery token is checked).
app.MapPost("/cms/sira", async (HttpContext http, Microsoft.AspNetCore.Antiforgery.IAntiforgery antiforgery,
        QuakeStream.Web.Admin.AdminOrder order, CancellationToken ct) =>
    {
        if (!await antiforgery.IsRequestValidAsync(http) || !http.Request.HasFormContentType)
        {
            return Results.BadRequest();
        }

        var form = await http.Request.ReadFormAsync(ct);
        string? list = form["list"];
        string[] keys = form["keys"].Where(k => k is not null).Select(k => k!).ToArray();
        if (!QuakeStream.Web.Admin.AdminOrder.IsValid(list, keys))
        {
            return Results.BadRequest();
        }

        await order.SaveAsync(list!, keys, ct);
        return Results.NoContent();
    })
    .RequireAuthorization()
    .DisableAntiforgery() // checked above, so a bad token answers 400 instead of throwing
    .ExcludeFromDescription();

app.MapRazorComponents<App>()
    .CacheOutput(LitePageCachePolicy.Name)
    .WithPageCacheAttributes()
    .AddInteractiveServerRenderMode();

if (standalone)
{
    app.MapOpenApi();
    app.MapQuakeApi();
}

app.MapPushEndpoints();
app.MapEmailAlertEndpoints();
app.MapFeltEndpoints();
app.MapEmbedEndpoints();
app.MapSiteEndpoints();
app.MapArchiveEndpoints();
app.MapDefaultEndpoints();

app.Run();

/// <summary>Exposed for WebApplicationFactory in tests.</summary>
public partial class Program;
