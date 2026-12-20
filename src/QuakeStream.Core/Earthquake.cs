namespace QuakeStream.Core;

/// <summary>A single earthquake event, normalized across data providers. <see cref="Country"/> is an ISO 3166-1 alpha-2 code.</summary>
public sealed record Earthquake(
    string Id,
    string Provider,
    DateTimeOffset OccurredAt,
    double Magnitude,
    string MagnitudeType,
    double DepthKm,
    double Latitude,
    double Longitude,
    string Location,
    string? Province = null,
    string? District = null,
    string? Country = null)
{
    /// <summary>Rough severity bucket used by the UI and alerts.</summary>
    public QuakeSeverity Severity => Magnitude switch
    {
        >= 6.0 => QuakeSeverity.Major,
        >= 4.5 => QuakeSeverity.Strong,
        >= 3.0 => QuakeSeverity.Light,
        _ => QuakeSeverity.Minor,
    };
}

public enum QuakeSeverity
{
    Minor,
    Light,
    Strong,
    Major,
}
