using Microsoft.Data.Sqlite;
using QuakeStream.Core.Storage;
using QuakeStream.Web.Admin;
using QuakeStream.Web.Services;

namespace QuakeStream.Web.Services.Push;

/// <summary>Where a subscriber wants alerts from.</summary>
public static class PushRegion
{
    public const string Turkey = "tr";
    public const string World = "world";
    public const string Province = "province";
}

/// <summary>
/// One browser's push subscription. The endpoint and keys are created by the browser's push
/// service; we keep nothing else about the person (no location, no account).
/// </summary>
public sealed record PushSubscription(
    string Endpoint,
    string P256dh,
    string Auth,
    double MinMagnitude,
    string Region,
    string? Province,
    string Lang,
    DateTimeOffset ConsentAt,
    IReadOnlyList<string>? Provinces = null)
{
    /// <summary>Picked provinces; older rows have only the single <see cref="Province"/>.</summary>
    public IReadOnlyList<string> ProvinceList => Provinces is { Count: > 0 } list ? list : Province is null ? [] : [Province];
}

public sealed record PushSettings(bool Enabled = true);

public sealed record PushStats(int Subscribers, int Turkey, int World, int Province, long Sent, long Failed, DateTimeOffset? LastSentAt, string? LastError);

/// <summary>Subscriptions table in the shared SQLite file, the VAPID key pair and the on/off switch.</summary>
public sealed class PushStore(QuakeDatabase database, ILogger<PushStore> logger)
{
    public const int MaxSubscriptions = 50_000;

    private readonly Lock _gate = new();
    private VapidKeys? _keys;
    private long _sent;
    private long _failed;
    private DateTimeOffset? _lastSentAt;
    private string? _lastError;
    private volatile bool _migrated;

    public bool IsAvailable => database.ConnectionString is not null;

    public PushSettings Settings { get; private set; } = new();

