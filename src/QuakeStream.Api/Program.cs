using QuakeStream.Api.Hubs;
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
builder.Services.AddQuakePublicApi();

builder.Services.AddQuakeIngestion(builder.Configuration);
builder.Services.AddSingleton<IQuakeNotifier, SignalRQuakeNotifier>();

var app = builder.Build();

app.UseExceptionHandler();
app.UseQuakePublicApi();

app.MapOpenApi();
app.MapQuakeApi();
app.MapHub<QuakeHub>("/hubs/quakes");
app.MapDefaultEndpoints();

app.Run();

/// <summary>Exposed for WebApplicationFactory in tests.</summary>
public partial class Program;
