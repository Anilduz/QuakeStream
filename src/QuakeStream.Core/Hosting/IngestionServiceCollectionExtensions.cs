using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using QuakeStream.Core.Ingestion;
using QuakeStream.Core.Sources;

namespace QuakeStream.Core.Hosting;

public static class IngestionServiceCollectionExtensions
{
    /// <summary>
    /// Registers providers (AFAD with USGS fallback), the store, telemetry and the polling worker.
    /// The caller registers the <see cref="IQuakeNotifier"/> that decides where changes are pushed.
    /// </summary>
    public static IServiceCollection AddQuakeIngestion(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<IngestionOptions>(configuration.GetSection("Ingestion"));
        services.Configure<AfadOptions>(configuration.GetSection("Providers:Afad"));
        services.Configure<UsgsOptions>(configuration.GetSection("Providers:Usgs"));

        services.AddHttpClient<AfadEarthquakeSource>();
        services.AddHttpClient<UsgsEarthquakeSource>();
        services.AddSingleton<IEarthquakeSource>(sp => new FallbackEarthquakeSource(
            [sp.GetRequiredService<AfadEarthquakeSource>(), sp.GetRequiredService<UsgsEarthquakeSource>()],
            sp.GetRequiredService<ILogger<FallbackEarthquakeSource>>()));

        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<EarthquakeStore>();
        services.AddSingleton<QuakeTelemetry>();
        services.AddHostedService<IngestionWorker>();
        return services;
    }
}
