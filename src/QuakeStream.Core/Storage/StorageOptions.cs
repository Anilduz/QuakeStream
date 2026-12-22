using System.Collections.Concurrent;
using System.Data.Common;
using System.Text;
using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;

namespace QuakeStream.Core.Storage;

public sealed class StorageOptions
{
    /// <summary>
    /// SQLite database file, relative to the content root, used when no SQL Server connection string is set.
    /// Empty switches persistence off. The default lives in App_Data, which ASP.NET Core never serves and the deploy never deletes.
    /// </summary>
    public string? Path { get; set; } = "App_Data/quakestream.db";

    /// <summary>How much history is loaded back into memory (map, list, charts) at startup.</summary>
    public TimeSpan HistoryWindow { get; set; } = TimeSpan.FromDays(30);
}

/// <summary>
/// The app's database: SQL Server when <c>ConnectionStrings:Depremler</c> is set (kept only in the server's
/// appsettings.Local.json), otherwise the SQLite file at <paramref name="Path"/>; both null when storage is off.
/// Stores write portable SQL with @parameters and use the helpers here for the few statements that differ.
/// </summary>
public sealed record QuakeDatabase(string? Path, string? SqlServer = null)
{
    public const string ConnectionStringName = "Depremler";

    public bool IsSqlServer => !string.IsNullOrWhiteSpace(SqlServer);

    /// <summary>The provider's display name for the admin panel and health checks.</summary>
    public string ProviderName => IsSqlServer ? "SQL Server" : "SQLite";

    /// <summary>False when storage is off.</summary>
    public bool IsEnabled => IsSqlServer || Path is not null;

    /// <summary>The SQLite file, or null with SQL Server or no storage.</summary>
    public string? FilePath => IsSqlServer ? null : Path;

    public string? ConnectionString => IsSqlServer ? SqlServer : Path is null ? null : new SqliteConnectionStringBuilder
    {
        DataSource = Path,
        Mode = SqliteOpenMode.ReadWriteCreate,
        DefaultTimeout = 15,
        // A pooled connection can keep a schema snapshot from before another component created its table
        // (settings at startup, admins later) and then fail with "no such table". Opening a SQLite file is cheap.
        Pooling = false,
    }.ToString();

    /// <summary>Whether anything was stored yet (a SQLite file that does not exist has nothing to read).</summary>
    public bool MayHaveData => IsSqlServer || (Path is not null && File.Exists(Path));

