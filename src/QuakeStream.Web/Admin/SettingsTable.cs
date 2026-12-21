using System.Text.Json;
using System.Data.Common;
using QuakeStream.Core.Storage;

namespace QuakeStream.Web.Admin;

/// <summary>Small JSON key/value settings kept in the app database.</summary>
public static class SettingsTable
{
    public static async Task<T?> LoadAsync<T>(QuakeDatabase database, string key, CancellationToken ct = default)
    {
        if (!database.MayHaveData)
        {
            return default;
        }

        await using var c = await database.OpenAsync(ct);
        await EnsureAsync(database, c, ct);
        await using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT \"value\" FROM settings WHERE \"key\" = @key";
        cmd.Param("key", key);
        return await cmd.ExecuteScalarAsync(ct) is string json ? JsonSerializer.Deserialize<T>(json) : default;
    }

    /// <returns>False when storage is off; throws when it is on but not writable.</returns>
    public static async Task<bool> SaveAsync<T>(QuakeDatabase database, string key, T value, CancellationToken ct = default)
    {
        if (!database.IsEnabled)
        {
            return false;
        }

        await using var c = await database.OpenAsync(ct);
        await EnsureAsync(database, c, ct);
        await using var cmd = c.CreateCommand();
        cmd.CommandText = database.Upsert("settings", ["key"], ["value"]);
        cmd.Param("key", key);
        cmd.Param("value", JsonSerializer.Serialize(value));
        await cmd.ExecuteNonQueryAsync(ct);
        return true;
    }

    internal static async Task EnsureAsync(QuakeDatabase database, DbConnection c, CancellationToken ct)
    {
        await using var cmd = c.CreateCommand();
        cmd.CommandText = database.CreateTable("settings", "\"key\" {key} PRIMARY KEY, \"value\" {text} NOT NULL");
        await cmd.ExecuteNonQueryAsync(ct);
    }
}
