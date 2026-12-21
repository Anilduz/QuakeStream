using System.Data.Common;
using QuakeStream.Core.Storage;

namespace QuakeStream.Web.Admin;

/// <summary>Disk and database usage for the admin dashboard. Cached briefly: walking the site folder is not free.</summary>
public sealed class StorageUsage(QuakeDatabase database, IWebHostEnvironment environment, TimeProvider time)
{
    private static readonly TimeSpan CacheFor = TimeSpan.FromMinutes(2);
    private readonly SemaphoreSlim _gate = new(1, 1);
    private Snapshot? _cached;

    public sealed record Snapshot(
        DateTimeOffset At,
        long? SiteBytes,
        long? AppDataBytes,
        long? DatabaseBytes,
        long? LogFolderBytes,
        long? QuakeRows,
        long? LogRows,
        long? AdminRows,
        long? DiskFreeBytes,
        long? DiskTotalBytes)
    {
        /// <summary>Share of the site folder taken by App_Data (database), 0..1.</summary>
        public double? DataShare => SiteBytes is > 0 && AppDataBytes is { } d ? Math.Min(1, (double)d / SiteBytes.Value) : null;
    }

    public async Task<Snapshot> GetAsync(bool refresh = false, CancellationToken ct = default)
    {
        if (!refresh && _cached is { } c && time.GetUtcNow() - c.At < CacheFor)
        {
            return c;
        }

        await _gate.WaitAsync(ct);
        try
        {
            if (!refresh && _cached is { } again && time.GetUtcNow() - again.At < CacheFor)
            {
                return again;
            }

            var root = environment.ContentRootPath;
            var dbPath = database.FilePath;
            var appData = dbPath is null ? null : Path.GetDirectoryName(Path.GetFullPath(dbPath));
            long? dbBytes = null;
            if (dbPath is not null)
            {
                // SQLite in WAL mode keeps recent writes in side files; count them too.
                dbBytes = new[] { dbPath, dbPath + "-wal", dbPath + "-shm" }
                    .Select(FileSize).Where(s => s is not null).Sum(s => s!.Value);
            }

            if (database.IsSqlServer)
            {
                dbBytes = await SqlServerSizeAsync(ct);
            }

            var (free, total) = Disk(root);
            var (quakes, logs, admins) = await CountRowsAsync(ct);

            _cached = new Snapshot(
                time.GetUtcNow(),
                FolderSize(root),
                appData is null ? null : FolderSize(appData),
                dbBytes,
                FolderSize(Path.Combine(root, "logs")),
                quakes,
                logs,
                admins,
                free,
                total);
            return _cached;
        }
        finally
        {
            _gate.Release();
        }
    }

    public static string Format(long? bytes) => bytes switch
    {
        null => "–",
        < 1024 => $"{bytes} B",
        < 1024L * 1024 => $"{bytes / 1024.0:0} KB",
        < 1024L * 1024 * 1024 => $"{bytes / 1024.0 / 1024.0:0.0} MB",
        _ => $"{bytes / 1024.0 / 1024.0 / 1024.0:0.00} GB",
    };

    private async Task<(long?, long?, long?)> CountRowsAsync(CancellationToken ct)
    {
        if (!database.MayHaveData)
        {
            return (null, null, null);
        }

        try
        {
            await using var c = await database.OpenAsync(ct);
            return (await CountAsync(c, "quakes", ct), await CountAsync(c, "logs", ct), await CountAsync(c, "admins", ct));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return (null, null, null);
        }
    }

    /// <summary>Data and log file size of the SQL Server database (pages of 8 KB).</summary>
    private async Task<long?> SqlServerSizeAsync(CancellationToken ct)
    {
        try
        {
            await using var c = await database.OpenAsync(ct);
            await using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT CAST(SUM(CAST(size AS BIGINT)) * 8192 AS BIGINT) FROM sys.database_files";
            return await cmd.ExecuteScalarAsync(ct) is { } v and not DBNull ? Convert.ToInt64(v) : null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }

    private async Task<long?> CountAsync(DbConnection c, string table, CancellationToken ct)
    {
        await using var cmd = c.CreateCommand();
        cmd.CommandText = database.IsSqlServer
            ? "SELECT CASE WHEN OBJECT_ID(@name, N'U') IS NULL THEN 0 ELSE 1 END"
            : "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = @name";
        cmd.Param("name", table);
        if (Convert.ToInt64(await cmd.ExecuteScalarAsync(ct)) == 0)
        {
            return null;
        }

        cmd.Parameters.Clear();
        cmd.CommandText = $"SELECT COUNT(*) FROM \"{table}\"";
        return Convert.ToInt64(await cmd.ExecuteScalarAsync(ct));
    }

    private static long? FileSize(string path)
    {
        try
        {
            return File.Exists(path) ? new FileInfo(path).Length : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static long? FolderSize(string path)
    {
        try
        {
            if (!Directory.Exists(path))
            {
                return null;
            }

            var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
            return new DirectoryInfo(path).EnumerateFiles("*", options).Sum(f => f.Length);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static (long?, long?) Disk(string root)
    {
        // Shared hosting often hides the volume; then the card simply shows the folder sizes.
        try
        {
            var drive = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(root))!);
            return drive.IsReady ? (drive.AvailableFreeSpace, drive.TotalSize) : (null, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return (null, null);
        }
    }
}
