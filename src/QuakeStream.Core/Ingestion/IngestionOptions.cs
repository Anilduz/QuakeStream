namespace QuakeStream.Core.Ingestion;

public sealed class IngestionOptions
{
    /// <summary>How often providers are polled.</summary>
    public TimeSpan PollInterval { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>How far back the first poll looks.</summary>
    public TimeSpan InitialLookback { get; set; } = TimeSpan.FromDays(2);

    /// <summary>Fill the storage history window from the providers when the database does not reach back that far.</summary>
    public bool Backfill { get; set; } = true;

    /// <summary>Pause between the one-day requests of a backfill.</summary>
    public TimeSpan BackfillPause { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>Later polls re-read this much history so late revisions are not missed.</summary>
    public TimeSpan RevisionWindow { get; set; } = TimeSpan.FromHours(1);
}
