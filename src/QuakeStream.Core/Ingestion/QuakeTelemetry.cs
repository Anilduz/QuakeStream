using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace QuakeStream.Core.Ingestion;

/// <summary>OpenTelemetry instruments for the ingestion pipeline (visible in the Aspire dashboard).</summary>
public sealed class QuakeTelemetry : IDisposable
{
    public const string Name = "QuakeStream.Ingestion";

    public static readonly ActivitySource ActivitySource = new(Name);

    private readonly Meter _meter;

    public QuakeTelemetry(IMeterFactory meterFactory)
    {
        _meter = meterFactory.Create(Name);
        Ingested = _meter.CreateCounter<long>("quakestream.quakes.ingested", unit: "{quake}", description: "New earthquakes stored");
        Revised = _meter.CreateCounter<long>("quakestream.quakes.revised", unit: "{quake}", description: "Earthquakes revised by the provider");
        PollFailures = _meter.CreateCounter<long>("quakestream.poll.failures", unit: "{poll}", description: "Polls where every provider failed");
        PollDuration = _meter.CreateHistogram<double>("quakestream.poll.duration", unit: "s", description: "Time to fetch and process one poll");
    }

    public Counter<long> Ingested { get; }
    public Counter<long> Revised { get; }
    public Counter<long> PollFailures { get; }
    public Histogram<double> PollDuration { get; }

    public void Dispose() => _meter.Dispose();
}
