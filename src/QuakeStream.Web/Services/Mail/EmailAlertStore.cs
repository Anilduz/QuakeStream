using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using QuakeStream.Core.Storage;
using QuakeStream.Web.Admin;

namespace QuakeStream.Web.Services.Mail;

/// <summary>What a subscriber picked: threshold, region (<see cref="AlertFilter"/>), provinces and language.</summary>
public sealed record EmailAlertPrefs(double MinMagnitude, string Region, IReadOnlyList<string> Provinces, string Lang);

/// <summary>A confirmed e-mail subscriber.</summary>
public sealed record EmailSubscriber(long Id, string Email, EmailAlertPrefs Prefs);

/// <summary>A confirmation to send after a sign-up; <see cref="Token"/> exists only in this mail.</summary>
public sealed record EmailConfirmation(long Id, string Email, string Token, string Lang);

public sealed record EmailAlertCounts(int Confirmed, int Unconfirmed, int Turkey, int Provinces, int World);

/// <summary>
/// E-mail alert subscriptions (double opt-in). The confirmation token is stored only as a SHA-256
/// hash; unsubscribe links carry an HMAC of the row, so nothing secret per row is kept in plain text.
/// Unconfirmed rows are deleted after <see cref="ConfirmWindow"/>.
/// </summary>
public sealed class EmailAlertStore(QuakeDatabase database, ILogger<EmailAlertStore> logger)
{
    public const int MaxSubscribers = 50_000;

    public static readonly TimeSpan ConfirmWindow = TimeSpan.FromHours(48);

    /// <summary>At most one confirmation mail per address in this time, so a form can't be used to flood someone.</summary>
    public static readonly TimeSpan ConfirmCooldown = TimeSpan.FromMinutes(15);

    private byte[]? _key;

    public bool IsAvailable => database.ConnectionString is not null && _key is not null;

