using QuakeStream.Api.Hubs;
using QuakeStream.Core;
using QuakeStream.Core.Hosting;
using QuakeStream.Core.Ingestion;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
builder.Services.AddOpenTelemetry()
    .WithMetrics(m => m.AddMeter(QuakeTelemetry.Name))
    .WithTracing(t => t.AddSource(QuakeTelemetry.Name));

builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();
builder.Services.AddSignalR();

builder.Services.AddQuakeIngestion(builder.Configuration);
builder.Services.AddSingleton<IQuakeNotifier, SignalRQuakeNotifier>();

var app = builder.Build();

app.UseExceptionHandler();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

var quakes = app.MapGroup("/api/quakes").WithTags("Earthquakes");

quakes.MapGet("/", (EarthquakeStore store, int? limit, double? minMagnitude) =>
        store.Recent(Math.Clamp(limit ?? 200, 1, 1000), minMagnitude ?? 0))
    .WithName("GetRecentQuakes")
    .WithSummary("Most recent earthquakes, newest first.");

quakes.MapGet("/{id}", (EarthquakeStore store, string id) =>
        store.Find(id) is { } quake ? Results.Ok(quake) : Results.NotFound())
    .WithName("GetQuake");

quakes.MapGet("/stats", (EarthquakeStore store, TimeProvider time) =>
    {
        var last24h = store.Recent(1000).Where(q => q.OccurredAt >= time.GetUtcNow().AddHours(-24)).ToList();
        return new
        {
            Total = store.Count,
            Last24Hours = last24h.Count,
            Strongest24Hours = last24h.MaxBy(q => q.Magnitude),
            BySeverity = last24h.GroupBy(q => q.Severity).ToDictionary(g => g.Key.ToString(), g => g.Count()),
        };
    })
    .WithName("GetStats");

app.MapHub<QuakeHub>("/hubs/quakes");
app.MapDefaultEndpoints();

app.Run();

/// <summary>Exposed for WebApplicationFactory in tests.</summary>
public partial class Program;
