using QuakeStream.Core;
using QuakeStream.Core.Ingestion;

namespace QuakeStream.Web.Services;

public enum FeedState
{
    Connecting,
    Live,
    Reconnecting,
}

/// <summary>
/// The web server's view of recent earthquakes. Blazor circuits subscribe to <see cref="Received"/>
/// instead of each talking to the source. It is fed either by <see cref="HubFeedConnection"/>
/// (one SignalR connection to the API) or, in standalone mode, directly by the in-process
/// ingestion worker through <see cref="IQuakeNotifier"/>.
/// </summary>
public sealed class QuakeFeed : IQuakeNotifier
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, Earthquake> _quakes = new(StringComparer.Ordinal);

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

    public void Apply(Earthquake quake, bool isRevision)
    {
        lock (_gate)
        {
            _quakes[quake.Id] = quake;
        }

        Received?.Invoke(quake, isRevision);
    }

    /// <summary>Loads a backlog without raising per-event notifications.</summary>
    public void Load(IEnumerable<Earthquake> quakes)
    {
        lock (_gate)
        {
            foreach (var quake in quakes)
            {
                _quakes[quake.Id] = quake;
            }
        }
    }

    public void SetState(FeedState state)
    {
        State = state;
        StateChanged?.Invoke();
    }

    Task IQuakeNotifier.PublishAsync(Earthquake quake, bool isRevision, CancellationToken cancellationToken)
    {
        Apply(quake, isRevision);
        return Task.CompletedTask;
    }
}
