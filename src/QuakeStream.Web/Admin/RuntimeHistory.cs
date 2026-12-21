using QuakeStream.Core.Storage;
using QuakeStream.Web.Services.Mail;

namespace QuakeStream.Web.Admin;

/// <summary>
/// Remembers when the site starts and stops, for the dashboard's "yayın ve kesintiler" card:
/// last deploy (a start with a new build), uptime, and how long the site was down before each start.
/// A heartbeat is saved every minute, so a crash or an IIS recycle still yields a close downtime estimate.
/// </summary>
public sealed partial class RuntimeHistory(QuakeDatabase database, ILogger<RuntimeHistory> logger) : BackgroundService
{
    private const string Key = "runtime.history";
    private const int Keep = 30;

    public static TimeSpan HeartbeatEvery { get; set; } = TimeSpan.FromMinutes(1);

    /// <param name="Down">Time between the previous run's last sign of life and this start; null on the very first start.</param>
    /// <param name="CleanStop">Whether the previous run shut down normally (false: crash, kill or power loss).</param>
    public sealed record Start(DateTimeOffset At, string Version, string? Commit, string Build, bool NewBuild, TimeSpan? Down, bool? CleanStop);

    public sealed record Log(List<Start> Starts, DateTimeOffset? LastSeen, bool Stopped, DateTimeOffset? Deployed);

    /// <summary>When this process started.</summary>
    public DateTimeOffset StartedAt { get; } = DateTimeOffset.UtcNow;

    /// <summary>When the running build was first started (the last deploy). Falls back to the start time.</summary>
    public DateTimeOffset DeployedAt => _log?.Deployed ?? StartedAt;

    public IReadOnlyList<Start> Starts => (IReadOnlyList<Start>?)_log?.Starts ?? [];

    private Log? _log;

    public async Task RecordStartAsync(CancellationToken ct = default)
    {
        var (version, commit, build) = ReleaseNotifier.Identity();
        var old = await SettingsTable.LoadAsync<Log>(database, Key, ct);
        var previous = old?.Starts.FirstOrDefault();
        var newBuild = previous is null || previous.Build != build;
        var down = old?.LastSeen is { } seen ? StartedAt - seen : (TimeSpan?)null;
        if (down < TimeSpan.Zero) down = TimeSpan.Zero;

        var start = new Start(StartedAt, version, commit, build, newBuild, down, old is null ? null : old.Stopped);
        var starts = new List<Start> { start };
        if (old is not null) starts.AddRange(old.Starts.Take(Keep - 1));
        _log = new Log(starts, StartedAt, false, newBuild ? StartedAt : old?.Deployed ?? StartedAt);
        await SettingsTable.SaveAsync(database, Key, _log, ct);
    }

    public async Task HeartbeatAsync(bool stopping, CancellationToken ct = default)
    {
        if (_log is null) return;
        // IIS can start the new process before the old one stops: once a newer run has written its
        // start, this (older) run must not overwrite the history with its stale copy.
        var stored = await SettingsTable.LoadAsync<Log>(database, Key, ct);
        if (stored?.Starts.FirstOrDefault() is { } latest && latest.At != StartedAt) return;
        _log = _log with { LastSeen = DateTimeOffset.UtcNow, Stopped = stopping };
        await SettingsTable.SaveAsync(database, Key, _log, ct);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (database.ConnectionString is null) return;
        try
        {
            await RecordStartAsync(stoppingToken);
            using var timer = new PeriodicTimer(HeartbeatEvery);
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try { await HeartbeatAsync(false, stoppingToken); }
                catch (Exception ex) when (ex is not OperationCanceledException) { LogFailed(ex); }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            LogFailed(ex);
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);
        try { await HeartbeatAsync(true, cancellationToken); }
        catch (Exception ex) { LogFailed(ex); }
    }

    /// <summary>"3 sa 12 dk" style duration.</summary>
    public static string Format(TimeSpan? span)
    {
        if (span is not { } d) return "–";
        if (d.TotalSeconds < 60) return $"{Math.Max(0, (int)d.TotalSeconds)} sn";
        if (d.TotalMinutes < 60) return $"{(int)d.TotalMinutes} dk";
        if (d.TotalHours < 24) return $"{(int)d.TotalHours} sa {d.Minutes} dk";
        return $"{(int)d.TotalDays} gün {d.Hours} sa";
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Runtime history could not be saved")]
    private partial void LogFailed(Exception ex);
}
