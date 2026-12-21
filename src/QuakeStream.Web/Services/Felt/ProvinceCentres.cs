namespace QuakeStream.Web.Services.Felt;

/// <summary>
/// Approximate centre of each province (its capital), used when a visitor picks a province instead of
/// sharing a position. Keyed by the province slug from <see cref="Provinces"/>.
/// </summary>
public static class ProvinceCentres
{
    private static readonly Dictionary<string, (double Lat, double Lon)> BySlug = new(StringComparer.Ordinal)
    {
        ["adana"] = (37.00, 35.32), ["adiyaman"] = (37.76, 38.28), ["afyonkarahisar"] = (38.76, 30.54), ["agri"] = (39.72, 43.05),
        ["aksaray"] = (38.37, 34.03), ["amasya"] = (40.65, 35.83), ["ankara"] = (39.93, 32.86), ["antalya"] = (36.89, 30.71),
        ["ardahan"] = (41.11, 42.70), ["artvin"] = (41.18, 41.82), ["aydin"] = (37.85, 27.85), ["balikesir"] = (39.65, 27.89),
        ["bartin"] = (41.63, 32.34), ["batman"] = (37.88, 41.13), ["bayburt"] = (40.26, 40.23), ["bilecik"] = (40.14, 29.98),
        ["bingol"] = (38.88, 40.50), ["bitlis"] = (38.40, 42.11), ["bolu"] = (40.74, 31.61), ["burdur"] = (37.72, 30.29),
        ["bursa"] = (40.19, 29.06), ["canakkale"] = (40.15, 26.41), ["cankiri"] = (40.60, 33.62), ["corum"] = (40.55, 34.95),
        ["denizli"] = (37.78, 29.09), ["diyarbakir"] = (37.91, 40.24), ["duzce"] = (40.84, 31.16), ["edirne"] = (41.68, 26.56),
        ["elazig"] = (38.68, 39.22), ["erzincan"] = (39.75, 39.49), ["erzurum"] = (39.90, 41.27), ["eskisehir"] = (39.78, 30.52),
        ["gaziantep"] = (37.07, 37.38), ["giresun"] = (40.91, 38.39), ["gumushane"] = (40.46, 39.48), ["hakkari"] = (37.58, 43.74),
        ["hatay"] = (36.20, 36.16), ["igdir"] = (39.92, 44.04), ["isparta"] = (37.76, 30.55), ["istanbul"] = (41.01, 28.98),
        ["izmir"] = (38.42, 27.14), ["kahramanmaras"] = (37.58, 36.94), ["karabuk"] = (41.20, 32.62), ["karaman"] = (37.18, 33.22),
        ["kars"] = (40.60, 43.10), ["kastamonu"] = (41.38, 33.78), ["kayseri"] = (38.73, 35.49), ["kilis"] = (36.72, 37.12),
        ["kirikkale"] = (39.85, 33.51), ["kirklareli"] = (41.74, 27.23), ["kirsehir"] = (39.15, 34.16), ["kocaeli"] = (40.77, 29.92),
        ["konya"] = (37.87, 32.48), ["kutahya"] = (39.42, 29.98), ["malatya"] = (38.35, 38.31), ["manisa"] = (38.61, 27.43),
        ["mardin"] = (37.31, 40.74), ["mersin"] = (36.81, 34.64), ["mugla"] = (37.22, 28.36), ["mus"] = (38.75, 41.51),
        ["nevsehir"] = (38.62, 34.71), ["nigde"] = (37.97, 34.68), ["ordu"] = (40.98, 37.88), ["osmaniye"] = (37.07, 36.25),
        ["rize"] = (41.02, 40.52), ["sakarya"] = (40.78, 30.40), ["samsun"] = (41.29, 36.33), ["sanliurfa"] = (37.16, 38.79),
        ["siirt"] = (37.93, 41.94), ["sinop"] = (42.03, 35.15), ["sirnak"] = (37.52, 42.46), ["sivas"] = (39.75, 37.02),
        ["tekirdag"] = (40.98, 27.51), ["tokat"] = (40.31, 36.55), ["trabzon"] = (41.00, 39.72), ["tunceli"] = (39.11, 39.55),
        ["usak"] = (38.68, 29.41), ["van"] = (38.49, 43.38), ["yalova"] = (40.66, 29.27), ["yozgat"] = (39.82, 34.81),
        ["zonguldak"] = (41.45, 31.79),
    };

    public static (double Lat, double Lon)? Of(Provinces.Province p) => BySlug.TryGetValue(p.Slug, out var c) ? c : null;

    public static int Count => BySlug.Count;
}
