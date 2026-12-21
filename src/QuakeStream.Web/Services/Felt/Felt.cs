using QuakeStream.Core;

namespace QuakeStream.Web.Services.Felt;

/// <summary>Plain-language answers to "how strong was it?" and the approximate Modified Mercalli intensity each stands for.</summary>
public static class FeltLevels
{
    public sealed record Level(string Key, int Mmi);

    /// <summary>Order is the order on the form, weakest first.</summary>
    public static readonly IReadOnlyList<Level> All =
    [
        new("hafif", 3),   // felt quite noticeably indoors, many don't recognise it as a quake
        new("orta", 5),    // felt by nearly everyone, objects and dishes move
        new("guclu", 6),   // felt by all, many frightened
        new("hasar", 7),   // damage to buildings
    ];

    public static Level? Find(string? key) => All.FirstOrDefault(l => l.Key == key);

    /// <summary>Roman numeral used on the map legend and in the API docs.</summary>
    public static string Roman(int mmi) => mmi switch
    {
        <= 1 => "I", 2 => "II", 3 => "III", 4 => "IV", 5 => "V", 6 => "VI", 7 => "VII", 8 => "VIII", 9 => "IX", 10 => "X", 11 => "XI", _ => "XII",
    };
}

/// <summary>
/// The only location kept for a report: a 0.1° grid cell (about 11 km north-south), stored as whole
/// tenths of a degree so the exact position can't be written even by mistake.
/// </summary>
public readonly record struct FeltCell(int LatTenths, int LonTenths)
{
    public const double Size = 0.1;

    public double Lat => LatTenths / 10.0;
    public double Lon => LonTenths / 10.0;

    public static FeltCell From(double lat, double lon) =>
        new((int)Math.Round(lat * 10, MidpointRounding.AwayFromZero), (int)Math.Round(lon * 10, MidpointRounding.AwayFromZero));

    public static bool IsValid(double lat, double lon) =>
        double.IsFinite(lat) && double.IsFinite(lon) && lat is >= -90 and <= 90 && lon is >= -180 and <= 180;

    public double DistanceKm(Earthquake q) => Core.Querying.Geo.DistanceKm(q.Latitude, q.Longitude, Lat, Lon);
}

/// <summary>Rules shared by the form, the endpoints and the admin page.</summary>
public static class FeltRules
{
    /// <summary>Reports are taken for events of the last week only.</summary>
    public static readonly TimeSpan AcceptFor = TimeSpan.FromDays(7);

    /// <summary>Reports are deleted after this long.</summary>
    public static readonly TimeSpan KeepFor = TimeSpan.FromDays(90);

    /// <summary>A cell is shown only with at least this many reports, so no single report can be singled out.</summary>
    public const int MinReportsPerCell = 3;

    /// <summary>Farther than this from the epicentre is almost certainly a mistake (wrong event or wrong place).</summary>
    public const double MaxDistanceKm = 1500;

    public static bool IsOpen(Earthquake q, DateTimeOffset now) => now - q.OccurredAt <= AcceptFor && q.OccurredAt <= now.AddHours(1);
}

/// <summary>One shown cell: reports in it and their median intensity.</summary>
public sealed record FeltCellSummary(double Lat, double Lon, int Count, double Mmi, double DistanceKm);

/// <summary>What the page and the API show for an event: totals and the cells above the threshold.</summary>
public sealed record FeltSummary(int Total, IReadOnlyList<FeltCellSummary> Cells, double? FarthestKm)
{
    public static readonly FeltSummary Empty = new(0, [], null);

    public static FeltSummary Build(Earthquake q, IEnumerable<(FeltCell Cell, int Mmi)> reports, int threshold = FeltRules.MinReportsPerCell)
    {
        var list = reports.ToList();
        var cells = list
            .GroupBy(r => r.Cell)
            .Where(g => g.Count() >= threshold)
            .Select(g => new FeltCellSummary(g.Key.Lat, g.Key.Lon, g.Count(), Median(g.Select(r => r.Mmi)), Math.Round(g.Key.DistanceKm(q), 0)))
            .OrderBy(c => c.DistanceKm)
            .ToList();
        return new FeltSummary(list.Count, cells, cells.Count > 0 ? cells.Max(c => c.DistanceKm) : null);
    }

    public static double Median(IEnumerable<int> values)
    {
        var v = values.Order().ToArray();
        if (v.Length == 0)
        {
            return 0;
        }

        return v.Length % 2 == 1 ? v[v.Length / 2] : (v[v.Length / 2 - 1] + v[v.Length / 2]) / 2.0;
    }
}
