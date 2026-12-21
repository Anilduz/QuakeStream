using QuakeStream.Core;
using QuakeStream.Core.Querying;

namespace QuakeStream.Web.Services;

/// <summary>
/// Aftershock selection for event pages. Descriptive only: it groups recorded events by a fixed
/// space-time window and makes no forecast.
/// </summary>
/// <remarks>
/// <para>Rule (Gardner and Knopoff, 1974, the windows most declustering studies start from):</para>
/// <list type="bullet">
/// <item>Distance: within <c>L(M) = 10^(0.1238·M + 0.983)</c> km of the mainshock epicentre
/// (M4.5 ≈ 35 km, M6 ≈ 53 km, M7.8 ≈ 89 km).</item>
/// <item>Time: after the mainshock and within <c>T(M)</c> days, where <c>T = 10^(0.5409·M − 0.547)</c>
/// below M6.5 and <c>10^(0.032·M + 2.7389)</c> from M6.5. Pages cap this at 30 days and at the
/// present moment, so for every mainshock of M4.5 or more the window is the first 30 days (or fewer, while it is still running).</item>
/// <item>Smaller than the mainshock. A later, larger event inside the window is reported separately
/// (the mainshock may then have been a foreshock).</item>
/// <item>The same event reported by a second agency (within 90 s, 50 km and one magnitude unit) is not counted.</item>
/// </list>
/// <para>An event is flagged as a possible aftershock when a larger earlier event (M4.5+) has it
/// inside its own window: distance L(M) of the larger event and time T(M), capped at
/// <see cref="ParentLookback"/>.</para>
/// </remarks>
public static class Aftershocks
{
    public const double MinMainshockMagnitude = 4.5;
    public static readonly TimeSpan MaxWindow = TimeSpan.FromDays(30);

    /// <summary>How far back a larger, earlier event is searched for (limited by the data the site keeps).</summary>
    public static readonly TimeSpan ParentLookback = TimeSpan.FromDays(365);

    /// <summary>Gardner–Knopoff distance window in km.</summary>
    public static double RadiusKm(double magnitude) => Math.Pow(10, 0.1238 * magnitude + 0.983);

    /// <summary>Gardner–Knopoff time window, uncapped.</summary>
    public static TimeSpan TimeWindow(double magnitude) => TimeSpan.FromDays(
        magnitude >= 6.5 ? Math.Pow(10, 0.032 * magnitude + 2.7389) : Math.Pow(10, 0.5409 * magnitude - 0.547));

    /// <summary>
    /// One event reported twice (AFAD and Kandilli, or USGS): another agency, within 90 s, 50 km and one
    /// magnitude unit (the rule <see cref="EarthquakeStore.FindDuplicate"/> uses at ingestion).
    /// </summary>
    public static bool SameEvent(Earthquake a, Earthquake b) =>
        a.Id == b.Id || (a.Provider != b.Provider && Math.Abs((a.OccurredAt - b.OccurredAt).TotalSeconds) <= 90
            && Math.Abs(a.Magnitude - b.Magnitude) <= 1.0 && Geo.DistanceKm(a, b) <= 50);

    public sealed record Sequence(
        Earthquake Mainshock,
        double RadiusKm,
        DateTimeOffset WindowEnd,
        bool Ongoing,
        IReadOnlyList<Earthquake> Events,
        Earthquake? LargerLater)
    {
        public Earthquake? Largest => Events.OrderByDescending(q => q.Magnitude).ThenBy(q => q.OccurredAt).FirstOrDefault();

        /// <summary>Whole days covered by the window (the last one may be partial).</summary>
        public int Days => Math.Max(1, (int)Math.Ceiling((WindowEnd - Mainshock.OccurredAt).TotalDays));

        /// <summary>Aftershocks per day since the mainshock: index 0 is the first 24 hours.</summary>
        public IReadOnlyList<int> DailyCounts
        {
            get
            {
                var counts = new int[Days];
                foreach (var q in Events)
                {
                    var day = (int)Math.Floor((q.OccurredAt - Mainshock.OccurredAt).TotalDays);
                    counts[Math.Clamp(day, 0, counts.Length - 1)]++;
                }

                return counts;
            }
        }
    }

