using QuakeStream.Core.Querying;

namespace QuakeStream.Core.Storage;

/// <summary>Durable history of earthquakes, so a restart (or an idle shutdown on shared hosting) loses nothing.</summary>
public interface IQuakeRepository
{
    /// <summary>False when persistence is switched off; callers then rely on the in-memory store only.</summary>
    bool IsEnabled { get; }

    Task InitializeAsync(CancellationToken cancellationToken);

    Task UpsertAsync(IReadOnlyCollection<Earthquake> quakes, CancellationToken cancellationToken);

    Task<Earthquake?> FindAsync(string id, CancellationToken cancellationToken);

    Task<IReadOnlyList<Earthquake>> QueryAsync(QuakeQuery query, CancellationToken cancellationToken);

    /// <summary>Cheap round trip used by the health check.</summary>
    Task PingAsync(CancellationToken cancellationToken);
}

/// <summary>Used when <c>Storage:Path</c> is empty: everything stays in memory, as before.</summary>
public sealed class NullQuakeRepository : IQuakeRepository
{
    public bool IsEnabled => false;
    public Task InitializeAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task UpsertAsync(IReadOnlyCollection<Earthquake> quakes, CancellationToken cancellationToken) => Task.CompletedTask;
    public Task<Earthquake?> FindAsync(string id, CancellationToken cancellationToken) => Task.FromResult<Earthquake?>(null);
    public Task<IReadOnlyList<Earthquake>> QueryAsync(QuakeQuery query, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<Earthquake>>([]);
    public Task PingAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
