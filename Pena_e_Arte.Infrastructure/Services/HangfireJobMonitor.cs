using Hangfire;
using Hangfire.Storage;
using Hangfire.Storage.Monitoring;
using Pena_e_Arte.Application.Platform.Health;

namespace Pena_e_Arte.Infrastructure.Services;

/// <summary>
/// PB5: <see cref="IBackgroundJobMonitor"/> over Hangfire's monitoring API and its recurring-job list. Read-only.
/// A failed job's arguments, exception message and details are never read into the result: they can carry personal
/// data (an email address in a job argument, a name in an exception message). Only the job's type and method, the time
/// and the exception's type name leave this class.
/// </summary>
public class HangfireJobMonitor(JobStorage storage) : IBackgroundJobMonitor
{
    public BackgroundJobSnapshot GetSnapshot(DateTime failedSinceUtc, int recentFailures)
    {
        IMonitoringApi monitoring = storage.GetMonitoringApi();
        StatisticsDto stats = monitoring.GetStatistics();

        JobList<FailedJobDto> failed = monitoring.FailedJobs(0, IBackgroundJobMonitor.MaxFailuresRead);
        List<BackgroundJobFailure> failures = failed
            .Select(pair => new BackgroundJobFailure(JobType(pair.Value), ToUtc(pair.Value?.FailedAt), ExceptionType(pair.Value?.ExceptionType)))
            .OrderByDescending(f => f.FailedAtUtc ?? DateTime.MinValue)
            .ToList();
        int failedSince = failures.Count(f => f.FailedAtUtc is not null && f.FailedAtUtc.Value >= failedSinceUtc);

        int servers = monitoring.Servers().Count;

        List<RecurringJobInfo> recurring;
        using (IStorageConnection connection = storage.GetConnection())
        {
            recurring = connection.GetRecurringJobs()
                .Select(r => new RecurringJobInfo(
                    r.Id, r.Cron, ToUtc(r.LastExecution), r.LastJobState, ToUtc(r.NextExecution), ToUtc(r.CreatedAt)))
                .OrderBy(r => r.Id, StringComparer.Ordinal)
                .ToList();
        }

        return new BackgroundJobSnapshot(
            failedSince,
            CountIsCapped(failed.Count, failures.LastOrDefault()?.FailedAtUtc, failedSinceUtc),
            ToInt(stats.Processing),
            ToInt(stats.Enqueued),
            ToInt(stats.Scheduled),
            servers,
            failures.Take(recentFailures).ToList(),
            recurring);
    }

    /// <summary>"SendCampaignJob.RunAsync"; the job's type and method only, never its arguments.</summary>
    /// <summary>
    /// RUN8 Phase 12: the 24-hour count is only a lower bound when the read was full (<see
    /// cref="IBackgroundJobMonitor.MaxFailuresRead"/> failures) and even the oldest one read is still inside the window:
    /// older failures past the read may be inside it too. When the oldest read is older than the window, every failure
    /// inside it was read and the count is exact.
    /// </summary>
    internal static bool CountIsCapped(int read, DateTime? oldestReadUtc, DateTime failedSinceUtc) =>
        read >= IBackgroundJobMonitor.MaxFailuresRead && (oldestReadUtc is null || oldestReadUtc.Value >= failedSinceUtc);

    internal static string JobType(FailedJobDto? dto)
    {
        if (dto?.Job is null) return dto?.LoadException is null ? "Unknown job" : "Unknown job (type not found)";
        return $"{dto.Job.Type.Name}.{dto.Job.Method.Name}";
    }

    /// <summary>The exception type's short name ("MySqlException"); the message is never read.</summary>
    internal static string ExceptionType(string? fullName)
    {
        if (string.IsNullOrWhiteSpace(fullName)) return "Unknown";
        int dot = fullName.LastIndexOf('.');
        return dot >= 0 && dot < fullName.Length - 1 ? fullName[(dot + 1)..] : fullName;
    }

    // Hangfire returns UTC times, sometimes with Kind Unspecified (MySQL storage).
    private static DateTime? ToUtc(DateTime? value) =>
        value is null ? null : DateTime.SpecifyKind(value.Value, DateTimeKind.Utc);

    private static int ToInt(long value) => value > int.MaxValue ? int.MaxValue : (int)value;
}
