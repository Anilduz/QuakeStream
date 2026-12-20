using Microsoft.AspNetCore.SignalR.Client;
using QuakeStream.Core;

namespace QuakeStream.Web.Services;

/// <summary>One SignalR connection per web server to the API's quake hub, feeding <see cref="QuakeFeed"/>.</summary>
public sealed class HubFeedConnection(QuakeFeed feed, IConfiguration configuration, ILogger<HubFeedConnection> logger)
    : IHostedService, IAsyncDisposable
{
    private readonly CancellationTokenSource _stopping = new();
    private HubConnection? _connection;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        // Aspire injects the API address as services__quakes-api__{scheme}__0.
        var baseUrl = configuration["services:quakes-api:https:0"]
            ?? configuration["services:quakes-api:http:0"]
            ?? configuration["QuakeApi:Url"]
            ?? "http://localhost:5356";

        _connection = new HubConnectionBuilder()
            .WithUrl(new Uri(new Uri(baseUrl), "/hubs/quakes"))
            .WithAutomaticReconnect()
            .Build();

        _connection.On<Earthquake, bool>("QuakeReceived", feed.Apply);
        _connection.Reconnecting += _ =>
        {
            feed.SetState(FeedState.Reconnecting);
            return Task.CompletedTask;
        };
        _connection.Reconnected += async _ =>
        {
            await LoadRecentAsync();
            feed.SetState(FeedState.Live);
        };

        // Don't block startup: the API may still be starting.
        _ = ConnectWithRetryAsync(_stopping.Token);
        return Task.CompletedTask;
    }

    private async Task ConnectWithRetryAsync(CancellationToken ct)
    {
        var delay = TimeSpan.FromSeconds(1);
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await _connection!.StartAsync(ct);
                await LoadRecentAsync();
                feed.SetState(FeedState.Live);
                logger.LogInformation("Connected to quake hub");
                return;
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                logger.LogWarning("Quake hub not reachable yet ({Message}); retrying in {Delay}", ex.Message, delay);
                await Task.Delay(delay, ct);
                delay = TimeSpan.FromSeconds(Math.Min(delay.TotalSeconds * 2, 30));
            }
        }
    }

    private async Task LoadRecentAsync() =>
        feed.Load(await _connection!.InvokeAsync<List<Earthquake>>("GetRecent", 500, 0.0));

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await _stopping.CancelAsync();
        if (_connection is not null)
        {
            await _connection.StopAsync(cancellationToken);
        }
    }

    public async ValueTask DisposeAsync()
    {
        _stopping.Dispose();
        if (_connection is not null)
        {
            await _connection.DisposeAsync();
        }
    }
}
