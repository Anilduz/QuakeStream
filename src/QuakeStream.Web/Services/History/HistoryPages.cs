namespace QuakeStream.Web.Services.History;

/// <summary>Addresses of the evergreen history pages, for the sitemap and other lists.</summary>
public static class HistoryPages
{
    /// <summary>(Turkish path, English path) for the two index pages and every detail page.</summary>
    public static IEnumerable<(string Tr, string En)> SitemapPairs()
    {
        yield return (FaultSystems.IndexPath("tr"), FaultSystems.IndexPath("en"));
        foreach (var f in FaultSystems.All)
        {
            yield return (FaultSystems.PagePath(f, "tr"), FaultSystems.PagePath(f, "en"));
        }

        yield return (HistoricQuakes.IndexPath("tr"), HistoricQuakes.IndexPath("en"));
        foreach (var q in HistoricQuakes.All)
        {
            yield return (HistoricQuakes.PagePath(q, "tr"), HistoricQuakes.PagePath(q, "en"));
        }
    }
}
