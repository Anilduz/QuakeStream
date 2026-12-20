using System.Collections.Concurrent;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using QuakeStream.Core.Storage;

namespace QuakeStream.Web.Admin;

public sealed class AdminOptions
{
    /// <summary>First administrator, created when there is none yet. Put these in appsettings.Local.json on the server only.</summary>
    public string? Username { get; set; }

    /// <summary>Read once to create the account (stored as a PBKDF2 hash); can be removed afterwards.</summary>
    public string? Password { get; set; }
}

/// <summary>
/// Admin accounts in the <c>admins</c> table of the SQLite file. Passwords are PBKDF2 hashes
/// (ASP.NET Core Identity's hasher). Failed logins lock the account for 15 minutes after 5 tries.
/// </summary>
public sealed partial class AdminAccounts(QuakeDatabase database, Microsoft.Extensions.Options.IOptions<AdminOptions> options, ILogger<AdminAccounts> logger)
{
    public const int MinPasswordLength = 12;
    private const int MaxFailures = 5;
    private static readonly TimeSpan LockoutTime = TimeSpan.FromMinutes(15);

    private readonly PasswordHasher<string> _hasher = new();
    private readonly ConcurrentDictionary<string, (int Failures, DateTimeOffset Until)> _failures = new(StringComparer.OrdinalIgnoreCase);
    private bool _initialized;

    /// <summary>Why the account from configuration was not created, shown on the sign-in page.</summary>
    public string? SeedProblem { get; private set; }

    public bool IsAvailable => database.ConnectionString is not null;

    public enum LoginResult { Ok, Invalid, LockedOut, Unavailable }

    public async Task EnsureAsync(CancellationToken ct = default)
    {
        if (_initialized || database.ConnectionString is null)
        {
            return;
        }

        var dir = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(database.Path!));
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        await using var c = await OpenAsync(ct);
        await using var cmd = c.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS admins (
                username      TEXT PRIMARY KEY COLLATE NOCASE,
                password_hash TEXT NOT NULL,
                stamp         TEXT NOT NULL,
                created_at    INTEGER NOT NULL,
                last_login_at INTEGER NULL);
            """;
        await cmd.ExecuteNonQueryAsync(ct);

        cmd.CommandText = "SELECT COUNT(*) FROM admins";
        var count = Convert.ToInt32(await cmd.ExecuteScalarAsync(ct));
        var o = options.Value;
        if (count == 0 && !string.IsNullOrWhiteSpace(o.Username) && !string.IsNullOrEmpty(o.Password))
        {
            if (o.Password.Length < MinPasswordLength)
            {
                LogSeedPasswordTooShort(MinPasswordLength);
                SeedProblem = $"appsettings.Local.json içindeki şifre en az {MinPasswordLength} karakter olmalı; hesap oluşturulmadı.";
            }
            else
            {
                await InsertAsync(c, o.Username.Trim(), o.Password, ct);
                LogSeeded(o.Username.Trim());
            }
        }

        _initialized = true;
    }

    public async Task<bool> HasAnyAsync(CancellationToken ct = default)
    {
        if (!IsAvailable)
        {
            return false;
        }

        await EnsureAsync(ct);
        await using var c = await OpenAsync(ct);
        await using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM admins";
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct)) > 0;
    }

    public async Task<(LoginResult Result, string? Stamp)> VerifyAsync(string username, string password, CancellationToken ct = default)
    {
        if (!IsAvailable)
        {
            return (LoginResult.Unavailable, null);
        }

        username = username.Trim();
        if (_failures.TryGetValue(username, out var f) && f.Failures >= MaxFailures && f.Until > DateTimeOffset.UtcNow)
        {
            return (LoginResult.LockedOut, null);
        }

        await EnsureAsync(ct);
        await using var c = await OpenAsync(ct);
        await using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT password_hash, stamp FROM admins WHERE username = $u";
        cmd.Parameters.AddWithValue("$u", username);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var found = await r.ReadAsync(ct);
        var hash = found ? r.GetString(0) : _hasher.HashPassword(username, "timing-equaliser"); // same work for unknown users
        var stamp = found ? r.GetString(1) : null;
        await r.DisposeAsync();

        var ok = found && _hasher.VerifyHashedPassword(username, hash, password) != PasswordVerificationResult.Failed;
        if (!ok)
        {
            var now = DateTimeOffset.UtcNow;
            _failures.AddOrUpdate(username, _ => (1, now + LockoutTime),
                (_, old) => old.Until < now ? (1, now + LockoutTime) : (old.Failures + 1, now + LockoutTime));
            LogFailed(username);
            return (LoginResult.Invalid, null);
        }

        _failures.TryRemove(username, out _);
        cmd.CommandText = "UPDATE admins SET last_login_at = $at WHERE username = $u";
        cmd.Parameters.AddWithValue("$at", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        await cmd.ExecuteNonQueryAsync(ct);
        LogLoggedIn(username);
        return (LoginResult.Ok, stamp);
    }

    /// <summary>True while the cookie's stamp still matches; a password change signs out every session.</summary>
    public async Task<bool> IsStampValidAsync(string? username, string? stamp, CancellationToken ct = default)
    {
        if (!IsAvailable || username is null || stamp is null)
        {
            return false;
        }

        await using var c = await OpenAsync(ct);
        await using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT stamp FROM admins WHERE username = $u";
        cmd.Parameters.AddWithValue("$u", username);
        return await cmd.ExecuteScalarAsync(ct) is string current && current == stamp;
    }

    public async Task<string?> ChangePasswordAsync(string username, string current, string next, CancellationToken ct = default)
    {
        if (next.Length < MinPasswordLength)
        {
            return null;
        }

        var (result, _) = await VerifyAsync(username, current, ct);
        if (result != LoginResult.Ok)
        {
            return null;
        }

        var stamp = Guid.NewGuid().ToString("N");
        await using var c = await OpenAsync(ct);
        await using var cmd = c.CreateCommand();
        cmd.CommandText = "UPDATE admins SET password_hash = $h, stamp = $s WHERE username = $u";
        cmd.Parameters.AddWithValue("$h", _hasher.HashPassword(username, next));
        cmd.Parameters.AddWithValue("$s", stamp);
        cmd.Parameters.AddWithValue("$u", username);
        await cmd.ExecuteNonQueryAsync(ct);
        LogPasswordChanged(username);
        return stamp;
    }

    private async Task InsertAsync(SqliteConnection c, string username, string password, CancellationToken ct)
    {
        await using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT INTO admins (username, password_hash, stamp, created_at) VALUES ($u, $h, $s, $t)";
        cmd.Parameters.AddWithValue("$u", username);
        cmd.Parameters.AddWithValue("$h", _hasher.HashPassword(username, password));
        cmd.Parameters.AddWithValue("$s", Guid.NewGuid().ToString("N"));
        cmd.Parameters.AddWithValue("$t", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private async Task<SqliteConnection> OpenAsync(CancellationToken ct)
    {
        var c = new SqliteConnection(database.ConnectionString);
        await c.OpenAsync(ct);
        return c;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Admin account {Username} created from configuration")]
    private partial void LogSeeded(string username);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Admin:Password is shorter than {Min} characters; no admin account was created")]
    private partial void LogSeedPasswordTooShort(int min);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed admin login for {Username}")]
    private partial void LogFailed(string username);

    [LoggerMessage(Level = LogLevel.Information, Message = "Admin {Username} signed in")]
    private partial void LogLoggedIn(string username);

    [LoggerMessage(Level = LogLevel.Information, Message = "Admin {Username} changed the password")]
    private partial void LogPasswordChanged(string username);
}
