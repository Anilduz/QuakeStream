namespace QuakeStream.Web.Services;

/// <summary>Answer of the browser's location request: rounded coordinates, or a message why there are none.</summary>
public sealed record GeoPosition(double? Lat, double? Lon, string? Error);
