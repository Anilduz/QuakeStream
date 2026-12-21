using Microsoft.Data.Sqlite;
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

    public bool IsAvailable => database.ConnectionString is not null;

    /// <summary>Saves a report; false when the event already has <see cref="MaxPerQuake"/> reports.</summary>
    public async Task<bool> AddAsync(string quakeId, FeltCell cell, int mmi, CancellationToken ct = default)
    {
        await using var c = await OpenAsync(ct);
        await using var cmd = c.CreateCommand();
        cmd.CommandText = """
            INSERT INTO felt_reports (quake_id, cell_lat, cell_lon, mmi, created_at)
            SELECT $quake, $lat, $lon, $mmi, $at
            WHERE (SELECT COUNT(*) FROM felt_reports WHERE quake_id = $quake) < $max
            """;
        cmd.Parameters.AddWithValue("$quake", quakeId);
        cmd.Parameters.AddWithValue("$lat", cell.LatTenths);
        cmd.Parameters.AddWithValue("$lon", cell.LonTenths);
        cmd.Parameters.AddWithValue("$mmi", mmi);
        cmd.Parameters.AddWithValue("$at", time.GetUtcNow().ToUnixTimeMilliseconds());
        cmd.Parameters.AddWithValue("$max", MaxPerQuake);
        return await cmd.ExecuteNonQueryAsync(ct) > 0;
    }

    public async Task<List<(FeltCell Cell, int Mmi)>> ReportsAsync(string quakeId, CancellationToken ct = default)
    {
        var list = new List<(FeltCell, int)>();
        if (!IsAvailable)
        {
            return list;
        }

        await using var c = await OpenAsync(ct);
        await using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT cell_lat, cell_lon, mmi FROM felt_reports WHERE quake_id = $quake";
        cmd.Parameters.AddWithValue("$quake", quakeId);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            list.Add((new FeltCell(r.GetInt32(0), r.GetInt32(1)), r.GetInt32(2)));
        }

        return list;
    }

    /// <summary>Totals and the cells with enough reports; never fails the page it is shown on.</summary>
    public async Task<FeltSummary> SummaryAsync(Earthquake q, CancellationToken ct = default)
    {
        try
        {
            return FeltSummary.Build(q, await ReportsAsync(q.Id, ct));
        }
        catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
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
        cmd.CommandText = "SELECT quake_id, COUNT(*), MAX(created_at) FROM felt_reports GROUP BY quake_id ORDER BY MAX(created_at) DESC LIMIT $limit";
        cmd.Parameters.AddWithValue("$limit", limit);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            list.Add(new FeltQuakeCount(r.GetString(0), r.GetInt32(1), DateTimeOffset.FromUnixTimeMilliseconds(r.GetInt64(2))));
        }

        return list;
    }

    public async Task<int> DeleteQuakeAsync(string quakeId, CancellationToken ct = default)
    {
        await using var c = await OpenAsync(ct);
        await using var cmd = c.CreateCommand();
        cmd.CommandText = "DELETE FROM felt_reports WHERE quake_id = $quake";
        cmd.Parameters.AddWithValue("$quake", quakeId);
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
        cmd.CommandText = "DELETE FROM felt_reports WHERE created_at < $before";
        cmd.Parameters.AddWithValue("$before", (time.GetUtcNow() - FeltRules.KeepFor).ToUnixTimeMilliseconds());
        return await cmd.ExecuteNonQueryAsync(ct);
    }

    private async Task<SqliteConnection> OpenAsync(CancellationToken ct)
    {
        if (database.ConnectionString is not { } cs)
        {
            throw new InvalidOperationException("Storage is off.");
        }

        var dir = Path.GetDirectoryName(Path.GetFullPath(database.Path!));
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var c = new SqliteConnection(cs);
        await c.OpenAsync(ct);
        await using var cmd = c.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS felt_reports (
                id         INTEGER PRIMARY KEY AUTOINCREMENT,
                quake_id   TEXT NOT NULL,
                cell_lat   INTEGER NOT NULL,
                cell_lon   INTEGER NOT NULL,
                mmi        INTEGER NOT NULL,
                created_at INTEGER NOT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_felt_quake ON felt_reports (quake_id);
            CREATE INDEX IF NOT EXISTS ix_felt_created ON felt_reports (created_at);
            """;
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
                catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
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
