using Microsoft.AspNetCore.SignalR.Client;
using QuakeStream.Core;

namespace QuakeStream.Web.Services;

public enum FeedState
{
    Connecting,
    Live,
    Reconnecting,
}

/// <summary>
/// One SignalR connection per web server to the API's quake hub. Blazor circuits subscribe to
/// <see cref="Received"/> instead of each opening their own connection.
/// </summary>
public sealed class QuakeFeed(IConfiguration configuration, ILogger<QuakeFeed> logger) : IHostedService, IAsyncDisposable
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, Earthquake> _quakes = new(StringComparer.Ordinal);
    private readonly CancellationTokenSource _stopping = new();
    private HubConnection? _connection;

    public event Action<Earthquake, bool>? Received;
    public event Action? StateChanged;

    public FeedState State { get; private set; } = FeedState.Connecting;

    public IReadOnlyList<Earthquake> Snapshot()
    {
        lock (_gate)
        {
            return _quakes.Values.OrderByDescending(q => q.OccurredAt).ToList();
        }
    }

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

        _connection.On<Earthquake, bool>("QuakeReceived", (quake, isRevision) =>
        {
            lock (_gate)
            {
                _quakes[quake.Id] = quake;
            }

            Received?.Invoke(quake, isRevision);
        });
        _connection.Reconnecting += _ => SetState(FeedState.Reconnecting);
        _connection.Reconnected += async _ => { await LoadRecentAsync(); await SetState(FeedState.Live); };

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
                await SetState(FeedState.Live);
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

    private async Task LoadRecentAsync()
    {
        var recent = await _connection!.InvokeAsync<List<Earthquake>>("GetRecent", 500, 0.0);
        lock (_gate)
        {
            foreach (var quake in recent)
            {
                _quakes[quake.Id] = quake;
            }
        }
    }

    private Task SetState(FeedState state)
    {
        State = state;
        StateChanged?.Invoke();
        return Task.CompletedTask;
    }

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
