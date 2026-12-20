using QuakeStream.Core.Hosting;
using QuakeStream.Core.Ingestion;
using QuakeStream.Web.Components;
using QuakeStream.Web.Services;

var builder = WebApplication.CreateBuilder(args);

// Server-only overrides (for example Map:CartoApiKey). Not in the repo, never overwritten by a deploy.
builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: true);

builder.AddServiceDefaults();

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

builder.Services.Configure<MapOptions>(builder.Configuration.GetSection("Map"));
builder.Services.AddSingleton<QuakeFeed>();

// Standalone: poll AFAD/USGS inside this process, no separate API. Used for single-site hosting.
var standalone = string.Equals(builder.Configuration["QuakeStream:Mode"], "Standalone", StringComparison.OrdinalIgnoreCase);
if (standalone)
{
    builder.Services.AddOpenTelemetry()
        .WithMetrics(m => m.AddMeter(QuakeTelemetry.Name))
        .WithTracing(t => t.AddSource(QuakeTelemetry.Name));
    builder.Services.AddQuakeIngestion(builder.Configuration);
    builder.Services.AddSingleton<IQuakeNotifier>(sp => sp.GetRequiredService<QuakeFeed>());
}
else
{
    builder.Services.AddHostedService<HubFeedConnection>();
}

var app = builder.Build();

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

app.UseHttpsRedirection();
app.UseAntiforgery();
app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();
app.MapDefaultEndpoints();

app.Run();
