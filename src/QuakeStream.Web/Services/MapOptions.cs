namespace QuakeStream.Web.Services;

/// <summary>Base map tiles. CARTO needs an API key; without one the map falls back to OpenStreetMap.</summary>
public sealed class MapOptions
{
    /// <summary>CARTO Basemaps key (https://carto.com/basemaps/apikey). Keep it out of source control.</summary>
    public string? CartoApiKey { get; set; }

    public string CartoStyle { get; set; } = "dark_all";

    public string TileUrl => string.IsNullOrWhiteSpace(CartoApiKey)
        ? "https://tile.openstreetmap.org/{z}/{x}/{y}.png"
        : $"https://basemaps.cartocdn.com/rastertiles/{CartoStyle}/{{z}}/{{x}}/{{y}}{{r}}.png?key={Uri.EscapeDataString(CartoApiKey)}";

    public string Attribution => string.IsNullOrWhiteSpace(CartoApiKey)
        ? "&copy; OpenStreetMap contributors"
        : "&copy; OpenStreetMap contributors &copy; CARTO";

    /// <summary>OSM tiles are light; darken them so they match the UI.</summary>
    public bool DarkenTiles => string.IsNullOrWhiteSpace(CartoApiKey);
}
