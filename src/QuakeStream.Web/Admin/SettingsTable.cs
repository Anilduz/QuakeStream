using System.Text.Json;
using Microsoft.Data.Sqlite;
using QuakeStream.Core.Storage;

namespace QuakeStream.Web.Admin;

/// <summary>Small JSON key/value settings kept in the shared SQLite file.</summary>
public static class SettingsTable
{
    public static async Task<T?> LoadAsync<T>(QuakeDatabase database, string key, CancellationToken ct = default)
    {
        if (database.ConnectionString is not { } cs || database.Path is not { } path || !File.Exists(path))
        {
            return default;
        }

        await using var c = new SqliteConnection(cs);
        await c.OpenAsync(ct);
        await EnsureAsync(c, ct);
        await using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT value FROM settings WHERE key = $key";
        cmd.Parameters.AddWithValue("$key", key);
        return await cmd.ExecuteScalarAsync(ct) is string json ? JsonSerializer.Deserialize<T>(json) : default;
    }

    /// <returns>False when storage is off; throws when it is on but not writable.</returns>
    public static async Task<bool> SaveAsync<T>(QuakeDatabase database, string key, T value, CancellationToken ct = default)
    {
        if (database.ConnectionString is not { } cs)
        {
            return false;
        }

        var dir = Path.GetDirectoryName(Path.GetFullPath(database.Path!));
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        await using var c = new SqliteConnection(cs);
        await c.OpenAsync(ct);
        await EnsureAsync(c, ct);
        await using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT INTO settings (key, value) VALUES ($key, $value) ON CONFLICT(key) DO UPDATE SET value = excluded.value";
        cmd.Parameters.AddWithValue("$key", key);
        cmd.Parameters.AddWithValue("$value", JsonSerializer.Serialize(value));
        await cmd.ExecuteNonQueryAsync(ct);
        return true;
    }

    private static async Task EnsureAsync(SqliteConnection c, CancellationToken ct)
    {
        await using var cmd = c.CreateCommand();
        cmd.CommandText = "CREATE TABLE IF NOT EXISTS settings (key TEXT PRIMARY KEY, value TEXT NOT NULL)";
        await cmd.ExecuteNonQueryAsync(ct);
    }
}
