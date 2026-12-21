using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Data.Common;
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

    public bool IsAvailable => database.IsEnabled && _key is not null;

    public async Task LoadAsync(CancellationToken ct = default)
    {
        if (!database.IsEnabled)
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
        catch (Exception ex) when (ex is DbException or IOException or UnauthorizedAccessException or FormatException or JsonException)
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
        await using var tx = await c.BeginTransactionAsync(ct);

        long? id = null;
        await using (var find = c.CreateCommand())
        {
            find.Transaction = tx;
            find.CommandText = "SELECT id, confirm_sent_at FROM email_alerts WHERE email = @email";
            find.Param("email", email);
            await using var r = await find.ExecuteReaderAsync(ct);
            if (await r.ReadAsync(ct))
            {
                if (!r.IsDBNull(1) && now - DateTimeOffset.FromUnixTimeMilliseconds(r.Long(1)) < ConfirmCooldown)
                {
                    return null;
                }

                id = r.Long(0);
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
            cmd.CommandText = $"""
                INSERT INTO email_alerts (email, min_magnitude, region, provinces, lang, consent_at, created_at, confirmed_at, token_hash, token_expires, pending, confirm_sent_at)
                {(database.IsSqlServer ? "OUTPUT INSERTED.id" : "")}
                VALUES (@email, @min, @region, @provinces, @lang, @now, @now, NULL, @hash, @expires, @pending, @now)
                {(database.IsSqlServer ? "" : "RETURNING id")}
                """;
            cmd.Param("email", email);
            cmd.Param("min", prefs.MinMagnitude);
            cmd.Param("region", prefs.Region);
            cmd.Param("provinces", (object?)AlertFilter.Join(prefs.Provinces) ?? DBNull.Value);
            cmd.Param("lang", prefs.Lang);
        }
        else
        {
            // Known address (confirmed or not): the new settings wait in "pending" until the link is used,
            // so nobody can change someone else's alerts by typing their address.
            cmd.CommandText = $"""
                UPDATE email_alerts SET token_hash = @hash, token_expires = @expires, pending = @pending, confirm_sent_at = @now
                {(database.IsSqlServer ? "OUTPUT INSERTED.id" : "")}
                WHERE id = @id
                {(database.IsSqlServer ? "" : "RETURNING id")}
                """;
            cmd.Param("id", id.Value);
        }

        cmd.Param("now", now.ToUnixTimeMilliseconds());
        cmd.Param("hash", Hash(token));
        cmd.Param("expires", (now + ConfirmWindow).ToUnixTimeMilliseconds());
        cmd.Param("pending", pending);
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
        cmd.CommandText = "SELECT id, pending FROM email_alerts WHERE token_hash = @hash AND token_expires > @now";
        cmd.Param("hash", Hash(token));
        cmd.Param("now", now.ToUnixTimeMilliseconds());
        long id;
        Pending? p;
        await using (var r = await cmd.ExecuteReaderAsync(ct))
        {
            if (!await r.ReadAsync(ct))
            {
                return null;
            }

            id = r.Long(0);
            p = r.IsDBNull(1) ? null : JsonSerializer.Deserialize<Pending>(r.GetString(1));
        }

        await using var update = c.CreateCommand();
        update.CommandText = """
            UPDATE email_alerts SET
                min_magnitude = COALESCE(@min, min_magnitude), region = COALESCE(@region, region),
                provinces = CASE WHEN @hasPending = 1 THEN @provinces ELSE provinces END,
                lang = COALESCE(@lang, lang), consent_at = COALESCE(@consent, consent_at),
                confirmed_at = COALESCE(confirmed_at, @now), token_hash = NULL, token_expires = NULL, pending = NULL
            WHERE id = @id
            """;
        update.Param("id", id);
        update.Param("now", now.ToUnixTimeMilliseconds());
        update.Param("hasPending", p is not null ? 1 : 0);
        update.Param("min", (object?)p?.MinMagnitude ?? DBNull.Value);
        update.Param("region", (object?)p?.Region ?? DBNull.Value);
        update.Param("provinces", (object?)p?.Provinces ?? DBNull.Value);
        update.Param("lang", (object?)p?.Lang ?? DBNull.Value);
        update.Param("consent", (object?)p?.ConsentAt ?? DBNull.Value);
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
        cmd.CommandText = "DELETE FROM email_alerts WHERE id = @id";
        cmd.Param("id", id);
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
        cmd.CommandText = Select + " WHERE confirmed_at IS NOT NULL AND min_magnitude <= @mag";
        cmd.Param("mag", magnitude);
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
            DELETE FROM email_alerts WHERE confirmed_at IS NULL AND created_at <= @cutoff;
            UPDATE email_alerts SET token_hash = NULL, token_expires = NULL, pending = NULL WHERE confirmed_at IS NOT NULL AND token_expires <= @now;
            """;
        cmd.Param("cutoff", (now - ConfirmWindow).ToUnixTimeMilliseconds());
        cmd.Param("now", now.ToUnixTimeMilliseconds());
        return await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<EmailAlertCounts> CountsAsync(CancellationToken ct = default)
    {
        if (!database.IsEnabled)
        {
            return new EmailAlertCounts(0, 0, 0, 0, 0);
        }

        await using var c = await OpenAsync(ct);
        await using var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT
                COALESCE(SUM(CASE WHEN confirmed_at IS NOT NULL THEN 1 ELSE 0 END), 0),
                COALESCE(SUM(CASE WHEN confirmed_at IS NULL THEN 1 ELSE 0 END), 0),
                COALESCE(SUM(CASE WHEN confirmed_at IS NOT NULL AND region = 'tr' THEN 1 ELSE 0 END), 0),
                COALESCE(SUM(CASE WHEN confirmed_at IS NOT NULL AND region = 'province' THEN 1 ELSE 0 END), 0),
                COALESCE(SUM(CASE WHEN confirmed_at IS NOT NULL AND region = 'world' THEN 1 ELSE 0 END), 0)
            FROM email_alerts
            """;
        await using var r = await cmd.ExecuteReaderAsync(ct);
        await r.ReadAsync(ct);
        return new EmailAlertCounts(r.Int(0), r.Int(1), r.Int(2), r.Int(3), r.Int(4));
    }

    private sealed record Pending(double MinMagnitude, string Region, string? Provinces, string Lang, long ConsentAt);

    private const string Select = "SELECT id, email, min_magnitude, region, provinces, lang FROM email_alerts";

    private static EmailSubscriber Read(DbDataReader r) => new(
        r.Long(0), r.GetString(1),
        new EmailAlertPrefs(r.Double(2), r.GetString(3), AlertFilter.Split(r.IsDBNull(4) ? null : r.GetString(4)), r.GetString(5)));

    private static async Task<EmailSubscriber?> FindAsync(DbConnection c, long id, CancellationToken ct, bool confirmedOnly = true)
    {
        await using var cmd = c.CreateCommand();
        cmd.CommandText = Select + " WHERE id = @id" + (confirmedOnly ? " AND confirmed_at IS NOT NULL" : "");
        cmd.Param("id", id);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? Read(r) : null;
    }

    private static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private async Task<DbConnection> OpenAsync(CancellationToken ct)
    {
        var c = await database.OpenAsync(ct);
        await using var cmd = c.CreateCommand();
        cmd.CommandText = database.CreateTable("email_alerts", """
                id              {id},
                email           {key} {nocase} NOT NULL UNIQUE,
                min_magnitude   {real} NOT NULL,
                region          {key} NOT NULL,
                provinces       {text} NULL,
                lang            {key} NOT NULL,
                consent_at      {int} NOT NULL,
                created_at      {int} NOT NULL,
                confirmed_at    {int} NULL,
                token_hash      {key} NULL,
                token_expires   {int} NULL,
                pending         {text} NULL,
                confirm_sent_at {int} NULL
            """)
            + database.CreateIndex("ix_email_alerts_token", "email_alerts", "token_hash");
        await cmd.ExecuteNonQueryAsync(ct);
        return c;
    }
}
