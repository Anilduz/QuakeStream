using System.Threading.Channels;
using Microsoft.Data.Sqlite;
using QuakeStream.Core.Storage;

namespace QuakeStream.Web.Admin;

public sealed record LogEntry(long Id, DateTimeOffset At, LogLevel Level, string Category, string Message, string? Exception, string? Path);

/// <summary>
/// Application log for the admin panel: the last entries in memory (always) and, when storage is on,
/// a <c>logs</c> table in the same SQLite file, kept for <see cref="Retention"/>. Writing goes through a
/// channel so logging never blocks a request.
/// </summary>
public sealed class LogStore : IAsyncDisposable
{
    public static readonly TimeSpan Retention = TimeSpan.FromDays(30);
    private const int MemoryCapacity = 2_000;

    private readonly string? _connectionString;
    private readonly Channel<LogEntry> _queue = Channel.CreateBounded<LogEntry>(new BoundedChannelOptions(10_000) { FullMode = BoundedChannelFullMode.DropOldest });
    private readonly LinkedList<LogEntry> _memory = new();
    private readonly Lock _gate = new();
    private readonly Task _writer;
    private long _nextId;
    private volatile bool _dbReady;

    public LogStore(QuakeDatabase database)
    {
        _connectionString = database.ConnectionString;
        _writer = Task.Run(WriteLoopAsync);
    }

    public bool IsPersistent => _connectionString is not null && _dbReady;

    public void Add(DateTimeOffset at, LogLevel level, string category, string message, Exception? exception, string? path)
    {
        var entry = new LogEntry(Interlocked.Increment(ref _nextId), at, level, category, Truncate(message, 4_000), exception is null ? null : Truncate(exception.ToString(), 16_000), path);
        lock (_gate)
        {
            _memory.AddFirst(entry);
            if (_memory.Count > MemoryCapacity)
            {
                _memory.RemoveLast();
            }
        }

        _queue.Writer.TryWrite(entry);
    }

    public sealed record Page(IReadOnlyList<LogEntry> Items, int Total);

    public async Task<Page> QueryAsync(LogLevel minLevel, string? search, int page, int pageSize, CancellationToken ct = default)
    {
        page = Math.Max(1, page);
        if (IsPersistent)
        {
            try
            {
                return await QueryDbAsync(minLevel, search, page, pageSize, ct);
            }
            catch (SqliteException)
            {
                // Fall back to memory below.
            }
        }

        List<LogEntry> all;
        lock (_gate)
        {
            all = _memory.Where(e => e.Level >= minLevel && Matches(e, search)).ToList();
        }

        return new Page(all.Skip((page - 1) * pageSize).Take(pageSize).ToList(), all.Count);
    }

