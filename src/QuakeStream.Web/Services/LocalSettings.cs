using System.Text.Json;

namespace QuakeStream.Web.Services;

/// <summary>
/// Loads the server-only <c>appsettings.Local.json</c>. The file is written by hand in the hosting panel,
/// so invalid JSON is skipped (and reported) rather than stopping the application at startup.
/// </summary>
public static class LocalSettings
{
    public const string FileName = "appsettings.Local.json";

    /// <returns>A description of the problem when the file exists but could not be used; otherwise null.</returns>
    public static string? Add(IConfigurationBuilder configuration, string contentRoot)
    {
        var path = Path.Combine(contentRoot, FileName);
        string? error = null;
        try
        {
            if (File.Exists(path))
            {
                // Parse it exactly as the configuration system will, but in isolation.
                new ConfigurationBuilder().AddJsonFile(path, optional: false, reloadOnChange: false).Build();
            }
        }
        catch (Exception ex) when (ex is FormatException or InvalidDataException or JsonException or IOException or UnauthorizedAccessException)
        {
            error = $"{FileName} could not be read and was ignored: {ex.Message}";
        }

        if (error is null)
        {
            configuration.AddJsonFile(path, optional: true, reloadOnChange: false);
        }

        return error;
    }
}

/// <summary>Why appsettings.Local.json was ignored at startup, if it was; shown on the admin sign-in page.</summary>
public sealed record LocalSettingsProblem(string? Message);
