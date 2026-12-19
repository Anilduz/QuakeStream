namespace QuakeStream.Core.Ingestion;

public sealed class IngestionOptions
{
    /// <summary>How often providers are polled.</summary>
    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>How far back the first poll looks.</summary>
    public TimeSpan InitialLookback { get; set; } = TimeSpan.FromDays(2);

    /// <summary>Later polls re-read this much history so late revisions are not missed.</summary>
    public TimeSpan RevisionWindow { get; set; } = TimeSpan.FromHours(1);
}
