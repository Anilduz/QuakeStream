namespace QuakeStream.Core.Ingestion;

/// <summary>What the ingestion worker last did; read by the health check and the UI.</summary>
public sealed class IngestionStatus
{
    private readonly Lock _gate = new();

    public DateTimeOffset StartedAt { get; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? LastAttempt { get; private set; }
    public DateTimeOffset? LastSuccess { get; private set; }
    public string? LastProvider { get; private set; }
    public string? LastError { get; private set; }
    public int ConsecutiveFailures { get; private set; }
    public int RestoredFromStorage { get; private set; }
    public string? StorageError { get; private set; }

    internal void Succeeded(DateTimeOffset at, string? provider)
    {
        lock (_gate)
        {
            LastAttempt = LastSuccess = at;
            LastProvider = provider;
            LastError = null;
            ConsecutiveFailures = 0;
        }
    }

    internal void Failed(DateTimeOffset at, Exception error)
    {
        lock (_gate)
        {
            LastAttempt = at;
            // Type only: exception messages can contain URLs or other details not meant for a public endpoint.
            LastError = (error is AggregateException { InnerExceptions.Count: > 0 } agg ? agg.InnerExceptions[^1] : error).GetType().Name;
            ConsecutiveFailures++;
        }
    }

    internal void Restored(int count) => RestoredFromStorage = count;

    internal void StorageFailed(Exception? error) => StorageError = error?.GetType().Name;
}
