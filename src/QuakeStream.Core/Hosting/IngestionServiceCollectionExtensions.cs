using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using QuakeStream.Core.Ingestion;
using QuakeStream.Core.Querying;
using QuakeStream.Core.Sources;
using QuakeStream.Core.Storage;

namespace QuakeStream.Core.Hosting;

public static class IngestionServiceCollectionExtensions
{
    /// <summary>
    /// Registers providers (AFAD with Kandilli fallback for Türkiye, USGS for the world), the store, the SQLite history,
    /// telemetry and the polling worker. The caller registers the <see cref="IQuakeNotifier"/>
    /// that decides where changes are pushed.
    /// </summary>
    public static IServiceCollection AddQuakeIngestion(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<IngestionOptions>(configuration.GetSection("Ingestion"));
        services.Configure<AfadOptions>(configuration.GetSection("Providers:Afad"));
        services.Configure<KandilliOptions>(configuration.GetSection("Providers:Kandilli"));
        services.Configure<UsgsOptions>(configuration.GetSection("Providers:Usgs"));
        services.Configure<StorageOptions>(configuration.GetSection("Storage"));

        services.AddHttpClient<AfadEarthquakeSource>();
        services.AddHttpClient<KandilliEarthquakeSource>();
        services.AddHttpClient<UsgsEarthquakeSource>();
        services.AddSingleton<IEarthquakeSource>(sp =>
        {
            // Türkiye: AFAD, falling back to Kandilli. Rest of the world: USGS, in parallel.
            var kandilli = sp.GetRequiredService<IOptions<KandilliOptions>>().Value.Enabled;
            // Each provider reports to SourceHealth, so one provider's outage is visible (and mailed to the admin).
            IEarthquakeSource Monitored(IEarthquakeSource s) =>
                new MonitoredEarthquakeSource(s, sp.GetRequiredService<SourceHealth>(), sp.GetRequiredService<TimeProvider>());
            IEarthquakeSource[] regional = kandilli
                ? [Monitored(sp.GetRequiredService<AfadEarthquakeSource>()), Monitored(sp.GetRequiredService<KandilliEarthquakeSource>())]
                : [Monitored(sp.GetRequiredService<AfadEarthquakeSource>())];
            return new CompositeEarthquakeSource(
                new FallbackEarthquakeSource(regional, sp.GetRequiredService<ILogger<FallbackEarthquakeSource>>()),
                Monitored(sp.GetRequiredService<UsgsEarthquakeSource>()),
                sp.GetRequiredService<ILogger<CompositeEarthquakeSource>>());
        });

        services.AddSingleton(sp =>
        {
            // SQL Server when a connection string is set (appsettings.Local.json on the server), else the SQLite file.
            var sqlServer = sp.GetService<Microsoft.Extensions.Configuration.IConfiguration>()?.GetConnectionString(QuakeDatabase.ConnectionStringName);
            var path = sp.GetRequiredService<IOptions<StorageOptions>>().Value.Path;
            var root = sp.GetService<IHostEnvironment>()?.ContentRootPath ?? AppContext.BaseDirectory;
            var file = string.IsNullOrWhiteSpace(path) ? null : Path.IsPathRooted(path) ? path : Path.Combine(root, path);
            return new QuakeDatabase(file, string.IsNullOrWhiteSpace(sqlServer) ? null : sqlServer);
        });
        services.AddSingleton<IQuakeRepository>(sp => sp.GetRequiredService<QuakeDatabase>() is { IsEnabled: true } db
            ? new SqlQuakeRepository(db)
            : new NullQuakeRepository());

        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<EarthquakeStore>();
        services.AddSingleton<IngestionStatus>();
        services.AddSingleton<SourceHealth>();
        services.AddSingleton<QuakeQueryService>();
        services.AddSingleton<QuakeTelemetry>();
        services.AddSingleton<IngestionWorker>();
        services.AddHostedService(sp => sp.GetRequiredService<IngestionWorker>());
        services.AddHealthChecks()
            .AddCheck<IngestionHealthCheck>("ingestion")
            .AddCheck<StorageHealthCheck>("storage");
        return services;
    }
}
