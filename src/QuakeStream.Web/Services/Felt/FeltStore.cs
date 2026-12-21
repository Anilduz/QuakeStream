using System.Data.Common;
using QuakeStream.Core;
using QuakeStream.Core.Storage;

namespace QuakeStream.Web.Services.Felt;

/// <summary>Reports per event in the admin list.</summary>
public sealed record FeltQuakeCount(string QuakeId, int Count, DateTimeOffset Last);

/// <summary>
/// "Hissettim" reports in the shared SQLite file. A row is the event id, a 0.1° cell, an intensity and
/// the time; no position, IP address, browser details or identifier of the visitor.
/// </summary>
public sealed class FeltStore(QuakeDatabase database, TimeProvider time, ILogger<FeltStore> logger)
{
    /// <summary>Upper bound per event, so a flood can't fill the disk.</summary>
    public const int MaxPerQuake = 50_000;

    public bool IsAvailable => database.IsEnabled;

    // Every event page reads its reports; keep them briefly in memory and drop them when a report changes.
    private static readonly TimeSpan CacheFor = TimeSpan.FromMinutes(2);
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, (DateTimeOffset At, List<(FeltCell, int)> Rows)> _cache = new(StringComparer.Ordinal);

    /// <summary>Saves a report; false when the event already has <see cref="MaxPerQuake"/> reports.</summary>
    public async Task<bool> AddAsync(string quakeId, FeltCell cell, int mmi, CancellationToken ct = default)
    {
        await using var c = await OpenAsync(ct);
        await using var cmd = c.CreateCommand();
        cmd.CommandText = """
            INSERT INTO felt_reports (quake_id, cell_lat, cell_lon, mmi, created_at)
            SELECT @quake, @lat, @lon, @mmi, @at
            WHERE (SELECT COUNT(*) FROM felt_reports WHERE quake_id = @quake) < @max
            """;
        cmd.Param("quake", quakeId);
        cmd.Param("lat", cell.LatTenths);
        cmd.Param("lon", cell.LonTenths);
        cmd.Param("mmi", mmi);
        cmd.Param("at", time.GetUtcNow().ToUnixTimeMilliseconds());
        cmd.Param("max", MaxPerQuake);
        var added = await cmd.ExecuteNonQueryAsync(ct) > 0;
        _cache.TryRemove(quakeId, out _);
        return added;
    }

    public async Task<List<(FeltCell Cell, int Mmi)>> ReportsAsync(string quakeId, CancellationToken ct = default)
    {
        var list = new List<(FeltCell, int)>();
        if (!IsAvailable)
        {
            return list;
        }

        var now = time.GetUtcNow();
        if (_cache.TryGetValue(quakeId, out var hit) && now - hit.At < CacheFor)
        {
            return [.. hit.Rows];
        }

        await using var c = await OpenAsync(ct);
        await using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT cell_lat, cell_lon, mmi FROM felt_reports WHERE quake_id = @quake";
        cmd.Param("quake", quakeId);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            list.Add((new FeltCell(r.Int(0), r.Int(1)), r.Int(2)));
        }

        if (_cache.Count > 2000)
        {
            _cache.Clear();
        }

        _cache[quakeId] = (now, [.. list]);
        return list;
    }

    /// <summary>Totals and the cells with enough reports; never fails the page it is shown on.</summary>
    public async Task<FeltSummary> SummaryAsync(Earthquake q, CancellationToken ct = default)
    {
        try
        {
            return FeltSummary.Build(q, await ReportsAsync(q.Id, ct));
        }
        catch (Exception ex) when (ex is DbException or IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Felt reports could not be read");
            return FeltSummary.Empty;
        }
    }

    public async Task<List<FeltQuakeCount>> PerQuakeAsync(int limit = 500, CancellationToken ct = default)
    {
        var list = new List<FeltQuakeCount>();
        if (!IsAvailable)
        {
            return list;
        }

        await using var c = await OpenAsync(ct);
        await using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT quake_id, COUNT(*), MAX(created_at) FROM felt_reports GROUP BY quake_id ORDER BY MAX(created_at) DESC" + database.Page("limit");
        cmd.Param("limit", limit);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            list.Add(new FeltQuakeCount(r.GetString(0), r.Int(1), DateTimeOffset.FromUnixTimeMilliseconds(r.Long(2))));
        }

        return list;
    }

    public async Task<int> DeleteQuakeAsync(string quakeId, CancellationToken ct = default)
    {
        await using var c = await OpenAsync(ct);
        await using var cmd = c.CreateCommand();
        cmd.CommandText = "DELETE FROM felt_reports WHERE quake_id = @quake";
        cmd.Param("quake", quakeId);
        _cache.TryRemove(quakeId, out _);
        return await cmd.ExecuteNonQueryAsync(ct);
    }

    /// <summary>Deletes reports older than <see cref="FeltRules.KeepFor"/>.</summary>
    public async Task<int> PurgeAsync(CancellationToken ct = default)
    {
        if (!IsAvailable)
        {
            return 0;
        }

        await using var c = await OpenAsync(ct);
        await using var cmd = c.CreateCommand();
        cmd.CommandText = "DELETE FROM felt_reports WHERE created_at < @before";
        cmd.Param("before", (time.GetUtcNow() - FeltRules.KeepFor).ToUnixTimeMilliseconds());
        _cache.Clear();
        return await cmd.ExecuteNonQueryAsync(ct);
    }

    private async Task<DbConnection> OpenAsync(CancellationToken ct)
    {
        var c = await database.OpenAsync(ct);
        await using var cmd = c.CreateCommand();
        cmd.CommandText = database.CreateTable("felt_reports", """
                id         {id},
                quake_id   {key} NOT NULL,
                cell_lat   {int} NOT NULL,
                cell_lon   {int} NOT NULL,
                mmi        {int} NOT NULL,
                created_at {int} NOT NULL
            """)
            + database.CreateIndex("ix_felt_quake", "felt_reports", "quake_id")
            + database.CreateIndex("ix_felt_created", "felt_reports", "created_at");
        await cmd.ExecuteNonQueryAsync(ct);
        return c;
    }
}

/// <summary>Deletes reports older than 90 days, shortly after start and then twice a day.</summary>
public sealed class FeltCleanup(FeltStore store, ILogger<FeltCleanup> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(2), stoppingToken);
            using var timer = new PeriodicTimer(TimeSpan.FromHours(12));
            do
            {
                try
                {
                    var n = await store.PurgeAsync(stoppingToken);
                    if (n > 0)
                    {
                        logger.LogInformation("Deleted {Count} felt reports older than 90 days", n);
                    }
                }
                catch (Exception ex) when (ex is DbException or IOException or UnauthorizedAccessException)
                {
                    logger.LogWarning(ex, "Old felt reports could not be deleted");
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException)
        {
        }
    }
}
