using System.Globalization;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Options;
using QuakeStream.Core;
using QuakeStream.Core.Querying;
using QuakeStream.Core.Storage;

namespace QuakeStream.Web.Services.Archive;

/// <summary>
/// Significant earthquakes kept forever, each under a stable, readable address. Lives in its own tables of
/// the shared SQLite file (<c>quake_archive</c>, plus every agency id and every former slug of an entry),
/// so whatever happens to the rolling <c>quakes</c> history, the archived pages stay.
/// The same event reported by AFAD, Kandilli and USGS is one entry; the preferred agency's figures are shown.
/// </summary>
public sealed partial class QuakeArchive(QuakeDatabase database, IOptions<ArchiveOptions> options, TimeProvider time, ILogger<QuakeArchive> logger)
{
    private readonly SemaphoreSlim _write = new(1, 1);
    private volatile bool _ready;

    public ArchiveOptions Options => options.Value;

    public bool IsAvailable => database.ConnectionString is not null;

    /// <summary>
    /// Archives <paramref name="q"/> if it qualifies (or updates its entry when it is already archived).
    /// Returns what changed, or null when nothing did.
    /// </summary>
    public async Task<ArchiveChange?> ArchiveAsync(Earthquake q, CancellationToken ct = default)
    {
        if (!IsAvailable)
        {
            return null;
        }

        await _write.WaitAsync(ct);
        try
        {
            await using var c = await OpenAsync(ct);
            await using var tx = (SqliteTransaction)await c.BeginTransactionAsync(ct);
            var change = await ArchiveCoreAsync(c, tx, q, ct);
            await tx.CommitAsync(ct);
            return change;
        }
        finally
        {
            _write.Release();
        }
    }

    private async Task<ArchiveChange?> ArchiveCoreAsync(SqliteConnection c, SqliteTransaction tx, Earthquake q, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var entry = await FindByQuakeIdAsync(c, tx, q.Id, ct);
        if (entry is null)
        {
            if (!Options.Qualifies(q))
            {
                return null;
            }

            // Another agency's report of an event already archived: remember this id too, so its old address redirects.
            entry = await FindSameEventAsync(c, tx, q, ct);
            if (entry is null)
            {
                var slug = await UniqueSlugAsync(c, tx, ArchiveSlug.For(q), null, ct);
                var id = await InsertAsync(c, tx, slug, q, now, ct);
                await MapIdAsync(c, tx, q.Id, id, ct);
                await MapSlugAsync(c, tx, slug, id, ct);
                return new ArchiveChange(new ArchivedQuake(id, slug, q, now, now), Created: true, MagnitudeChanged: false, PreviousSlug: null);
            }

            await MapIdAsync(c, tx, q.Id, entry.Id, ct);
        }

        var current = entry.Quake;
        var inRegion = Options.InRegion(current);
        var takeOver = q.Id == current.Id
            || ArchiveSlug.Rank(q.Provider, inRegion) > ArchiveSlug.Rank(current.Provider, inRegion);
        if (!takeOver || q == current)
        {
            return null;
        }

        // A revision (or a preferred agency's report): new figures; a new slug only if the old one no longer fits.
        var wanted = ArchiveSlug.For(q);
        var newSlug = ArchiveSlug.IsVariantOf(entry.Slug, wanted) ? entry.Slug : await UniqueSlugAsync(c, tx, wanted, entry.Id, ct);
        await UpdateAsync(c, tx, entry.Id, newSlug, q, now, ct);
        await MapSlugAsync(c, tx, newSlug, entry.Id, ct);
        var magnitudeChanged = Math.Abs(q.Magnitude - current.Magnitude) >= 0.05;
        return new ArchiveChange(entry with { Slug = newSlug, Quake = q, UpdatedAt = now }, Created: false, magnitudeChanged,
            newSlug == entry.Slug ? null : entry.Slug);
    }

    /// <summary>The entry an agency id belongs to (any agency that reported the event).</summary>
    public async Task<ArchivedQuake?> FindByQuakeIdAsync(string quakeId, CancellationToken ct = default) =>
        await ReadAsync((c, t) => FindByQuakeIdAsync(c, t, quakeId, ct), ct);

