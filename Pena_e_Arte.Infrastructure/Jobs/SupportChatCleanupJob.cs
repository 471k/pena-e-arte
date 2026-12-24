using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Persistence;

namespace Pena_e_Arte.Infrastructure.Jobs;

/// <summary>
/// Deletes chats with the assistant 7 days after they began (Phi, 24 Dec 2026, D8), with their messages and votes. The
/// day's figures stay: they hold neither text nor ids. A chat can't be opened any more from the moment it expires; this
/// removes what is left of it.
/// </summary>
[AutomaticRetry(Attempts = 1)]
[DisableConcurrentExecution(timeoutInSeconds: 60)]
public class SupportChatCleanupJob(IAppDbContext db, TimeProvider clock, ILogger<SupportChatCleanupJob> logger)
{
    public const int BatchSize = 500;

    public async Task RunAsync(CancellationToken ct = default)
    {
        DateTime now = clock.GetUtcNow().UtcDateTime;

        int messages = await DeleteAsync(
            db.SupportMessages.Where(m => m.ExpiresAt <= now).Select(m => m.Id),
            ids => db.SupportMessages.Where(m => ids.Contains(m.Id)).ExecuteDeleteAsync(ct), ct);
        // Messages younger than their chat's end go with it (cascade).
        int chats = await DeleteAsync(
            db.SupportConversations.Where(c => c.ExpiresAt <= now).Select(c => c.Id),
            ids => db.SupportConversations.Where(c => ids.Contains(c.Id)).ExecuteDeleteAsync(ct), ct);

        // One line per run, zero included (architecture.md "Jobs: one line per run").
        logger.LogInformation("SupportChatCleanupJob finished: deleted {Chats} chat(s) and {Messages} message(s) older than 7 days",
            chats, messages);
    }

    /// <summary>In small steps, so no statement holds many rows for long.</summary>
    private static async Task<int> DeleteAsync(IQueryable<Guid> expired, Func<List<Guid>, Task<int>> delete, CancellationToken ct)
    {
        int total = 0;
        while (true)
        {
            List<Guid> batch = await expired.Take(BatchSize).ToListAsync(ct);
            if (batch.Count == 0) return total;
            total += await delete(batch);
        }
    }
}
