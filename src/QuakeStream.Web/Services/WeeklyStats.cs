using QuakeStream.Core;
using QuakeStream.Core.Querying;

namespace QuakeStream.Web.Services;

/// <summary>Last 7 days against the 7 before them, for Türkiye and for the whole world (/istatistik).</summary>
public static class WeeklyStats
{
    public static readonly TimeSpan Week = TimeSpan.FromDays(7);

    public sealed record Band(string Label, double Min, double Max);

    /// <summary>Magnitude bands, lower bound inclusive.</summary>
    public static readonly IReadOnlyList<Band> Bands =
    [
        new("< 2", double.MinValue, 2), new("2–3", 2, 3), new("3–4", 3, 4), new("4–5", 4, 5), new("5–6", 5, 6), new("6+", 6, double.MaxValue),
    ];

    public static string PagePath(string lang) => lang == "en" ? "/en/statistics" : "/istatistik";

    /// <summary>
    /// In Türkiye or its seas: tagged TR, or untagged (sea events from AFAD/Kandilli) inside a box
    /// around the country. USGS events far away at sea are untagged too, hence the box.
    /// </summary>
    public static bool InTurkiye(Earthquake q) =>
        q.Country == "TR" || (q.Country is null && q.Latitude is >= 34.5 and <= 43 && q.Longitude is >= 25 and <= 45.5);

    public sealed record ProvinceRow(Provinces.Province Province, int Current, int Previous, double Max);

    public sealed record Scope(IReadOnlyList<Earthquake> Current, IReadOnlyList<Earthquake> Previous)
    {
        public int[] BandCounts(bool current) =>
            Bands.Select(b => (current ? Current : Previous).Count(q => q.Magnitude >= b.Min && q.Magnitude < b.Max)).ToArray();

        public IReadOnlyList<Earthquake> Largest(int take) =>
            Current.OrderByDescending(q => q.Magnitude).ThenByDescending(q => q.OccurredAt).Take(take).ToList();

        /// <summary>M4+ events of the last 7 days, newest first.</summary>
        public IReadOnlyList<Earthquake> Notable => Current.Where(q => q.Magnitude >= 4).ToList();

        public IReadOnlyList<ProvinceRow> ActiveProvinces(int take)
        {
            static Dictionary<Provinces.Province, List<Earthquake>> ByProvince(IEnumerable<Earthquake> list) =>
                list.Where(q => q.Country is null or "TR")
                    .Select(q => (Province: Provinces.Find(QuakeText.ProvinceOf(q)), Quake: q))
                    .Where(x => x.Province is not null)
                    .GroupBy(x => x.Province!)
                    .ToDictionary(g => g.Key, g => g.Select(x => x.Quake).ToList());

            var now = ByProvince(Current);
            var before = ByProvince(Previous);
            return now
                .Select(kv => new ProvinceRow(kv.Key, kv.Value.Count, before.GetValueOrDefault(kv.Key)?.Count ?? 0, kv.Value.Max(q => q.Magnitude)))
                .OrderByDescending(r => r.Current)
                .ThenByDescending(r => r.Max)
                .Take(take)
                .ToList();
        }

        /// <summary>Events per local calendar day, oldest first, ending today.</summary>
        public IReadOnlyList<(DateTime Day, int Count)> Daily(int days, DateTimeOffset now, Func<DateTimeOffset, DateTimeOffset> toLocal)
        {
            var today = toLocal(now).Date;
            var counts = Current.Concat(Previous)
                .GroupBy(q => toLocal(q.OccurredAt).Date)
                .ToDictionary(g => g.Key, g => g.Count());
            return Enumerable.Range(0, days).Select(i => today.AddDays(i - days + 1)).Select(d => (d, counts.GetValueOrDefault(d))).ToList();
        }
    }

    public sealed record Report(DateTimeOffset Now, Scope Turkiye, Scope World);

    /// <summary>Splits events into the last 7 days and the 7 before them; newest first in each.</summary>
    public static Report Build(IEnumerable<Earthquake> quakes, DateTimeOffset now)
    {
        var split = now - Week;
        var start = split - Week;
        var all = quakes.Where(q => q.OccurredAt > start && q.OccurredAt <= now).OrderByDescending(q => q.OccurredAt).ToList();
        Scope Make(Func<Earthquake, bool> filter) => new(
            all.Where(q => q.OccurredAt > split && filter(q)).ToList(),
            all.Where(q => q.OccurredAt <= split && filter(q)).ToList());
        return new Report(now, Make(InTurkiye), Make(_ => true));
    }
}