    /// <summary>The entry a slug belongs to; the entry's <see cref="ArchivedQuake.Slug"/> differs when this is a former slug.</summary>
    public async Task<ArchivedQuake?> FindBySlugAsync(string slug, CancellationToken ct = default)
    {
        if (!ArchiveSlug.LooksValid(slug))
        {
            return null;
        }

        return await ReadAsync(async (c, t) => await QueryOneAsync(c, t,
            $"SELECT {Columns} FROM quake_archive a JOIN quake_archive_slugs s ON s.archive_id = a.id WHERE s.slug = $v", slug, ct), ct);
    }

    /// <summary>Every agency id that points at an entry, for the pages sitemap to skip their old addresses.</summary>
    public async Task<HashSet<string>> AllQuakeIdsAsync(CancellationToken ct = default) =>
        await ReadAsync(async (c, _) =>
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            await using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT quake_id FROM quake_archive_ids";
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
            {
                ids.Add(r.GetString(0));
            }

            return ids;
        }, ct) ?? [];

    /// <summary>Entries per year and month (Türkiye time), newest first.</summary>
    public async Task<IReadOnlyList<(int Year, int Month, int Count, DateTimeOffset LastModified)>> MonthsAsync(CancellationToken ct = default) =>
        await ReadAsync<IReadOnlyList<(int, int, int, DateTimeOffset)>>(async (c, _) =>
        {
            var list = new List<(int, int, int, DateTimeOffset)>();
            await using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT year, month, COUNT(*), MAX(updated_at) FROM quake_archive GROUP BY year, month ORDER BY year DESC, month DESC";
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
            {
                list.Add((r.GetInt32(0), r.GetInt32(1), r.GetInt32(2), DateTimeOffset.FromUnixTimeMilliseconds(r.GetInt64(3))));
            }

            return list;
        }, ct) ?? [];

    /// <summary>A page of entries, newest first, optionally limited to a year, a month or a province.</summary>
    public async Task<(IReadOnlyList<ArchivedQuake> Items, int Total)> ListAsync(
        int? year = null, int? month = null, string? province = null, double minMagnitude = 0, int page = 1, int pageSize = 50, CancellationToken ct = default)
    {
        var result = await ReadAsync<(IReadOnlyList<ArchivedQuake>?, int)>(async (c, _) =>
        {
            await using var cmd = c.CreateCommand();
            var where = "magnitude >= $min";
            cmd.Parameters.AddWithValue("$min", minMagnitude);
            if (year is { } y) { where += " AND year = $year"; cmd.Parameters.AddWithValue("$year", y); }
            if (month is { } m) { where += " AND month = $month"; cmd.Parameters.AddWithValue("$month", m); }
            if (province is not null) { where += " AND province_key = $prov"; cmd.Parameters.AddWithValue("$prov", QuakeText.Fold(province)); }

            cmd.CommandText = $"SELECT COUNT(*) FROM quake_archive WHERE {where}";
            var total = Convert.ToInt32(await cmd.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture);
            cmd.CommandText = $"SELECT {Columns} FROM quake_archive a WHERE {where} ORDER BY occurred_at DESC LIMIT $take OFFSET $skip";
            cmd.Parameters.AddWithValue("$take", Math.Clamp(pageSize, 1, 50_000));
            cmd.Parameters.AddWithValue("$skip", Math.Max(0, page - 1) * Math.Clamp(pageSize, 1, 50_000));
            var items = new List<ArchivedQuake>();
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
            {
                items.Add(Read(r));
            }

            return (items, total);
        }, ct);
        return (result.Item1 ?? [], result.Item2);
    }

    /// <summary>Strongest entries of a province, for its page.</summary>
    public async Task<IReadOnlyList<ArchivedQuake>> StrongestInProvinceAsync(string province, int limit, CancellationToken ct = default) =>
        await ReadAsync<IReadOnlyList<ArchivedQuake>>(async (c, _) =>
        {
            await using var cmd = c.CreateCommand();
            cmd.CommandText = $"SELECT {Columns} FROM quake_archive a WHERE province_key = $prov ORDER BY magnitude DESC, occurred_at DESC LIMIT $limit";
            cmd.Parameters.AddWithValue("$prov", QuakeText.Fold(province));
            cmd.Parameters.AddWithValue("$limit", limit);
            var items = new List<ArchivedQuake>();
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
            {
                items.Add(Read(r));
            }

            return items;
        }, ct) ?? [];

    /// <summary>Other entries within <paramref name="km"/> of <paramref name="q"/>, strongest first.</summary>
    public async Task<IReadOnlyList<(ArchivedQuake Entry, double Km)>> NearbyAsync(Earthquake q, double km, int limit, CancellationToken ct = default) =>
        await ReadAsync<IReadOnlyList<(ArchivedQuake, double)>>(async (c, _) =>
        {
            var dLat = km / 111.0;
            var dLon = km / (111.0 * Math.Max(0.2, Math.Cos(q.Latitude * Math.PI / 180)));
            await using var cmd = c.CreateCommand();
            cmd.CommandText = $"SELECT {Columns} FROM quake_archive a WHERE latitude BETWEEN $lat0 AND $lat1 AND longitude BETWEEN $lon0 AND $lon1 ORDER BY magnitude DESC LIMIT 500";
            cmd.Parameters.AddWithValue("$lat0", q.Latitude - dLat);
            cmd.Parameters.AddWithValue("$lat1", q.Latitude + dLat);
            cmd.Parameters.AddWithValue("$lon0", q.Longitude - dLon);
            cmd.Parameters.AddWithValue("$lon1", q.Longitude + dLon);
            var items = new List<(ArchivedQuake, double)>();
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
            {
                var e = Read(r);
                var d = Geo.DistanceKm(q, e.Quake);
                if (e.Quake.Id != q.Id && d <= km)
                {
                    items.Add((e, d));
                }
            }

            return items.Take(limit).ToList();
        }, ct) ?? [];

    // ---- SQL helpers --------------------------------------------------------------------------------------

    private const string Columns =
        "a.id, a.slug, a.quake_id, a.provider, a.occurred_at, a.magnitude, a.magnitude_type, a.depth_km, a.latitude, a.longitude, " +
        "a.location, a.province, a.district, a.country, a.created_at, a.updated_at";

    private static ArchivedQuake Read(SqliteDataReader r) => new(
        r.GetInt64(0),
        r.GetString(1),
        new Earthquake(
            Id: r.GetString(2),
            Provider: r.GetString(3),
            OccurredAt: DateTimeOffset.FromUnixTimeMilliseconds(r.GetInt64(4)),
            Magnitude: r.GetDouble(5),
            MagnitudeType: r.GetString(6),
            DepthKm: r.GetDouble(7),
            Latitude: r.GetDouble(8),
            Longitude: r.GetDouble(9),
            Location: r.GetString(10),
            Province: r.IsDBNull(11) ? null : r.GetString(11),
            District: r.IsDBNull(12) ? null : r.GetString(12),
            Country: r.IsDBNull(13) ? null : r.GetString(13)),
        DateTimeOffset.FromUnixTimeMilliseconds(r.GetInt64(14)),
        DateTimeOffset.FromUnixTimeMilliseconds(r.GetInt64(15)));

    private static async Task<ArchivedQuake?> QueryOneAsync(SqliteConnection c, SqliteTransaction? tx, string sql, object value, CancellationToken ct)
    {
        await using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        cmd.Parameters.AddWithValue("$v", value);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? Read(r) : null;
    }

    private static Task<ArchivedQuake?> FindByQuakeIdAsync(SqliteConnection c, SqliteTransaction? tx, string quakeId, CancellationToken ct) =>
        QueryOneAsync(c, tx, $"SELECT {Columns} FROM quake_archive a JOIN quake_archive_ids i ON i.archive_id = a.id WHERE i.quake_id = $v", quakeId, ct);

    /// <summary>Same rule as the live store's duplicate check, a little wider: agencies' first reports differ.</summary>
    private static async Task<ArchivedQuake?> FindSameEventAsync(SqliteConnection c, SqliteTransaction tx, Earthquake q, CancellationToken ct)
    {
        await using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = $"SELECT {Columns} FROM quake_archive a WHERE occurred_at BETWEEN $from AND $to";
        cmd.Parameters.AddWithValue("$from", q.OccurredAt.AddSeconds(-120).ToUnixTimeMilliseconds());
        cmd.Parameters.AddWithValue("$to", q.OccurredAt.AddSeconds(120).ToUnixTimeMilliseconds());
        var candidates = new List<ArchivedQuake>();
        await using (var r = await cmd.ExecuteReaderAsync(ct))
        {
            while (await r.ReadAsync(ct))
            {
                candidates.Add(Read(r));
            }
        }

        return candidates
            .Where(a => a.Quake.Provider != q.Provider && Math.Abs(a.Quake.Magnitude - q.Magnitude) <= 1.0 && Geo.DistanceKm(a.Quake, q) <= 100)
            .OrderBy(a => Math.Abs((a.Quake.OccurredAt - q.OccurredAt).TotalSeconds) + Geo.DistanceKm(a.Quake, q))
            .FirstOrDefault();
    }

    /// <summary><paramref name="wanted"/>, or "-2", "-3"… when another entry already uses it.</summary>
    private static async Task<string> UniqueSlugAsync(SqliteConnection c, SqliteTransaction tx, string wanted, long? owner, CancellationToken ct)
    {
        await using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT archive_id FROM quake_archive_slugs WHERE slug = $slug";
        var p = cmd.Parameters.Add(new SqliteParameter("$slug", wanted));
        for (var n = 1; ; n++)
        {
            var candidate = n == 1 ? wanted : string.Create(CultureInfo.InvariantCulture, $"{wanted}-{n}");
            p.Value = candidate;
            var existing = await cmd.ExecuteScalarAsync(ct);
            if (existing is null || owner is { } o && Convert.ToInt64(existing, CultureInfo.InvariantCulture) == o)
            {
                return candidate;
            }
        }
    }

    private static void Bind(SqliteCommand cmd, string slug, Earthquake q, DateTimeOffset now)
    {
        var local = QuakeText.ToTurkeyTime(q.OccurredAt);
        cmd.Parameters.AddWithValue("$slug", slug);
        cmd.Parameters.AddWithValue("$quake_id", q.Id);
        cmd.Parameters.AddWithValue("$provider", q.Provider);
        cmd.Parameters.AddWithValue("$occurred_at", q.OccurredAt.ToUnixTimeMilliseconds());
        cmd.Parameters.AddWithValue("$magnitude", q.Magnitude);
        cmd.Parameters.AddWithValue("$magnitude_type", q.MagnitudeType);
        cmd.Parameters.AddWithValue("$depth_km", q.DepthKm);
        cmd.Parameters.AddWithValue("$latitude", q.Latitude);
        cmd.Parameters.AddWithValue("$longitude", q.Longitude);
        cmd.Parameters.AddWithValue("$location", q.Location);
        cmd.Parameters.AddWithValue("$province", (object?)q.Province ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$district", (object?)q.District ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$country", (object?)q.Country ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$province_key", QuakeText.Fold(ArchiveSlug.ProvinceName(q)));
        cmd.Parameters.AddWithValue("$year", local.Year);
        cmd.Parameters.AddWithValue("$month", local.Month);
        cmd.Parameters.AddWithValue("$now", now.ToUnixTimeMilliseconds());
    }

    private static async Task<long> InsertAsync(SqliteConnection c, SqliteTransaction tx, string slug, Earthquake q, DateTimeOffset now, CancellationToken ct)
    {
        await using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO quake_archive (slug, quake_id, provider, occurred_at, magnitude, magnitude_type, depth_km, latitude, longitude,
                                       location, province, district, country, province_key, year, month, created_at, updated_at)
            VALUES ($slug, $quake_id, $provider, $occurred_at, $magnitude, $magnitude_type, $depth_km, $latitude, $longitude,
                    $location, $province, $district, $country, $province_key, $year, $month, $now, $now);
            SELECT last_insert_rowid();
            """;
        Bind(cmd, slug, q, now);
        return Convert.ToInt64(await cmd.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture);
    }

    private static async Task UpdateAsync(SqliteConnection c, SqliteTransaction tx, long id, string slug, Earthquake q, DateTimeOffset now, CancellationToken ct)
    {
        await using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            UPDATE quake_archive SET slug = $slug, quake_id = $quake_id, provider = $provider, occurred_at = $occurred_at,
                magnitude = $magnitude, magnitude_type = $magnitude_type, depth_km = $depth_km, latitude = $latitude,
                longitude = $longitude, location = $location, province = $province, district = $district, country = $country,
                province_key = $province_key, year = $year, month = $month, updated_at = $now
            WHERE id = $id
            """;
        Bind(cmd, slug, q, now);
        cmd.Parameters.AddWithValue("$id", id);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static async Task MapIdAsync(SqliteConnection c, SqliteTransaction tx, string quakeId, long id, CancellationToken ct)
    {
        await using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "INSERT OR IGNORE INTO quake_archive_ids (quake_id, archive_id) VALUES ($q, $id)";
        cmd.Parameters.AddWithValue("$q", quakeId);
        cmd.Parameters.AddWithValue("$id", id);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static async Task MapSlugAsync(SqliteConnection c, SqliteTransaction tx, string slug, long id, CancellationToken ct)
    {
        await using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "INSERT OR IGNORE INTO quake_archive_slugs (slug, archive_id) VALUES ($s, $id)";
        cmd.Parameters.AddWithValue("$s", slug);
        cmd.Parameters.AddWithValue("$id", id);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    /// <summary>Reads never fail a page: an unreadable archive answers "nothing archived".</summary>
    private async Task<T?> ReadAsync<T>(Func<SqliteConnection, SqliteTransaction?, Task<T>> read, CancellationToken ct)
    {
        if (!IsAvailable || database.Path is { } path && !File.Exists(path))
        {
            return default;
        }

        try
        {
            await using var c = await OpenAsync(ct);
            return await read(c, null);
        }
        catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
        {
            LogReadFailed(ex);
            return default;
        }
    }

    private async Task<SqliteConnection> OpenAsync(CancellationToken ct)
    {
        if (database.Path is { } path && Path.GetDirectoryName(Path.GetFullPath(path)) is { Length: > 0 } dir)
        {
            Directory.CreateDirectory(dir);
        }

        var c = new SqliteConnection(database.ConnectionString);
        await c.OpenAsync(ct);
        if (!_ready)
        {
            await using var cmd = c.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE IF NOT EXISTS quake_archive (
                    id             INTEGER PRIMARY KEY AUTOINCREMENT,
                    slug           TEXT NOT NULL UNIQUE,
                    quake_id       TEXT NOT NULL,
                    provider       TEXT NOT NULL,
                    occurred_at    INTEGER NOT NULL,
                    magnitude      REAL NOT NULL,
                    magnitude_type TEXT NOT NULL,
                    depth_km       REAL NOT NULL,
                    latitude       REAL NOT NULL,
                    longitude      REAL NOT NULL,
                    location       TEXT NOT NULL,
                    province       TEXT NULL,
                    district       TEXT NULL,
                    country        TEXT NULL,
                    province_key   TEXT NOT NULL DEFAULT '',
                    year           INTEGER NOT NULL,
                    month          INTEGER NOT NULL,
                    created_at     INTEGER NOT NULL,
                    updated_at     INTEGER NOT NULL
                );
                CREATE INDEX IF NOT EXISTS ix_quake_archive_occurred_at ON quake_archive (occurred_at DESC);
                CREATE INDEX IF NOT EXISTS ix_quake_archive_month ON quake_archive (year, month, occurred_at DESC);
                CREATE INDEX IF NOT EXISTS ix_quake_archive_province ON quake_archive (province_key, magnitude DESC);
                CREATE TABLE IF NOT EXISTS quake_archive_ids (quake_id TEXT PRIMARY KEY, archive_id INTEGER NOT NULL);
                CREATE TABLE IF NOT EXISTS quake_archive_slugs (slug TEXT PRIMARY KEY, archive_id INTEGER NOT NULL);
                """;
            await cmd.ExecuteNonQueryAsync(ct);
            _ready = true;
        }

        return c;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Earthquake archive could not be read")]
    private partial void LogReadFailed(Exception ex);
}
