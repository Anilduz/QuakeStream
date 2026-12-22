using System.Globalization;
using System.Text;
using System.Data.Common;
using QuakeStream.Core.Querying;

namespace QuakeStream.Core.Storage;

/// <summary>
/// Quake history in the app database: SQL Server on the live site, a SQLite file in development and tests.
/// </summary>
public sealed class SqlQuakeRepository(QuakeDatabase database) : IQuakeRepository
{
    public bool IsEnabled => true;

    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = database.CreateTable("quakes", """
                id             {key} PRIMARY KEY,
                provider       {key} NOT NULL,
                occurred_at    {int} NOT NULL,
                magnitude      {real} NOT NULL,
                magnitude_type {key} NOT NULL,
                depth_km       {real} NOT NULL,
                latitude       {real} NOT NULL,
                longitude      {real} NOT NULL,
                location       {text} NOT NULL,
                province       {key} NULL,
                district       {key} NULL,
                province_key   {key} NOT NULL DEFAULT '',
                updated_at     {int} NOT NULL,
                country        {key} NULL
            """)
            + database.CreateIndex("ix_quakes_occurred_at", "quakes", "occurred_at DESC")
            + database.CreateIndex("ix_quakes_province_key", "quakes", "province_key, occurred_at DESC");
        await command.ExecuteNonQueryAsync(cancellationToken);

        // Schema upgrades for files created by earlier versions.
        await database.AddColumnIfMissingAsync(connection, "quakes", "country", "{key} NULL", cancellationToken);
        command.CommandText = database.CreateIndex("ix_quakes_country", "quakes", "country, occurred_at DESC");
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task UpsertAsync(IReadOnlyCollection<Earthquake> quakes, CancellationToken cancellationToken)
    {
        if (quakes.Count == 0)
        {
            return;
        }

        await using var connection = await database.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        string[] names = ["id", "provider", "occurred_at", "magnitude", "magnitude_type", "depth_km", "latitude", "longitude", "location", "province", "district", "province_key", "updated_at", "country"];
        command.CommandText = database.Upsert("quakes", ["id"], names[1..]);
        var p = names.ToDictionary(n => n, n => command.Param(n));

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
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {Columns} FROM quakes WHERE id = @id";
        command.Param("id", id);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? Read(reader) : null;
    }

    public async Task<IReadOnlyList<Earthquake>> QueryAsync(QuakeQuery query, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        var where = new StringBuilder("magnitude >= @min_mag");
        command.Param("min_mag", query.MinMagnitude);
        if (query.MaxMagnitude is { } maxMag) { where.Append(" AND magnitude <= @max_mag"); command.Param("max_mag", maxMag); }
        if (query.From is { } from) { where.Append(" AND occurred_at >= @from"); command.Param("from", from.ToUnixTimeMilliseconds()); }
        if (query.To is { } to) { where.Append(" AND occurred_at <= @to"); command.Param("to", to.ToUnixTimeMilliseconds()); }
        if (query.MinDepthKm is { } minDepth) { where.Append(" AND depth_km >= @min_depth"); command.Param("min_depth", minDepth); }
        if (query.MaxDepthKm is { } maxDepth) { where.Append(" AND depth_km < @max_depth"); command.Param("max_depth", maxDepth); }
        if (!string.IsNullOrWhiteSpace(query.Country)) { where.Append(" AND country = @country"); command.Param("country", query.Country.ToUpperInvariant()); }
        if (!string.IsNullOrWhiteSpace(query.Province)) { where.Append(" AND province_key = @province"); command.Param("province", QuakeText.Fold(query.Province)); }

        command.CommandText = $"SELECT {Columns} FROM quakes WHERE {where} ORDER BY occurred_at DESC{database.Page("limit")}";
        command.Param("limit", Math.Clamp(query.Limit, 1, QuakeQuery.MaxLimit));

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
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = database.IsSqlServer ? "SELECT TOP (1) 1 FROM quakes" : "SELECT 1 FROM quakes LIMIT 1";
        await command.ExecuteScalarAsync(cancellationToken);
    }

    private const string Columns =
        "id, provider, occurred_at, magnitude, magnitude_type, depth_km, latitude, longitude, location, province, district, country";

    private static Earthquake Read(DbDataReader r) => new(
        Id: r.GetString(0),
        Provider: r.GetString(1),
        OccurredAt: DateTimeOffset.FromUnixTimeMilliseconds(r.Long(2)),
        Magnitude: r.Double(3),
        MagnitudeType: r.GetString(4),
        DepthKm: r.Double(5),
        Latitude: r.Double(6),
        Longitude: r.Double(7),
        Location: r.GetString(8),
        Province: r.IsDBNull(9) ? null : r.GetString(9),
        District: r.IsDBNull(10) ? null : r.GetString(10),
        Country: r.IsDBNull(11) ? null : r.GetString(11));

    public override string ToString() => database.IsSqlServer ? "SQL Server" : string.Create(CultureInfo.InvariantCulture, $"SQLite ({database.Path})");
}