    public async Task LoadAsync(CancellationToken ct = default)
    {
        if (database.ConnectionString is null)
        {
            return;
        }

        try
        {
            var stored = await SettingsTable.LoadAsync<string>(database, "mail.key", ct);
            if (stored is null)
            {
                // Generated once on the server and kept in the database, never in the repository.
                stored = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
                await SettingsTable.SaveAsync(database, "mail.key", stored, ct);
            }

            _key = Convert.FromBase64String(stored);
        }
        catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException or FormatException or JsonException)
        {
            logger.LogWarning(ex, "E-mail alert key could not be loaded; e-mail alerts are off");
            _key = null;
        }
    }

    /// <summary>
    /// Records a sign-up or a settings change. Returns a confirmation to mail, or null when no mail
    /// should go out (one was sent moments ago, or the table is full). The caller answers the same
    /// way in every case, so the form never tells whether an address is already subscribed.
    /// </summary>
    public async Task<EmailConfirmation?> SubscribeAsync(string email, EmailAlertPrefs prefs, DateTimeOffset now, CancellationToken ct = default)
    {
        var token = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        var pending = JsonSerializer.Serialize(new Pending(prefs.MinMagnitude, prefs.Region, AlertFilter.Join(prefs.Provinces), prefs.Lang, now.ToUnixTimeMilliseconds()));
        await using var c = await OpenAsync(ct);
        await using var tx = (SqliteTransaction)await c.BeginTransactionAsync(ct);

        long? id = null;
        await using (var find = c.CreateCommand())
        {
            find.Transaction = tx;
            find.CommandText = "SELECT id, confirm_sent_at FROM email_alerts WHERE email = $email";
            find.Parameters.AddWithValue("$email", email);
            await using var r = await find.ExecuteReaderAsync(ct);
            if (await r.ReadAsync(ct))
            {
                if (!r.IsDBNull(1) && now - DateTimeOffset.FromUnixTimeMilliseconds(r.GetInt64(1)) < ConfirmCooldown)
                {
                    return null;
                }

                id = r.GetInt64(0);
            }
        }

        await using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        if (id is null)
        {
            await using (var count = c.CreateCommand())
            {
                count.Transaction = tx;
                count.CommandText = "SELECT COUNT(*) FROM email_alerts";
                if (Convert.ToInt32(await count.ExecuteScalarAsync(ct)) >= MaxSubscribers)
                {
                    return null;
                }
            }

            // New address: settings are stored, but nothing is sent to it except the confirmation until it is confirmed.
            cmd.CommandText = """
                INSERT INTO email_alerts (email, min_magnitude, region, provinces, lang, consent_at, created_at, confirmed_at, token_hash, token_expires, pending, confirm_sent_at)
                VALUES ($email, $min, $region, $provinces, $lang, $now, $now, NULL, $hash, $expires, $pending, $now)
                RETURNING id
                """;
            cmd.Parameters.AddWithValue("$email", email);
            cmd.Parameters.AddWithValue("$min", prefs.MinMagnitude);
            cmd.Parameters.AddWithValue("$region", prefs.Region);
            cmd.Parameters.AddWithValue("$provinces", (object?)AlertFilter.Join(prefs.Provinces) ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$lang", prefs.Lang);
        }
        else
        {
            // Known address (confirmed or not): the new settings wait in "pending" until the link is used,
            // so nobody can change someone else's alerts by typing their address.
            cmd.CommandText = """
                UPDATE email_alerts SET token_hash = $hash, token_expires = $expires, pending = $pending, confirm_sent_at = $now
                WHERE id = $id
                RETURNING id
                """;
            cmd.Parameters.AddWithValue("$id", id.Value);
        }

        cmd.Parameters.AddWithValue("$now", now.ToUnixTimeMilliseconds());
        cmd.Parameters.AddWithValue("$hash", Hash(token));
        cmd.Parameters.AddWithValue("$expires", (now + ConfirmWindow).ToUnixTimeMilliseconds());
        cmd.Parameters.AddWithValue("$pending", pending);
        var newId = Convert.ToInt64(await cmd.ExecuteScalarAsync(ct));
        await tx.CommitAsync(ct);
        return new EmailConfirmation(newId, email, token, prefs.Lang);
    }

    /// <summary>Confirms the sign-up or settings change that <paramref name="token"/> was mailed for.</summary>
    public async Task<EmailSubscriber?> ConfirmAsync(string? token, DateTimeOffset now, CancellationToken ct = default)
    {
        if (token is not { Length: > 20 and < 100 })
        {
            return null;
        }

        await using var c = await OpenAsync(ct);
        await using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT id, pending FROM email_alerts WHERE token_hash = $hash AND token_expires > $now";
        cmd.Parameters.AddWithValue("$hash", Hash(token));
        cmd.Parameters.AddWithValue("$now", now.ToUnixTimeMilliseconds());
        long id;
        Pending? p;
        await using (var r = await cmd.ExecuteReaderAsync(ct))
        {
            if (!await r.ReadAsync(ct))
            {
                return null;
            }

            id = r.GetInt64(0);
            p = r.IsDBNull(1) ? null : JsonSerializer.Deserialize<Pending>(r.GetString(1));
        }

        await using var update = c.CreateCommand();
        update.CommandText = """
            UPDATE email_alerts SET
                min_magnitude = COALESCE($min, min_magnitude), region = COALESCE($region, region),
                provinces = CASE WHEN $hasPending THEN $provinces ELSE provinces END,
                lang = COALESCE($lang, lang), consent_at = COALESCE($consent, consent_at),
                confirmed_at = COALESCE(confirmed_at, $now), token_hash = NULL, token_expires = NULL, pending = NULL
            WHERE id = $id
            """;
        update.Parameters.AddWithValue("$id", id);
        update.Parameters.AddWithValue("$now", now.ToUnixTimeMilliseconds());
        update.Parameters.AddWithValue("$hasPending", p is not null);
        update.Parameters.AddWithValue("$min", (object?)p?.MinMagnitude ?? DBNull.Value);
        update.Parameters.AddWithValue("$region", (object?)p?.Region ?? DBNull.Value);
        update.Parameters.AddWithValue("$provinces", (object?)p?.Provinces ?? DBNull.Value);
        update.Parameters.AddWithValue("$lang", (object?)p?.Lang ?? DBNull.Value);
        update.Parameters.AddWithValue("$consent", (object?)p?.ConsentAt ?? DBNull.Value);
        await update.ExecuteNonQueryAsync(ct);
        return await FindAsync(c, id, ct);
    }

    /// <summary>Deletes the row when <paramref name="token"/> is its unsubscribe token. Returns its language, or null.</summary>
    public async Task<string?> UnsubscribeAsync(long id, string? token, CancellationToken ct = default)
    {
        if (token is not { Length: > 20 and < 100 })
        {
            return null;
        }

        await using var c = await OpenAsync(ct);
        if (await FindAsync(c, id, ct, confirmedOnly: false) is not { } row
            || !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(UnsubscribeToken(row.Id, row.Email)), Encoding.ASCII.GetBytes(token)))
        {
            return null;
        }

        await using var cmd = c.CreateCommand();
        cmd.CommandText = "DELETE FROM email_alerts WHERE id = $id";
        cmd.Parameters.AddWithValue("$id", id);
        await cmd.ExecuteNonQueryAsync(ct);
        return row.Prefs.Lang;
    }

    /// <summary>Token for the unsubscribe link of row <paramref name="id"/>; changes if the key or address changes.</summary>
    public string UnsubscribeToken(long id, string email)
    {
        var key = _key ?? throw new InvalidOperationException("E-mail alerts are off.");
        return Base64Url.EncodeToString(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes($"unsubscribe:{id}:{email.ToLowerInvariant()}")));
    }

    /// <summary>Confirmed subscribers whose threshold <paramref name="magnitude"/> reaches.</summary>
    public async Task<List<EmailSubscriber>> ForMagnitudeAsync(double magnitude, CancellationToken ct = default)
    {
        await using var c = await OpenAsync(ct);
        await using var cmd = c.CreateCommand();
        cmd.CommandText = Select + " WHERE confirmed_at IS NOT NULL AND min_magnitude <= $mag";
        cmd.Parameters.AddWithValue("$mag", magnitude);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<EmailSubscriber>();
        while (await r.ReadAsync(ct))
        {
            list.Add(Read(r));
        }

        return list;
    }

    /// <summary>Deletes unconfirmed sign-ups older than 48 hours and drops expired pending changes.</summary>
    public async Task<int> ExpireAsync(DateTimeOffset now, CancellationToken ct = default)
    {
        await using var c = await OpenAsync(ct);
        await using var cmd = c.CreateCommand();
        cmd.CommandText = """
            DELETE FROM email_alerts WHERE confirmed_at IS NULL AND created_at <= $cutoff;
            UPDATE email_alerts SET token_hash = NULL, token_expires = NULL, pending = NULL WHERE confirmed_at IS NOT NULL AND token_expires <= $now;
            """;
        cmd.Parameters.AddWithValue("$cutoff", (now - ConfirmWindow).ToUnixTimeMilliseconds());
        cmd.Parameters.AddWithValue("$now", now.ToUnixTimeMilliseconds());
        return await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<EmailAlertCounts> CountsAsync(CancellationToken ct = default)
    {
        if (database.ConnectionString is null)
        {
            return new EmailAlertCounts(0, 0, 0, 0, 0);
        }

        await using var c = await OpenAsync(ct);
        await using var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT
                COALESCE(SUM(confirmed_at IS NOT NULL), 0), COALESCE(SUM(confirmed_at IS NULL), 0),
                COALESCE(SUM(confirmed_at IS NOT NULL AND region = 'tr'), 0),
                COALESCE(SUM(confirmed_at IS NOT NULL AND region = 'province'), 0),
                COALESCE(SUM(confirmed_at IS NOT NULL AND region = 'world'), 0)
            FROM email_alerts
            """;
        await using var r = await cmd.ExecuteReaderAsync(ct);
        await r.ReadAsync(ct);
        return new EmailAlertCounts(r.GetInt32(0), r.GetInt32(1), r.GetInt32(2), r.GetInt32(3), r.GetInt32(4));
    }

    private sealed record Pending(double MinMagnitude, string Region, string? Provinces, string Lang, long ConsentAt);

    private const string Select = "SELECT id, email, min_magnitude, region, provinces, lang FROM email_alerts";

    private static EmailSubscriber Read(SqliteDataReader r) => new(
        r.GetInt64(0), r.GetString(1),
        new EmailAlertPrefs(r.GetDouble(2), r.GetString(3), AlertFilter.Split(r.IsDBNull(4) ? null : r.GetString(4)), r.GetString(5)));

    private static async Task<EmailSubscriber?> FindAsync(SqliteConnection c, long id, CancellationToken ct, bool confirmedOnly = true)
    {
        await using var cmd = c.CreateCommand();
        cmd.CommandText = Select + " WHERE id = $id" + (confirmedOnly ? " AND confirmed_at IS NOT NULL" : "");
        cmd.Parameters.AddWithValue("$id", id);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? Read(r) : null;
    }

    private static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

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
            CREATE TABLE IF NOT EXISTS email_alerts (
                id              INTEGER PRIMARY KEY AUTOINCREMENT,
                email           TEXT NOT NULL UNIQUE COLLATE NOCASE,
                min_magnitude   REAL NOT NULL,
                region          TEXT NOT NULL,
                provinces       TEXT NULL,
                lang            TEXT NOT NULL,
                consent_at      INTEGER NOT NULL,
                created_at      INTEGER NOT NULL,
                confirmed_at    INTEGER NULL,
                token_hash      TEXT NULL,
                token_expires   INTEGER NULL,
                pending         TEXT NULL,
                confirm_sent_at INTEGER NULL
            );
            CREATE INDEX IF NOT EXISTS ix_email_alerts_token ON email_alerts (token_hash);
            """;
        await cmd.ExecuteNonQueryAsync(ct);
        return c;
    }
}
