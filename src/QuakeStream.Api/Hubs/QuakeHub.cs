using Microsoft.AspNetCore.SignalR;
using QuakeStream.Core;
using QuakeStream.Core.Ingestion;

namespace QuakeStream.Api.Hubs;

/// <summary>Strongly typed client contract: what the server can call on connected clients.</summary>
public interface IQuakeClient
{
    Task QuakeReceived(Earthquake quake, bool isRevision);
}

public sealed class QuakeHub(EarthquakeStore store) : Hub<IQuakeClient>
{
    /// <summary>Lets a client that just connected catch up without a separate HTTP call.</summary>
    public IReadOnlyList<Earthquake> GetRecent(int limit = 200, double minMagnitude = 0) =>
        store.Recent(Math.Clamp(limit, 1, 1000), minMagnitude);
}

public sealed class SignalRQuakeNotifier(IHubContext<QuakeHub, IQuakeClient> hub) : IQuakeNotifier
{
    public Task PublishAsync(Earthquake quake, bool isRevision, CancellationToken cancellationToken) =>
        hub.Clients.All.QuakeReceived(quake, isRevision);
}