    public async Task<DbConnection> OpenAsync(CancellationToken ct = default)
    {
        if (ConnectionString is not { } cs)
        {
            throw new InvalidOperationException("Storage is off.");
        }

        if (!IsSqlServer)
        {
            var dir = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(Path!));
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }
        }

        DbConnection c = IsSqlServer ? new SqlConnection(cs) : new SqliteConnection(cs);
        await c.OpenAsync(ct);
        return c;
    }

    // Schema DDL already run, per connection string, so stores do not repeat CREATE TABLE on every open.
    private static readonly ConcurrentDictionary<(string, string), bool> EnsuredSchemas = new();

    /// <summary>
    /// Opens a connection and makes sure <paramref name="schema"/> (CreateTable/CreateIndex statements) has run,
    /// once per process, or again when the SQLite file has been removed since.
    /// </summary>
    public async Task<DbConnection> OpenAsync(string schema, CancellationToken ct = default)
    {
        var fresh = !MayHaveData;
        var c = await OpenAsync(ct);
        var key = (ConnectionString!, schema);
        if (fresh || !EnsuredSchemas.ContainsKey(key))
        {
            try
            {
                await using var cmd = c.CreateCommand();
                cmd.CommandText = schema;
                await cmd.ExecuteNonQueryAsync(ct);
            }
            catch
            {
                await c.DisposeAsync();
                throw;
            }

            EnsuredSchemas[key] = true;
        }

        return c;
    }

    /// <summary>
    /// Creates a table if it is missing. Column types are written with portable tokens:
    /// {key} short text that can be a key or indexed, {url} ASCII key up to 900 characters, {text} long text, {int} 64-bit integer, {real} double,
    /// {id} auto-numbered 64-bit primary key, {nocase} case-insensitive comparison.
    /// </summary>
    public string CreateTable(string table, string columns)
    {
        var body = Types(columns);
        return IsSqlServer
            ? $"IF OBJECT_ID(N'{table}', N'U') IS NULL CREATE TABLE {table} ({body});"
            : $"CREATE TABLE IF NOT EXISTS {table} ({body});";
    }

    public string CreateIndex(string name, string table, string columns, bool unique = false) => IsSqlServer
        ? $"IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'{name}' AND object_id = OBJECT_ID(N'{table}')) CREATE {(unique ? "UNIQUE " : "")}INDEX {name} ON {table} ({columns});"
        : $"CREATE {(unique ? "UNIQUE " : "")}INDEX IF NOT EXISTS {name} ON {table} ({columns});";

    /// <summary>Adds a column to an existing table if it is missing (schema upgrades). Type uses the same tokens.</summary>
    public async Task AddColumnIfMissingAsync(DbConnection c, string table, string column, string type, CancellationToken ct = default)
    {
        await using var cmd = c.CreateCommand();
        cmd.CommandText = IsSqlServer
            ? $"SELECT CASE WHEN COL_LENGTH(N'{table}', N'{column}') IS NULL THEN 0 ELSE 1 END"
            : $"SELECT COUNT(*) FROM pragma_table_info('{table}') WHERE name = '{column}'";
        if (Convert.ToInt64(await cmd.ExecuteScalarAsync(ct), System.Globalization.CultureInfo.InvariantCulture) == 0)
        {
            cmd.CommandText = $"ALTER TABLE {table} ADD {(IsSqlServer ? "" : "COLUMN ")}{column} {Types(type)}";
            await cmd.ExecuteNonQueryAsync(ct);
        }
    }

    private string Types(string sql) => IsSqlServer
        ? sql.Replace("{key}", "NVARCHAR(450)", StringComparison.Ordinal).Replace("{url}", "VARCHAR(900)", StringComparison.Ordinal).Replace("{text}", "NVARCHAR(MAX)", StringComparison.Ordinal)
             .Replace("{int}", "BIGINT", StringComparison.Ordinal).Replace("{real}", "FLOAT", StringComparison.Ordinal)
             .Replace("{id}", "BIGINT IDENTITY(1,1) PRIMARY KEY", StringComparison.Ordinal)
             .Replace("{nocase}", "COLLATE Latin1_General_100_CI_AS", StringComparison.Ordinal)
        : sql.Replace("{key}", "TEXT", StringComparison.Ordinal).Replace("{url}", "TEXT", StringComparison.Ordinal).Replace("{text}", "TEXT", StringComparison.Ordinal)
             .Replace("{int}", "INTEGER", StringComparison.Ordinal).Replace("{real}", "REAL", StringComparison.Ordinal)
             .Replace("{id}", "INTEGER PRIMARY KEY AUTOINCREMENT", StringComparison.Ordinal)
             .Replace("{nocase}", "COLLATE NOCASE", StringComparison.Ordinal);

    /// <summary>
    /// Insert, or update the other columns when a row with the same key exists. Values come from parameters
    /// named after the columns (@column).
    /// </summary>
    public string Upsert(string table, string[] keys, string[] columns, string[]? updateOnly = null)
    {
        // Identifiers are quoted because some column names (key, value) are reserved words in T-SQL.
        static string Q(string c) => $"\"{c}\"";
        var all = keys.Concat(columns).ToArray();
        var update = updateOnly ?? columns;
        if (!IsSqlServer)
        {
            var sb = new StringBuilder($"INSERT INTO {table} ({string.Join(", ", all.Select(Q))}) VALUES ({string.Join(", ", all.Select(c => "@" + c))}) ON CONFLICT({string.Join(", ", keys.Select(Q))}) DO ");
            sb.Append(update.Length == 0 ? "NOTHING" : "UPDATE SET " + string.Join(", ", update.Select(c => $"{Q(c)} = excluded.{Q(c)}")));
            return sb.Append(';').ToString();
        }

        var merge = new StringBuilder($"MERGE {table} WITH (HOLDLOCK) AS t USING (SELECT {string.Join(", ", all.Select(c => $"@{c} AS {Q(c)}"))}) AS s ON ");
        merge.Append(string.Join(" AND ", keys.Select(k => $"t.{Q(k)} = s.{Q(k)}")));
        if (update.Length > 0)
        {
            merge.Append(" WHEN MATCHED THEN UPDATE SET ").Append(string.Join(", ", update.Select(c => $"{Q(c)} = s.{Q(c)}")));
        }

        merge.Append($" WHEN NOT MATCHED THEN INSERT ({string.Join(", ", all.Select(Q))}) VALUES ({string.Join(", ", all.Select(c => "s." + Q(c)))});");
        return merge.ToString();
    }

    /// <summary>Insert unless a row with the same key exists.</summary>
    public string InsertIgnore(string table, string[] keys, string[] columns) => Upsert(table, keys, columns, []);

    /// <summary>The paging tail after an ORDER BY clause: at most @limit rows, skipping @offset when given.</summary>
    public string Page(string limitParam, string? offsetParam = null) => IsSqlServer
        ? $" OFFSET {(offsetParam is null ? "0" : "@" + offsetParam)} ROWS FETCH NEXT @{limitParam} ROWS ONLY"
        : $" LIMIT @{limitParam}" + (offsetParam is null ? "" : $" OFFSET @{offsetParam}");

    /// <summary>The id of the row just inserted on this connection.</summary>
    public string LastId => IsSqlServer ? "SELECT CAST(@@IDENTITY AS BIGINT)" : "SELECT last_insert_rowid()";

    public static DbParameter Add(DbCommand cmd, string name, object? value)
    {
        var p = cmd.CreateParameter();
        p.ParameterName = "@" + name;
        p.Value = value ?? DBNull.Value;
        cmd.Parameters.Add(p);
        return p;
    }
}

public static class DbCommandExtensions
{
    /// <summary>A failure of the database or its file: what stores log and recover from instead of crashing a page.</summary>
    public static bool IsStorageFailure(this Exception ex) => ex is DbException or IOException or UnauthorizedAccessException;

    /// <summary>Adds @name (null becomes DBNull) and returns the command for chaining.</summary>
    public static DbCommand With(this DbCommand cmd, string name, object? value)
    {
        QuakeDatabase.Add(cmd, name, value);
        return cmd;
    }

    public static DbParameter Param(this DbCommand cmd, string name, object? value = null) => QuakeDatabase.Add(cmd, name, value);

    /// <summary>Reads an integer column whatever width the provider returns (SQL Server is strict about INT vs BIGINT).</summary>
    public static int Int(this DbDataReader r, int ordinal) => Convert.ToInt32(r.GetValue(ordinal), System.Globalization.CultureInfo.InvariantCulture);

    public static long Long(this DbDataReader r, int ordinal) => Convert.ToInt64(r.GetValue(ordinal), System.Globalization.CultureInfo.InvariantCulture);

    public static double Double(this DbDataReader r, int ordinal) => Convert.ToDouble(r.GetValue(ordinal), System.Globalization.CultureInfo.InvariantCulture);
}
