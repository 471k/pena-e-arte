namespace Pena_e_Arte.Application.Platform.Health;

/// <summary>A failed job: type and method, when, and the exception's type name. Never arguments or messages (PII).</summary>
public record BackgroundJobFailure(string JobType, DateTime? FailedAtUtc, string ExceptionType);

/// <summary>A recurring job as the job storage records it.</summary>
public record RecurringJobInfo(
    string Id,
    string Cron,
    DateTime? LastExecutionUtc,
    string? LastJobState,
    DateTime? NextExecutionUtc,
    DateTime? CreatedAtUtc);

/// <param name="FailedSince">Jobs that failed at or after the asked time, counted over at most
/// <see cref="IBackgroundJobMonitor.MaxFailuresRead"/> failed jobs.</param>
/// <param name="FailedSinceCapped">True when that read was full and its oldest failure is still inside the window, so
/// <paramref name="FailedSince"/> is a lower bound ("500+"), not an exact count.</param>
/// <param name="Servers">Job servers with a recent heartbeat. 0 = nothing runs background jobs.</param>
public record BackgroundJobSnapshot(
    int FailedSince,
    bool FailedSinceCapped,
    int Processing,
    int Enqueued,
    int Scheduled,
    int Servers,
    IReadOnlyList<BackgroundJobFailure> RecentFailures,
    IReadOnlyList<RecurringJobInfo> RecurringJobs);

/// <summary>
/// PB5: what the background-job storage (Hangfire) says, for the admin Health page. Read-only: it never enqueues,
/// retries or deletes anything.
/// </summary>
public interface IBackgroundJobMonitor
{
    public const int MaxFailuresRead = 500;

    /// <summary>Throws when the storage can't be read; the caller shows that as a failed tile.</summary>
    BackgroundJobSnapshot GetSnapshot(DateTime failedSinceUtc, int recentFailures);
}
