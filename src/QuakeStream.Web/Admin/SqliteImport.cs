using System.Data.Common;
using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;
using QuakeStream.Core.Storage;
using QuakeStream.Web.Services.Archive;
using QuakeStream.Web.Services.Felt;
using QuakeStream.Web.Services.Mail;
using QuakeStream.Web.Services.Push;

namespace QuakeStream.Web.Admin;

/// <summary>
/// One-time move from the old SQLite file to SQL Server. Runs at startup before anything reads settings,
/// only when a SQL Server connection string is set and App_Data still holds the SQLite file. Each table is
/// copied only while its SQL Server copy is empty (logs are appended), ids are kept (unsubscribe links and
/// archive addresses depend on them), and a marker file next to the SQLite file stops later runs.
/// The SQLite file itself is left in place as a backup.
/// </summary>
public static partial class SqliteImport
{
    private static readonly string[] Tables =
    [
        "settings", "admins", "quakes", "quake_archive", "quake_archive_ids", "quake_archive_slugs",
        "email_alerts", "push_subscriptions", "felt_reports", "logs",
    ];

    public static string MarkerPath(string sqliteFile) => sqliteFile + ".imported";

    public static async Task RunAsync(IServiceProvider services, CancellationToken ct = default)
    {
        var database = services.GetRequiredService<QuakeDatabase>();
        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(SqliteImport));
        if (!database.IsSqlServer || database.Path is not { } file || !File.Exists(file) || File.Exists(MarkerPath(file)))
        {
            return;
        }

        try
        {
            await CreateSchemaAsync(services, database, ct);
            var source = new QuakeDatabase(file);
            await using var from = (SqliteConnection)await source.OpenAsync(ct);
            await using var to = (SqlConnection)await database.OpenAsync(ct);
            var copied = new List<string>();
            foreach (var table in Tables)
            {
                if (await CopyAsync(from, to, table, ct) is { } rows)
                {
                    copied.Add($"{table}: {rows}");
                }
            }

            await File.WriteAllTextAsync(MarkerPath(file),
                $"Copied to SQL Server at {DateTimeOffset.UtcNow:O}{Environment.NewLine}{string.Join(Environment.NewLine, copied)}{Environment.NewLine}", ct);
            LogImported(logger, string.Join(", ", copied));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The site still starts on SQL Server; the next start tries again.
            LogImportFailed(logger, ex);
        }
    }

    /// <summary>Lets every store create its own tables first, so the copy lands in the real schema.</summary>
    private static async Task CreateSchemaAsync(IServiceProvider services, QuakeDatabase database, CancellationToken ct)
    {
        await services.GetRequiredService<QuakeStream.Core.Storage.IQuakeRepository>().InitializeAsync(ct);
        await using (var c = await database.OpenAsync(ct))
        {
            await SettingsTable.EnsureAsync(database, c, ct);
            await using var cmd = c.CreateCommand();
            cmd.CommandText = AdminAccounts.Schema(database) + LogStore.Schema(database);
            await cmd.ExecuteNonQueryAsync(ct);
        }

        await services.GetRequiredService<QuakeArchive>().MonthsAsync(ct);
        await services.GetRequiredService<EmailAlertStore>().CountsAsync(ct);
        await services.GetRequiredService<PushStore>().StatsAsync(ct);
        await services.GetRequiredService<FeltStore>().ReportsAsync("", ct);
    }

    /// <returns>Rows copied, or null when the table was skipped.</returns>
    private static async Task<long?> CopyAsync(SqliteConnection from, SqlConnection to, string table, CancellationToken ct)
    {
        var sourceColumns = await ColumnsAsync(from, $"SELECT name FROM pragma_table_info('{table}')", ct);
        var targetColumns = await ColumnsAsync(to, $"SELECT name FROM sys.columns WHERE object_id = OBJECT_ID(N'{table}')", ct);
        if (sourceColumns.Count == 0 || targetColumns.Count == 0)
        {
            return null;
        }

        var append = table == "logs";
        if (!append)
        {
            await using var count = to.CreateCommand();
            count.CommandText = $"SELECT COUNT(*) FROM {table}";
            if (Convert.ToInt64(await count.ExecuteScalarAsync(ct)) > 0)
            {
                return null;
            }
        }

        // Appended logs get new ids; everything else keeps its own.
        var columns = sourceColumns.Where(c => targetColumns.Contains(c) && !(append && c == "id")).ToList();
        await using var tx = (SqlTransaction)await to.BeginTransactionAsync(ct);
        await using var read = from.CreateCommand();
        read.CommandText = $"SELECT {string.Join(", ", columns.Select(c => $"\"{c}\""))} FROM {table}";
        await using var reader = await read.ExecuteReaderAsync(ct);
        using var bulk = new SqlBulkCopy(to, append ? SqlBulkCopyOptions.Default : SqlBulkCopyOptions.KeepIdentity, tx)
        {
            DestinationTableName = table,
            BatchSize = 5000,
            BulkCopyTimeout = 600,
            EnableStreaming = true,
        };
        foreach (var c in columns)
        {
            bulk.ColumnMappings.Add(c, c);
        }

        long rows = 0;
        bulk.NotifyAfter = 1;
        bulk.SqlRowsCopied += (_, e) => rows = e.RowsCopied;
        await bulk.WriteToServerAsync(reader, ct);
        await tx.CommitAsync(ct); // a table is copied whole or not at all
        return rows;
    }

    private static async Task<HashSet<string>> ColumnsAsync(DbConnection c, string sql, CancellationToken ct)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            set.Add(r.GetString(0));
        }

        return set;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "SQLite data copied to SQL Server ({Tables})")]
    private static partial void LogImported(ILogger logger, string tables);

    [LoggerMessage(Level = LogLevel.Error, Message = "Copying the SQLite data to SQL Server failed; it is retried at the next start")]
    private static partial void LogImportFailed(ILogger logger, Exception ex);
}
