namespace QuakeStream.Core.Ingestion;

/// <summary>Pushes new or revised earthquakes to connected clients.</summary>
public interface IQuakeNotifier
{
    Task PublishAsync(Earthquake quake, bool isRevision, CancellationToken cancellationToken);

    /// <summary>
    /// History loaded from the database at startup. Delivered once, without per-event
    /// notifications, so clients don't see a burst of "new earthquake" alerts after a restart.
    /// </summary>
    Task RestoreAsync(IReadOnlyList<Earthquake> history, CancellationToken cancellationToken) => Task.CompletedTask;
}
