using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using QuakeStream.Core;
using QuakeStream.Core.Ingestion;
using QuakeStream.Core.Sources;

namespace QuakeStream.Tests;

public sealed class ApiTests : IClassFixture<ApiTests.Factory>
{
    private readonly Factory _factory;

    public ApiTests(Factory factory) => _factory = factory;

    public sealed class Factory : WebApplicationFactory<Program>
    {
        public FakeSource Source { get; } = new();

        protected override void ConfigureWebHost(IWebHostBuilder builder) =>
            builder.ConfigureServices(services =>
            {
                // No background polling and no real HTTP calls in tests.
                services.RemoveAll<IHostedService>();
                services.RemoveAll<IEarthquakeSource>();
                services.AddSingleton<IEarthquakeSource>(Source);
                services.AddSingleton<IngestionWorker>();
            });
    }

    [Fact]
    public async Task Rest_endpoints_return_stored_quakes()
    {
        var store = _factory.Services.GetRequiredService<EarthquakeStore>();
        store.Upsert(TestData.Quake("rest-1", 4.8));
        store.Upsert(TestData.Quake("rest-2", 1.2));
        var client = _factory.CreateClient();

        var recent = await client.GetFromJsonAsync<List<Earthquake>>("/api/quakes?minMagnitude=4.5");
        var single = await client.GetAsync("/api/quakes/rest-1");
        var missing = await client.GetAsync("/api/quakes/nope");

        Assert.Contains(recent!, q => q.Id == "rest-1");
        Assert.DoesNotContain(recent!, q => q.Id == "rest-2");
        Assert.Equal(HttpStatusCode.OK, single.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task Hub_clients_receive_new_quakes_pushed_by_ingestion()
    {
        var server = _factory.Server;
        await using var connection = new HubConnectionBuilder()
            .WithUrl(new Uri(server.BaseAddress, "/hubs/quakes"), o =>
            {
                o.Transports = HttpTransportType.LongPolling;
                o.HttpMessageHandlerFactory = _ => server.CreateHandler();
            })
            .Build();

        var received = new TaskCompletionSource<Earthquake>(TaskCreationOptions.RunContinuationsAsynchronously);
        connection.On<Earthquake, bool>("QuakeReceived", (q, _) => received.TrySetResult(q));
        await connection.StartAsync();

        _factory.Source.Next = [TestData.Quake("live-1", 5.1)];
        await _factory.Services.GetRequiredService<IngestionWorker>().PollOnceAsync(CancellationToken.None);

        var quake = await received.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal("live-1", quake.Id);

        var backlog = await connection.InvokeAsync<List<Earthquake>>("GetRecent", 10, 5.0);
        Assert.Contains(backlog, q => q.Id == "live-1");
    }
}
