using System.Text.Json;
using Microsoft.Extensions.FileProviders;
using QuakeStream.Core;

namespace QuakeStream.Web.Services.History;

/// <summary>
/// Fault traces for the fault pages: the GEM GAF-DB lines in <c>wwwroot/data/faults-tr.geojson</c>,
/// picked per fault system by a hand-drawn area, and plain geometry (point in polygon, point to polyline).
/// </summary>
public static class FaultGeometry
{
    /// <summary>A trace as (longitude, latitude) points, as in GeoJSON.</summary>
    public sealed record Trace(IReadOnlyList<(double Lon, double Lat)> Points, string? SlipType);

    private static readonly Lock Gate = new();
    private static IReadOnlyList<Trace>? _all;
    private static readonly Dictionary<string, IReadOnlyList<Trace>> BySystem = new(StringComparer.Ordinal);

    /// <summary>All traces in the data file; empty when the file is missing or unreadable.</summary>
    public static IReadOnlyList<Trace> All(IFileProvider webRoot)
    {
        lock (Gate)
        {
            return _all ??= Load(webRoot);
        }
    }

    /// <summary>Traces of one fault system: those with at least half of their points inside its area.</summary>
    public static IReadOnlyList<Trace> For(FaultSystems.FaultSystem system, IFileProvider webRoot)
    {
        var all = All(webRoot);
        lock (Gate)
        {
            if (!BySystem.TryGetValue(system.Slug, out var traces))
            {
                traces = Select(all, system.Area);
                BySystem[system.Slug] = traces;
            }

            return traces;
        }
    }

    public static IReadOnlyList<Trace> Select(IEnumerable<Trace> traces, IReadOnlyList<(double Lon, double Lat)> area) =>
        traces.Where(t => t.Points.Count > 0 && 2 * t.Points.Count(p => Inside(area, p.Lon, p.Lat)) >= t.Points.Count).ToList();

    public static IReadOnlyList<Trace> Parse(string geojson)
    {
        using var doc = JsonDocument.Parse(geojson);
        var list = new List<Trace>();
        foreach (var f in doc.RootElement.GetProperty("features").EnumerateArray())
        {
            var g = f.GetProperty("geometry");
            if (g.GetProperty("type").GetString() != "LineString")
            {
                continue;
            }

            var points = g.GetProperty("coordinates").EnumerateArray()
                .Select(c => (c[0].GetDouble(), c[1].GetDouble()))
                .ToList();
            string? slip = f.TryGetProperty("properties", out var p) && p.ValueKind == JsonValueKind.Object
                && p.TryGetProperty("slip_type", out var s) && s.ValueKind == JsonValueKind.String ? s.GetString() : null;
            list.Add(new Trace(points, slip));
        }

        return list;
    }

    private static IReadOnlyList<Trace> Load(IFileProvider webRoot)
    {
        try
        {
            var file = webRoot.GetFileInfo("data/faults-tr.geojson");
            if (!file.Exists)
            {
                return [];
            }

            using var stream = file.CreateReadStream();
            using var reader = new StreamReader(stream);
            return Parse(reader.ReadToEnd());
        }
        catch (Exception e) when (e is IOException or JsonException or InvalidOperationException or KeyNotFoundException)
        {
            return [];
        }
    }

    /// <summary>Ray casting; the polygon is a closed ring of (lon, lat) points (first point not repeated).</summary>
    public static bool Inside(IReadOnlyList<(double Lon, double Lat)> polygon, double lon, double lat)
    {
        var inside = false;
        for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++)
        {
            var (xi, yi) = polygon[i];
            var (xj, yj) = polygon[j];
            if ((yi > lat) != (yj > lat) && lon < (xj - xi) * (lat - yi) / (yj - yi) + xi)
            {
                inside = !inside;
            }
        }

        return inside;
    }

    /// <summary>
    /// Shortest distance in km from a point to a polyline. The line is projected onto a local flat plane around
    /// the point (equirectangular); at the tens of kilometres used here the error is well under 1%.
    /// </summary>
    public static double DistanceToPolylineKm(double lat, double lon, IReadOnlyList<(double Lon, double Lat)> line)
    {
        const double KmPerDegLat = 111.2;
        var kmPerDegLon = KmPerDegLat * Math.Cos(lat * Math.PI / 180);
        (double X, double Y) P((double Lon, double Lat) p) => ((p.Lon - lon) * kmPerDegLon, (p.Lat - lat) * KmPerDegLat);

        if (line.Count == 0)
        {
            return double.PositiveInfinity;
        }

        if (line.Count == 1)
        {
            var (x, y) = P(line[0]);
            return Math.Sqrt(x * x + y * y);
        }

        var best = double.PositiveInfinity;
        for (var i = 1; i < line.Count; i++)
        {
            var (ax, ay) = P(line[i - 1]);
            var (bx, by) = P(line[i]);
            double dx = bx - ax, dy = by - ay;
            var len2 = dx * dx + dy * dy;
            // Projection of the origin (the point itself) onto the segment, clamped to its ends.
            var t = len2 == 0 ? 0 : Math.Clamp(-(ax * dx + ay * dy) / len2, 0, 1);
            double cx = ax + t * dx, cy = ay + t * dy;
            best = Math.Min(best, Math.Sqrt(cx * cx + cy * cy));
        }

        return best;
    }

    /// <summary>Shortest distance in km from a point to any of the traces.</summary>
    public static double DistanceKm(double lat, double lon, IEnumerable<Trace> traces)
    {
        var best = double.PositiveInfinity;
        foreach (var t in traces)
        {
            best = Math.Min(best, DistanceToPolylineKm(lat, lon, t.Points));
        }

        return best;
    }

    /// <summary>Earthquakes within <paramref name="km"/> of the traces, newest first, with their distance.</summary>
    public static List<(Earthquake Quake, double Km)> Near(IEnumerable<Earthquake> quakes, IReadOnlyList<Trace> traces, double km)
    {
        if (traces.Count == 0)
        {
            return [];
        }

        // Cheap box test first; 0.5° is more than 30 km in every direction at these latitudes.
        var pts = traces.SelectMany(t => t.Points).ToList();
        double minLon = pts.Min(p => p.Lon) - 0.5, maxLon = pts.Max(p => p.Lon) + 0.5;
        double minLat = pts.Min(p => p.Lat) - 0.5, maxLat = pts.Max(p => p.Lat) + 0.5;
        return quakes
            .Where(q => q.Longitude >= minLon && q.Longitude <= maxLon && q.Latitude >= minLat && q.Latitude <= maxLat)
            .Select(q => (q, DistanceKm(q.Latitude, q.Longitude, traces)))
            .Where(x => x.Item2 <= km)
            .OrderByDescending(x => x.q.OccurredAt)
            .ToList();
    }
}
