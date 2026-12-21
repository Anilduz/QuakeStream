using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using QuakeStream.Core.Storage;

namespace QuakeStream.Core.Ingestion;

/// <summary>Healthy while polls succeed; degraded when data is getting stale.</summary>
public sealed class IngestionHealthCheck(IngestionStatus status, IOptions<IngestionOptions> options, TimeProvider time) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var now = time.GetUtcNow();
        var staleAfter = options.Value.PollInterval * 10;
        var data = new Dictionary<string, object>
        {
            ["lastSuccess"] = status.LastSuccess?.ToString("O") ?? "never",
            ["provider"] = status.LastProvider ?? "none",
            ["consecutiveFailures"] = status.ConsecutiveFailures,
        };

        if (status.LastSuccess is { } last)
        {
            return Task.FromResult(now - last <= staleAfter
                ? HealthCheckResult.Healthy("Polling", data)
                : HealthCheckResult.Degraded($"No successful poll since {last:O}", data: data));
        }

        // Starting up: give the first poll a few minutes before calling it a problem.
        return Task.FromResult(now - status.StartedAt < TimeSpan.FromMinutes(3)
            ? HealthCheckResult.Healthy("Starting", data)
            : HealthCheckResult.Degraded("No successful poll yet", data: data));
    }
}

/// <summary>Degraded (not unhealthy) when the database fails: the site keeps working in memory.</summary>
public sealed class StorageHealthCheck(IQuakeRepository repository, QuakeStream.Core.Storage.QuakeDatabase database) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        if (!repository.IsEnabled)
        {
            return HealthCheckResult.Healthy("Disabled (in-memory only)");
        }

        try
        {
            await repository.PingAsync(cancellationToken);
            return HealthCheckResult.Healthy(database.IsSqlServer ? "SQL Server" : "SQLite");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return HealthCheckResult.Degraded($"Storage unavailable ({ex.GetType().Name})");
        }
    }
}