    /// <summary>Time range to load candidates for <see cref="Select"/>.</summary>
    public static (DateTimeOffset From, DateTimeOffset To) Window(Earthquake main, DateTimeOffset now)
    {
        var end = main.OccurredAt + Min(MaxWindow, TimeWindow(main.Magnitude));
        return (main.OccurredAt, end < now ? end : now);
    }

    /// <summary>The aftershock sequence of <paramref name="main"/>, or null below M4.5.</summary>
    public static Sequence? Select(Earthquake main, IEnumerable<Earthquake> candidates, DateTimeOffset now)
    {
        if (main.Magnitude < MinMainshockMagnitude)
        {
            return null;
        }

        var (from, to) = Window(main, now);
        var radius = RadiusKm(main.Magnitude);
        var inWindow = candidates
            .Where(q => q.OccurredAt > from && q.OccurredAt <= to && !SameEvent(q, main) && Geo.DistanceKm(main, q) <= radius)
            .DistinctBy(q => q.Id)
            .OrderBy(q => q.OccurredAt)
            .ToList();
        var events = inWindow.Where(q => q.Magnitude < main.Magnitude).ToList();
        var larger = inWindow.Where(q => q.Magnitude > main.Magnitude).OrderByDescending(q => q.Magnitude).FirstOrDefault();
        return new Sequence(main, radius, to, to < main.OccurredAt + MaxWindow && to >= now, events, larger);
    }

    /// <summary>Time range and minimum magnitude to load candidates for <see cref="FindParent"/>.</summary>
    public static (DateTimeOffset From, DateTimeOffset To, double MinMagnitude) ParentSearch(Earthquake q) =>
        (q.OccurredAt - ParentLookback, q.OccurredAt, Math.Max(MinMainshockMagnitude, q.Magnitude));

    /// <summary>
    /// The largest earlier event (M4.5+, larger than <paramref name="q"/>) whose own window contains
    /// <paramref name="q"/>: then <paramref name="q"/> may be one of its aftershocks.
    /// </summary>
    public static Earthquake? FindParent(Earthquake q, IEnumerable<Earthquake> earlier) =>
        earlier
            .Where(p => p.Magnitude >= MinMainshockMagnitude && p.Magnitude > q.Magnitude && p.OccurredAt < q.OccurredAt
                && !SameEvent(p, q)
                && q.OccurredAt - p.OccurredAt <= Min(ParentLookback, TimeWindow(p.Magnitude))
                && Geo.DistanceKm(p, q) <= RadiusKm(p.Magnitude))
            .OrderByDescending(p => p.Magnitude)
            .ThenByDescending(p => p.OccurredAt)
            .FirstOrDefault();

    /// <summary>
    /// Loads every event in a time range. The query service caps results at <see cref="QuakeQuery.MaxLimit"/>,
    /// so a full answer is split in halves until each part fits.
    /// </summary>
    public static async Task<IReadOnlyList<Earthquake>> LoadAsync(
        QuakeQueryService? service, QuakeFeed feed, DateTimeOffset from, DateTimeOffset to, double minMagnitude, CancellationToken ct = default)
    {
        if (service is null)
        {
            return feed.Snapshot().Where(q => q.OccurredAt >= from && q.OccurredAt <= to && q.Magnitude >= minMagnitude).ToList();
        }

        var result = new List<Earthquake>();
        async Task Load(DateTimeOffset a, DateTimeOffset b, int depth)
        {
            var part = await service.QueryAsync(new QuakeQuery { From = a, To = b, MinMagnitude = minMagnitude, Limit = QuakeQuery.MaxLimit }, ct);
            if (part.Count < QuakeQuery.MaxLimit || depth >= 12)
            {
                result.AddRange(part);
                return;
            }

            var mid = a + (b - a) / 2;
            await Load(a, mid, depth + 1);
            await Load(mid, b, depth + 1);
        }

        await Load(from, to, 0);
        return result.DistinctBy(q => q.Id).ToList();
    }

    private static TimeSpan Min(TimeSpan a, TimeSpan b) => a < b ? a : b;
}
