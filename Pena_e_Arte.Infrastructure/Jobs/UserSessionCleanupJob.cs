using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Persistence;

namespace Pena_e_Arte.Infrastructure.Jobs;

/// <summary>
/// PB3: deletes signed-in-device rows that ended (expired or signed out) more than 30 days ago. They are kept that
/// long so a replaced token presented late is still recognised as reuse, and so "who was signed in last month" can
/// still be answered. A job of its own, not a step of the retention purge: that one is the GDPR record and its
/// one summary line stays about records.
/// </summary>
public class UserSessionCleanupJob(IAppDbContext db, TimeProvider time, ILogger<UserSessionCleanupJob> logger)
{
    public static readonly TimeSpan KeepEndedFor = TimeSpan.FromDays(30);

    public async Task<int> RunAsync(CancellationToken ct = default)
    {
        DateTime cutoff = time.GetUtcNow().UtcDateTime - KeepEndedFor;
        int deleted = await db.UserSessions
            .Where(s => s.ExpiresAt < cutoff || (s.RevokedAt != null && s.RevokedAt < cutoff))
            .ExecuteDeleteAsync(ct);

        // One line per run, zero included (architecture.md "Jobs: one line per run").
        logger.LogInformation(
            "UserSessionCleanupJob finished: deleted {SessionsDeleted} session(s) that ended more than {KeepDays} days ago",
            deleted, (int)KeepEndedFor.TotalDays);
        return deleted;
    }
}
