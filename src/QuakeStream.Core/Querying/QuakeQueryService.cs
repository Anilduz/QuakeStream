using Microsoft.Extensions.Logging;
using QuakeStream.Core.Storage;

namespace QuakeStream.Core.Querying;

/// <summary>
/// Answers queries from memory and, for older history, from the database. If the database is
/// unavailable the in-memory store still answers, so the API never fails because of storage.
/// </summary>
public sealed partial class QuakeQueryService(EarthquakeStore store, IQuakeRepository repository, ILogger<QuakeQueryService> logger)
{
    public async Task<IReadOnlyList<Earthquake>> QueryAsync(QuakeQuery query, CancellationToken cancellationToken = default)
    {
        var inMemory = query.Apply(store.All());
        if (!repository.IsEnabled || inMemory.Count >= Math.Clamp(query.Limit, 1, QuakeQuery.MaxLimit) && query.From is null)
        {
            return inMemory;
        }

        try
        {
            var stored = await repository.QueryAsync(query, cancellationToken);
            // Memory wins: it can hold a revision that has not been written yet.
            return query.Apply(inMemory.Concat(stored).DistinctBy(q => q.Id));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogFallback(ex);
            return inMemory;
        }
    }

    public async Task<Earthquake?> FindAsync(string id, CancellationToken cancellationToken = default)
    {
        if (store.Find(id) is { } quake)
        {
            return quake;
        }

        if (!repository.IsEnabled)
        {
            return null;
        }

        try
        {
            return await repository.FindAsync(id, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogFallback(ex);
            return null;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Storage query failed; answering from memory")]
    private partial void LogFallback(Exception ex);
}
