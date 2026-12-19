namespace QuakeStream.Core.Ingestion;

/// <summary>Pushes new or revised earthquakes to connected clients.</summary>
public interface IQuakeNotifier
{
    Task PublishAsync(Earthquake quake, bool isRevision, CancellationToken cancellationToken);
}
