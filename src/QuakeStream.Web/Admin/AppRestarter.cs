namespace QuakeStream.Web.Admin;

/// <summary>
/// Restarts the application from the panel. On IIS, touching web.config makes IIS recycle the
/// application (the same as a restart from Plesk); if the file cannot be written, the process
/// stops itself and the ASP.NET Core Module starts it again on the next request.
/// </summary>
public sealed partial class AppRestarter(IHostApplicationLifetime lifetime, IWebHostEnvironment env, ILogger<AppRestarter> logger)
{
    public enum Method { WebConfig, ProcessExit }

    /// <summary>Starts the restart shortly after the current response is sent.</summary>
    public Method Restart(string? requestedBy)
    {
        var webConfig = Path.Combine(env.ContentRootPath, "web.config");
        var method = CanTouch(webConfig) ? Method.WebConfig : Method.ProcessExit;
        LogRestart(requestedBy ?? "?", method);

        _ = Task.Run(async () =>
        {
            // Let the confirmation page reach the browser first.
            await Task.Delay(TimeSpan.FromSeconds(1));
            if (method == Method.WebConfig)
            {
                try
                {
                    File.SetLastWriteTimeUtc(webConfig, DateTime.UtcNow);
                    // IIS normally recycles within a moment; stop anyway if it does not.
                    await Task.Delay(TimeSpan.FromSeconds(10));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    LogTouchFailed(ex);
                }
            }

            lifetime.StopApplication();
        });

        return method;
    }

    private static bool CanTouch(string path)
    {
        if (!File.Exists(path))
        {
            return false;
        }

        try
        {
            File.SetLastWriteTimeUtc(path, File.GetLastWriteTimeUtc(path));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Application restart requested from the panel by {User} ({Method})")]
    private partial void LogRestart(string user, Method method);

    [LoggerMessage(Level = LogLevel.Warning, Message = "web.config could not be touched; stopping the process instead")]
    private partial void LogTouchFailed(Exception ex);
}