    public async Task LoadAsync(CancellationToken ct = default)
    {
        if (!IsAvailable)
        {
            return;
        }

        try
        {
            Settings = await SettingsTable.LoadAsync<PushSettings>(database, "push", ct) ?? new PushSettings();
            _keys = await SettingsTable.LoadAsync<VapidKeys>(database, "push.vapid", ct);
            if (_keys is null)
            {
                // Generated once on the server and kept in the database, never in the repository.
                _keys = VapidKeys.Create();
                await SettingsTable.SaveAsync(database, "push.vapid", _keys, ct);
            }
        }
        catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Push settings could not be loaded; push notifications are off");
            _keys = null;
        }
    }

    public VapidKeys? Keys => _keys;

    public async Task SaveSettingsAsync(PushSettings settings, CancellationToken ct = default)
    {
        Settings = settings;
        await SettingsTable.SaveAsync(database, "push", settings, ct);
    }

    public async Task<bool> UpsertAsync(PushSubscription s, CancellationToken ct = default)
    {
        await using var c = await OpenAsync(ct);
        await using (var count = c.CreateCommand())
        {
            count.CommandText = "SELECT COUNT(*) FROM push_subscriptions WHERE endpoint <> $endpoint";
            count.Parameters.AddWithValue("$endpoint", s.Endpoint);
            if (Convert.ToInt32(await count.ExecuteScalarAsync(ct)) >= MaxSubscriptions)
            {
                return false;
            }
        }

        await using var cmd = c.CreateCommand();
        cmd.CommandText = """
            INSERT INTO push_subscriptions (endpoint, p256dh, auth, min_magnitude, region, province, lang, consent_at, failures, provinces)
            VALUES ($endpoint, $p256dh, $auth, $min, $region, $province, $lang, $consent, 0, $provinces)
            ON CONFLICT(endpoint) DO UPDATE SET p256dh = excluded.p256dh, auth = excluded.auth, min_magnitude = excluded.min_magnitude,
                region = excluded.region, province = excluded.province, lang = excluded.lang, failures = 0, provinces = excluded.provinces
            """;
        cmd.Parameters.AddWithValue("$endpoint", s.Endpoint);
        cmd.Parameters.AddWithValue("$p256dh", s.P256dh);
        cmd.Parameters.AddWithValue("$auth", s.Auth);
        cmd.Parameters.AddWithValue("$min", s.MinMagnitude);
        cmd.Parameters.AddWithValue("$region", s.Region);
        cmd.Parameters.AddWithValue("$province", (object?)s.Province ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$lang", s.Lang);
        cmd.Parameters.AddWithValue("$consent", s.ConsentAt.ToUnixTimeMilliseconds());
        cmd.Parameters.AddWithValue("$provinces", (object?)AlertFilter.Join(s.Provinces) ?? DBNull.Value);
        await cmd.ExecuteNonQueryAsync(ct);
        return true;
    }

    public async Task<PushSubscription?> FindAsync(string endpoint, CancellationToken ct = default)
    {
        await using var c = await OpenAsync(ct);
        await using var cmd = c.CreateCommand();
        cmd.CommandText = Select + " WHERE endpoint = $endpoint";
        cmd.Parameters.AddWithValue("$endpoint", endpoint);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? Read(r) : null;
    }

    public async Task<bool> DeleteAsync(string endpoint, CancellationToken ct = default)
    {
        await using var c = await OpenAsync(ct);
        await using var cmd = c.CreateCommand();
        cmd.CommandText = "DELETE FROM push_subscriptions WHERE endpoint = $endpoint";
        cmd.Parameters.AddWithValue("$endpoint", endpoint);
        return await cmd.ExecuteNonQueryAsync(ct) > 0;
    }

    /// <summary>Subscribers whose threshold the event reaches; region and province are filtered by the caller.</summary>
    public async Task<List<PushSubscription>> ForMagnitudeAsync(double magnitude, CancellationToken ct = default)
    {
        await using var c = await OpenAsync(ct);
        await using var cmd = c.CreateCommand();
        cmd.CommandText = Select + " WHERE min_magnitude <= $mag";
        cmd.Parameters.AddWithValue("$mag", magnitude);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<PushSubscription>();
        while (await r.ReadAsync(ct))
        {
            list.Add(Read(r));
        }

        return list;
    }

    /// <summary>Counts a failed delivery; a subscription that keeps failing is dropped.</summary>
    public async Task FailedAsync(string endpoint, CancellationToken ct = default)
    {
        await using var c = await OpenAsync(ct);
        await using var cmd = c.CreateCommand();
        cmd.CommandText = "UPDATE push_subscriptions SET failures = failures + 1 WHERE endpoint = $endpoint; DELETE FROM push_subscriptions WHERE endpoint = $endpoint AND failures >= 5";
        cmd.Parameters.AddWithValue("$endpoint", endpoint);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task DeliveredAsync(string endpoint, CancellationToken ct = default)
    {
        await using var c = await OpenAsync(ct);
        await using var cmd = c.CreateCommand();
        cmd.CommandText = "UPDATE push_subscriptions SET failures = 0 WHERE endpoint = $endpoint AND failures > 0";
        cmd.Parameters.AddWithValue("$endpoint", endpoint);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public void Record(bool ok, string? error = null)
    {
        lock (_gate)
        {
            if (ok)
            {
                _sent++;
                _lastSentAt = DateTimeOffset.UtcNow;
            }
            else
            {
                _failed++;
                _lastError = error;
            }
        }
    }

    public async Task<PushStats> StatsAsync(CancellationToken ct = default)
    {
        var (total, tr, world, province) = (0, 0, 0, 0);
        if (IsAvailable)
        {
            await using var c = await OpenAsync(ct);
            await using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT region, COUNT(*) FROM push_subscriptions GROUP BY region";
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
            {
                var n = r.GetInt32(1);
                total += n;
                switch (r.GetString(0))
                {
                    case PushRegion.Turkey: tr += n; break;
                    case PushRegion.World: world += n; break;
                    case PushRegion.Province: province += n; break;
                }
            }
        }

        lock (_gate)
        {
            return new PushStats(total, tr, world, province, _sent, _failed, _lastSentAt, _lastError);
        }
    }

    private const string Select = "SELECT endpoint, p256dh, auth, min_magnitude, region, province, lang, consent_at, provinces FROM push_subscriptions";

    private static PushSubscription Read(SqliteDataReader r) => new(
        r.GetString(0), r.GetString(1), r.GetString(2), r.GetDouble(3), r.GetString(4),
        r.IsDBNull(5) ? null : r.GetString(5), r.GetString(6), DateTimeOffset.FromUnixTimeMilliseconds(r.GetInt64(7)),
        r.IsDBNull(8) ? null : AlertFilter.Split(r.GetString(8)));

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
            CREATE TABLE IF NOT EXISTS push_subscriptions (
                endpoint      TEXT PRIMARY KEY,
                p256dh        TEXT NOT NULL,
                auth          TEXT NOT NULL,
                min_magnitude REAL NOT NULL,
                region        TEXT NOT NULL,
                province      TEXT NULL,
                lang          TEXT NOT NULL,
                consent_at    INTEGER NOT NULL,
                failures      INTEGER NOT NULL DEFAULT 0
            );
            CREATE INDEX IF NOT EXISTS ix_push_min ON push_subscriptions (min_magnitude);
            """;
        await cmd.ExecuteNonQueryAsync(ct);
        if (!_migrated)
        {
            // Several provinces per subscription: tables created before this column get it added in place.
            await using var columns = c.CreateCommand();
            columns.CommandText = "SELECT COUNT(*) FROM pragma_table_info('push_subscriptions') WHERE name = 'provinces'";
            if (Convert.ToInt32(await columns.ExecuteScalarAsync(ct)) == 0)
            {
                await using var alter = c.CreateCommand();
                alter.CommandText = "ALTER TABLE push_subscriptions ADD COLUMN provinces TEXT NULL";
                await alter.ExecuteNonQueryAsync(ct);
            }

            _migrated = true;
        }

        return c;
    }
}
