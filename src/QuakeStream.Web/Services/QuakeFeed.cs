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
    private int _appliedSinceTrim;

    // Newest first, rebuilt only after a change: every open map page asks for it on each new event.
    private Earthquake[]? _sorted;

    /// <summary>Events older than this are dropped from memory (the database keeps them).</summary>
    public TimeSpan Window { get; set; } = TimeSpan.FromDays(30);

    public event Action<Earthquake, bool>? Received;
    public event Action? StateChanged;

    public FeedState State { get; private set; } = FeedState.Connecting;

    public IReadOnlyList<Earthquake> Snapshot()
    {
        lock (_gate)
        {
            return _sorted ??= [.. _quakes.Values.OrderByDescending(q => q.OccurredAt)];
        }
    }

    public Earthquake? Find(string id)
    {
        lock (_gate)
        {
            return _quakes.GetValueOrDefault(id);
        }
    }

    public void Apply(Earthquake quake, bool isRevision)
    {
        lock (_gate)
        {
            _quakes[quake.Id] = quake;
            _sorted = null;
            if (++_appliedSinceTrim >= 200)
            {
                _appliedSinceTrim = 0;
                Trim();
            }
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

            _sorted = null;
        }
    }

    private void Trim()
    {
        var cutoff = DateTimeOffset.UtcNow - Window;
        foreach (var old in _quakes.Values.Where(q => q.OccurredAt < cutoff).Select(q => q.Id).ToList())
        {
            _quakes.Remove(old);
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

    /// <summary>History from the database after a restart: load it, then let open pages redraw.</summary>
    Task IQuakeNotifier.RestoreAsync(IReadOnlyList<Earthquake> history, CancellationToken cancellationToken)
    {
        Load(history);
        SetState(State);
        return Task.CompletedTask;
    }
}