    public async Task<int> CountSinceAsync(LogLevel minLevel, DateTimeOffset since, CancellationToken ct = default)
    {
        if (IsPersistent)
        {
            try
            {
                await using var c = await OpenAsync(ct);
                await using var cmd = c.CreateCommand();
                cmd.CommandText = "SELECT COUNT(*) FROM logs WHERE level >= $level AND at >= $since";
                cmd.Parameters.AddWithValue("$level", (int)minLevel);
                cmd.Parameters.AddWithValue("$since", since.ToUnixTimeMilliseconds());
                return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct));
            }
            catch (SqliteException)
            {
            }
        }

        lock (_gate)
        {
            return _memory.Count(e => e.Level >= minLevel && e.At >= since);
        }
    }

    public async Task ClearAsync(LogLevel minLevel, LogLevel? maxLevel, CancellationToken ct = default)
    {
        lock (_gate)
        {
            var node = _memory.First;
            while (node is not null)
            {
                var next = node.Next;
                if (node.Value.Level >= minLevel && (maxLevel is null || node.Value.Level <= maxLevel))
                {
                    _memory.Remove(node);
                }

                node = next;
            }
        }

        if (IsPersistent)
        {
            await using var c = await OpenAsync(ct);
            await using var cmd = c.CreateCommand();
            cmd.CommandText = "DELETE FROM logs WHERE level >= $min AND level <= $max";
            cmd.Parameters.AddWithValue("$min", (int)minLevel);
            cmd.Parameters.AddWithValue("$max", (int)(maxLevel ?? LogLevel.Critical));
            await cmd.ExecuteNonQueryAsync(ct);
        }
    }

    private static bool Matches(LogEntry e, string? search) =>
        string.IsNullOrWhiteSpace(search)
        || e.Message.Contains(search, StringComparison.OrdinalIgnoreCase)
        || e.Category.Contains(search, StringComparison.OrdinalIgnoreCase)
        || (e.Exception?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false);

    private async Task<Page> QueryDbAsync(LogLevel minLevel, string? search, int page, int pageSize, CancellationToken ct)
    {
        await using var c = await OpenAsync(ct);
        var where = "level >= $level" + (string.IsNullOrWhiteSpace(search) ? "" : " AND (message LIKE $q OR category LIKE $q OR exception LIKE $q)");
        await using var count = c.CreateCommand();
        count.CommandText = $"SELECT COUNT(*) FROM logs WHERE {where}";
        await using var list = c.CreateCommand();
        list.CommandText = $"SELECT id, at, level, category, message, exception, path FROM logs WHERE {where} ORDER BY at DESC, id DESC LIMIT $take OFFSET $skip";
        foreach (var cmd in new[] { count, list })
        {
            cmd.Parameters.AddWithValue("$level", (int)minLevel);
            if (!string.IsNullOrWhiteSpace(search))
            {
                cmd.Parameters.AddWithValue("$q", "%" + search.Replace("%", "").Replace("_", "") + "%");
            }
        }

        list.Parameters.AddWithValue("$take", pageSize);
        list.Parameters.AddWithValue("$skip", (page - 1) * pageSize);
        var total = Convert.ToInt32(await count.ExecuteScalarAsync(ct));
        var items = new List<LogEntry>();
        await using var r = await list.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            items.Add(new LogEntry(r.GetInt64(0), DateTimeOffset.FromUnixTimeMilliseconds(r.GetInt64(1)), (LogLevel)r.GetInt32(2), r.GetString(3),
                r.GetString(4), r.IsDBNull(5) ? null : r.GetString(5), r.IsDBNull(6) ? null : r.GetString(6)));
        }

        return new Page(items, total);
    }

    private async Task WriteLoopAsync()
    {
        if (_connectionString is null)
        {
            // Memory only: drain so the channel never fills.
            await foreach (var _ in _queue.Reader.ReadAllAsync())
            {
            }

            return;
        }

        var lastCleanup = DateTimeOffset.MinValue;
        var batch = new List<LogEntry>();
        while (await _queue.Reader.WaitToReadAsync())
        {
            batch.Clear();
            while (batch.Count < 500 && _queue.Reader.TryRead(out var e))
            {
                batch.Add(e);
            }

            try
            {
                await using var c = await OpenAsync(default);
                if (!_dbReady)
                {
                    await using var init = c.CreateCommand();
                    init.CommandText = """
                        CREATE TABLE IF NOT EXISTS logs (
                            id INTEGER PRIMARY KEY AUTOINCREMENT, at INTEGER NOT NULL, level INTEGER NOT NULL,
                            category TEXT NOT NULL, message TEXT NOT NULL, exception TEXT NULL, path TEXT NULL);
                        CREATE INDEX IF NOT EXISTS ix_logs_at ON logs (at DESC);
                        CREATE INDEX IF NOT EXISTS ix_logs_level_at ON logs (level, at DESC);
                        """;
                    await init.ExecuteNonQueryAsync();
                    _dbReady = true;
                }

                await using var tx = (SqliteTransaction)await c.BeginTransactionAsync();
                await using var cmd = c.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = "INSERT INTO logs (at, level, category, message, exception, path) VALUES ($at, $level, $category, $message, $exception, $path)";
                var pAt = cmd.Parameters.Add("$at", SqliteType.Integer);
                var pLevel = cmd.Parameters.Add("$level", SqliteType.Integer);
                var pCategory = cmd.Parameters.Add("$category", SqliteType.Text);
                var pMessage = cmd.Parameters.Add("$message", SqliteType.Text);
                var pException = cmd.Parameters.Add("$exception", SqliteType.Text);
                var pPath = cmd.Parameters.Add("$path", SqliteType.Text);
                foreach (var e in batch)
                {
                    pAt.Value = e.At.ToUnixTimeMilliseconds();
                    pLevel.Value = (int)e.Level;
                    pCategory.Value = e.Category;
                    pMessage.Value = e.Message;
                    pException.Value = (object?)e.Exception ?? DBNull.Value;
                    pPath.Value = (object?)e.Path ?? DBNull.Value;
                    await cmd.ExecuteNonQueryAsync();
                }

                await tx.CommitAsync();

                if (DateTimeOffset.UtcNow - lastCleanup > TimeSpan.FromHours(1))
                {
                    lastCleanup = DateTimeOffset.UtcNow;
                    await using var cleanup = c.CreateCommand();
                    cleanup.CommandText = "DELETE FROM logs WHERE at < $cutoff";
                    cleanup.Parameters.AddWithValue("$cutoff", (DateTimeOffset.UtcNow - Retention).ToUnixTimeMilliseconds());
                    await cleanup.ExecuteNonQueryAsync();
                }
            }
            catch (Exception)
            {
                // Storage unavailable (permissions, disk); entries remain in memory. Never log from the logger.
                _dbReady = false;
                await Task.Delay(TimeSpan.FromSeconds(5));
            }
        }
    }

    private async Task<SqliteConnection> OpenAsync(CancellationToken ct)
    {
        var c = new SqliteConnection(_connectionString);
        await c.OpenAsync(ct);
        return c;
    }

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max] + "…";

    public async ValueTask DisposeAsync()
    {
        _queue.Writer.TryComplete();
        await Task.WhenAny(_writer, Task.Delay(TimeSpan.FromSeconds(3)));
    }
}

/// <summary>Feeds <see cref="LogStore"/> from the standard logging pipeline.</summary>
public sealed class LogStoreProvider(LogStore store, IHttpContextAccessor http) : ILoggerProvider
{
    public ILogger CreateLogger(string categoryName) => new StoreLogger(categoryName, store, http);

    public void Dispose()
    {
    }

    private sealed class StoreLogger(string category, LogStore store, IHttpContextAccessor http) : ILogger
    {
        // Our own code from Information; framework noise only from Warning.
        private readonly LogLevel _min = category.StartsWith("QuakeStream", StringComparison.Ordinal) ? LogLevel.Information : LogLevel.Warning;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= _min && logLevel != LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
            {
                return;
            }

            string? path = null;
            try
            {
                path = http.HttpContext?.Request.Path.Value;
            }
            catch (ObjectDisposedException)
            {
            }

            store.Add(DateTimeOffset.UtcNow, logLevel, category, formatter(state, exception), exception, path);
        }
    }
}
