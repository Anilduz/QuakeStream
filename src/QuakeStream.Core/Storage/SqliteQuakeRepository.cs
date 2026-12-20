using System.Globalization;
using System.Text;
using Microsoft.Data.Sqlite;
using QuakeStream.Core.Querying;

namespace QuakeStream.Core.Storage;

/// <summary>
/// SQLite history. A single file needs no database server, password or connection string,
/// which suits shared Windows hosting; the app pool only needs write access to App_Data.
/// </summary>
public sealed class SqliteQuakeRepository(string databasePath) : IQuakeRepository
{
    private readonly string _connectionString = new SqliteConnectionStringBuilder
    {
        DataSource = databasePath,
        Mode = SqliteOpenMode.ReadWriteCreate,
        DefaultTimeout = 15,
    }.ToString();

    public bool IsEnabled => true;

    public string DatabasePath => databasePath;

    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(databasePath));
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS quakes (
                id             TEXT PRIMARY KEY,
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
                province_key   TEXT NOT NULL DEFAULT '',
                updated_at     INTEGER NOT NULL,
                country        TEXT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_quakes_occurred_at ON quakes (occurred_at DESC);
            CREATE INDEX IF NOT EXISTS ix_quakes_province_key ON quakes (province_key, occurred_at DESC);
            """;
        await command.ExecuteNonQueryAsync(cancellationToken);

        // Schema upgrades for files created by earlier versions.
        command.CommandText = "SELECT COUNT(*) FROM pragma_table_info('quakes') WHERE name = 'country'";
        if (Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture) == 0)
        {
            command.CommandText = "ALTER TABLE quakes ADD COLUMN country TEXT NULL";
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        command.CommandText = "CREATE INDEX IF NOT EXISTS ix_quakes_country ON quakes (country, occurred_at DESC)";
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task UpsertAsync(IReadOnlyCollection<Earthquake> quakes, CancellationToken cancellationToken)
    {
        if (quakes.Count == 0)
        {
            return;
        }

        await using var connection = await OpenAsync(cancellationToken);
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO quakes (id, provider, occurred_at, magnitude, magnitude_type, depth_km, latitude, longitude,
                                location, province, district, province_key, updated_at, country)
            VALUES ($id, $provider, $occurred_at, $magnitude, $magnitude_type, $depth_km, $latitude, $longitude,
                    $location, $province, $district, $province_key, $updated_at, $country)
            ON CONFLICT(id) DO UPDATE SET
                provider = excluded.provider, occurred_at = excluded.occurred_at, magnitude = excluded.magnitude,
                magnitude_type = excluded.magnitude_type, depth_km = excluded.depth_km, latitude = excluded.latitude,
                longitude = excluded.longitude, location = excluded.location, province = excluded.province,
                district = excluded.district, province_key = excluded.province_key, updated_at = excluded.updated_at,
                country = excluded.country;
            """;
        var p = new Dictionary<string, SqliteParameter>();
        foreach (var name in new[] { "id", "provider", "occurred_at", "magnitude", "magnitude_type", "depth_km", "latitude", "longitude", "location", "province", "district", "province_key", "updated_at", "country" })
        {
            p[name] = command.Parameters.Add(new SqliteParameter("$" + name, null));
        }

        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        foreach (var q in quakes)
        {
            p["id"].Value = q.Id;
            p["provider"].Value = q.Provider;
            p["occurred_at"].Value = q.OccurredAt.ToUnixTimeMilliseconds();
            p["magnitude"].Value = q.Magnitude;
            p["magnitude_type"].Value = q.MagnitudeType;
            p["depth_km"].Value = q.DepthKm;
            p["latitude"].Value = q.Latitude;
            p["longitude"].Value = q.Longitude;
            p["location"].Value = q.Location;
            p["province"].Value = (object?)q.Province ?? DBNull.Value;
            p["district"].Value = (object?)q.District ?? DBNull.Value;
            p["province_key"].Value = QuakeText.Fold(QuakeText.ProvinceOf(q));
            p["updated_at"].Value = now;
            p["country"].Value = (object?)q.Country ?? DBNull.Value;
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<Earthquake?> FindAsync(string id, CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {Columns} FROM quakes WHERE id = $id";
        command.Parameters.AddWithValue("$id", id);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? Read(reader) : null;
    }

    public async Task<IReadOnlyList<Earthquake>> QueryAsync(QuakeQuery query, CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        var where = new StringBuilder("magnitude >= $min_mag");
        command.Parameters.AddWithValue("$min_mag", query.MinMagnitude);
        if (query.MaxMagnitude is { } maxMag) { where.Append(" AND magnitude <= $max_mag"); command.Parameters.AddWithValue("$max_mag", maxMag); }
        if (query.From is { } from) { where.Append(" AND occurred_at >= $from"); command.Parameters.AddWithValue("$from", from.ToUnixTimeMilliseconds()); }
        if (query.To is { } to) { where.Append(" AND occurred_at <= $to"); command.Parameters.AddWithValue("$to", to.ToUnixTimeMilliseconds()); }
        if (query.MinDepthKm is { } minDepth) { where.Append(" AND depth_km >= $min_depth"); command.Parameters.AddWithValue("$min_depth", minDepth); }
        if (query.MaxDepthKm is { } maxDepth) { where.Append(" AND depth_km < $max_depth"); command.Parameters.AddWithValue("$max_depth", maxDepth); }
        if (!string.IsNullOrWhiteSpace(query.Country)) { where.Append(" AND country = $country"); command.Parameters.AddWithValue("$country", query.Country.ToUpperInvariant()); }
        if (!string.IsNullOrWhiteSpace(query.Province)) { where.Append(" AND province_key = $province"); command.Parameters.AddWithValue("$province", QuakeText.Fold(query.Province)); }

        command.CommandText = $"SELECT {Columns} FROM quakes WHERE {where} ORDER BY occurred_at DESC LIMIT $limit";
        command.Parameters.AddWithValue("$limit", Math.Clamp(query.Limit, 1, QuakeQuery.MaxLimit));

        var result = new List<Earthquake>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            result.Add(Read(reader));
        }

        return result;
    }

    public async Task PingAsync(CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM quakes";
        await command.ExecuteScalarAsync(cancellationToken);
    }

    private const string Columns =
        "id, provider, occurred_at, magnitude, magnitude_type, depth_km, latitude, longitude, location, province, district, country";

    private static Earthquake Read(SqliteDataReader r) => new(
        Id: r.GetString(0),
        Provider: r.GetString(1),
        OccurredAt: DateTimeOffset.FromUnixTimeMilliseconds(r.GetInt64(2)),
        Magnitude: r.GetDouble(3),
        MagnitudeType: r.GetString(4),
        DepthKm: r.GetDouble(5),
        Latitude: r.GetDouble(6),
        Longitude: r.GetDouble(7),
        Location: r.GetString(8),
        Province: r.IsDBNull(9) ? null : r.GetString(9),
        District: r.IsDBNull(10) ? null : r.GetString(10),
        Country: r.IsDBNull(11) ? null : r.GetString(11));

    private async Task<SqliteConnection> OpenAsync(CancellationToken cancellationToken)
    {
        var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        return connection;
    }

    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"SQLite ({databasePath})");
}
