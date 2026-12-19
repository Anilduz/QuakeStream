var builder = DistributedApplication.CreateBuilder(args);

// Ingestion + REST + SignalR hub.
var api = builder.AddDotnetProject("quakes-api", "../QuakeStream.Api/QuakeStream.Api.csproj")
    .WithHttpHealthCheck("/health");

// Blazor Server UI; receives the API address through service discovery.
builder.AddDotnetProject("web", "../QuakeStream.Web/QuakeStream.Web.csproj")
    .WithExternalHttpEndpoints()
    .WithHttpHealthCheck("/health")
    .WithReference(api)
    .WaitFor(api);

builder.Build().Run();
