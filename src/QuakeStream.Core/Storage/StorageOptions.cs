namespace QuakeStream.Core.Storage;

public sealed class StorageOptions
{
    /// <summary>
    /// SQLite database file, relative to the content root. Empty switches persistence off.
    /// The default lives in App_Data, which ASP.NET Core never serves and the deploy never deletes.
    /// </summary>
    public string? Path { get; set; } = "App_Data/quakestream.db";

    /// <summary>How much history is loaded back into memory (map, list, charts) at startup.</summary>
    public TimeSpan HistoryWindow { get; set; } = TimeSpan.FromDays(30);
}

/// <summary>Resolved SQLite file shared by the quake history, the admin accounts and the application log; null when storage is off.</summary>
public sealed record QuakeDatabase(string? Path)
{
    public string? ConnectionString => Path is null ? null : new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
    {
        DataSource = Path,
        Mode = Microsoft.Data.Sqlite.SqliteOpenMode.ReadWriteCreate,
        DefaultTimeout = 15,
        // A pooled connection can keep a schema snapshot from before another component created its table
        // (settings at startup, admins later) and then fail with "no such table". Opening a SQLite file is cheap.
        Pooling = false,
    }.ToString();
}
