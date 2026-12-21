using QuakeStream.Core;
using QuakeStream.Core.Querying;
using QuakeStream.Web.Localization;

namespace QuakeStream.Web.Services.Places;

/// <summary>Sitemap entries for the "deprem mi oldu?" pages and the districts with events in the window; quiet ones are noindex.</summary>
public static class PlaceSitemap
{
    public sealed record Entry(string TrPath, string EnPath, string ChangeFreq);

    /// <param name="recent">Every event in the live window (all magnitudes); quiet districts are noindex and left out.</param>
    public static IReadOnlyList<Entry> Entries(IEnumerable<Earthquake> recent)
    {
        var quakes = recent as IReadOnlyCollection<Earthquake> ?? recent.ToList();
        var list = new List<Entry> { new(QuakeNow.PagePath(L10n.Tr), QuakeNow.PagePath(L10n.En), "always") };
        var provinces = QuakeNow.InScope(quakes, null).Select(q => Provinces.Find(QuakeText.ProvinceOf(q))).OfType<Provinces.Province>().ToHashSet();
        list.AddRange(Provinces.All.Where(provinces.Contains).Select(p => new Entry(QuakeNow.PagePath(p, L10n.Tr), QuakeNow.PagePath(p, L10n.En), "hourly")));
        var active = Districts.Active(quakes);
        list.AddRange(Districts.All.Where(active.Contains).Select(d => new Entry(Districts.PagePath(d, L10n.Tr), Districts.PagePath(d, L10n.En), "daily")));
        return list;
    }
}
