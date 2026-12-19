using QuakeStream.Core;
using QuakeStream.Core.Ingestion;
using QuakeStream.Core.Sources;

namespace QuakeStream.Tests;

public static class TestData
{
    public static Earthquake Quake(string id, double magnitude = 3.2, int minutesAgo = 5, DateTimeOffset? now = null) =>
        new(id, "TEST", (now ?? DateTimeOffset.UtcNow).AddMinutes(-minutesAgo), magnitude, "ML", 7, 39, 35, $"Test {id}");
}

public sealed class FakeSource : IEarthquakeSource
{
    public List<Earthquake> Next { get; set; } = [];
    public Exception? Throw { get; set; }
    public List<(DateTimeOffset From, DateTimeOffset To)> Calls { get; } = [];

    public string Name => "fake";

    public Task<IReadOnlyList<Earthquake>> FetchAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken)
    {
        Calls.Add((from, to));
        return Throw is null ? Task.FromResult<IReadOnlyList<Earthquake>>(Next.ToList()) : Task.FromException<IReadOnlyList<Earthquake>>(Throw);
    }
}

internal sealed class RecordingNotifier : IQuakeNotifier
{
    public List<(Earthquake Quake, bool IsRevision)> Published { get; } = [];

    public Task PublishAsync(Earthquake quake, bool isRevision, CancellationToken cancellationToken)
    {
        Published.Add((quake, isRevision));
        return Task.CompletedTask;
    }
}
