namespace QuakeStream.Web.Services;

/// <summary>Base map tiles. CARTO needs an API key; without one the map falls back to OpenStreetMap.</summary>
public sealed class MapOptions
{
    /// <summary>CARTO Basemaps key (https://carto.com/basemaps/apikey). Keep it out of source control.</summary>
    public string? CartoApiKey { get; set; }

    /// <summary>CARTO style for the light theme.</summary>
    public string CartoLightStyle { get; set; } = "voyager";

    /// <summary>CARTO style for the dark theme.</summary>
    public string CartoStyle { get; set; } = "dark_all";

    public bool UsesOsm => string.IsNullOrWhiteSpace(CartoApiKey);

    public string TileUrlLight => UsesOsm ? Osm : Carto(CartoLightStyle);

    public string TileUrlDark => UsesOsm ? Osm : Carto(CartoStyle);

    public string Attribution => UsesOsm
        ? "&copy; OpenStreetMap contributors"
        : "&copy; OpenStreetMap contributors &copy; CARTO";

    /// <summary>What the map scripts receive: both tile sets, switched with the page theme.</summary>
    public object ForScript() => new { light = TileUrlLight, dark = TileUrlDark, osm = UsesOsm, attribution = Attribution };

    private const string Osm = "https://tile.openstreetmap.org/{z}/{x}/{y}.png";

    private string Carto(string style) =>
        $"https://basemaps.cartocdn.com/rastertiles/{style}/{{z}}/{{x}}/{{y}}{{r}}.png?key={Uri.EscapeDataString(CartoApiKey!)}";
}
