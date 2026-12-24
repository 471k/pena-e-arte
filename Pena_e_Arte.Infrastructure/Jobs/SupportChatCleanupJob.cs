using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Application.Platform.Storage;
using Pena_e_Arte.Application.SupportAssistant;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Infrastructure.Jobs;

/// <summary>
/// Deletes chats with the assistant 7 days after they began (Phi, 24 Dec 2026, D8), with their messages and votes, and
/// the pictures added in the Help window 7 days after they were added. A picture sent to a person has its own copy with the
/// request. The day's figures stay: they hold neither text nor ids. A chat can't be opened any more from the moment it expires; this
/// removes what is left of it.
/// </summary>
[AutomaticRetry(Attempts = 1)]
[DisableConcurrentExecution(timeoutInSeconds: 60)]
public class SupportChatCleanupJob(IAppDbContext db, IR2Service r2, TimeProvider clock, ILogger<SupportChatCleanupJob> logger)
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

        (int pictures, int failed) = await DeleteScreenshotsAsync(now, ct);

        // One line per run, zero included (architecture.md "Jobs: one line per run").
        logger.Log(failed == 0 ? LogLevel.Information : LogLevel.Warning,
            "SupportChatCleanupJob finished: deleted {Chats} chat(s), {Messages} message(s) and {Pictures} picture(s) older than 7 days; " +
            "{PicturesFailed} picture(s) could not be deleted and wait for the next run", chats, messages, pictures, failed);
    }

    /// <summary>The file first, then its row: the row is the only thing that knows where the file is.</summary>
    private async Task<(int Deleted, int Failed)> DeleteScreenshotsAsync(DateTime now, CancellationToken ct)
    {
        int deleted = 0;
        while (true)
        {
            List<SupportScreenshot> batch = await db.SupportScreenshots
                .Where(s => s.ExpiresAt <= now).OrderBy(s => s.ExpiresAt).Take(BatchSize).ToListAsync(ct);
            FileDeletionCounts files = await SupportScreenshots.RemoveAsync(db, r2, batch, ct);
            await db.SaveChangesAsync(ct);
            deleted += batch.Count - files.Failed;
            // Storage doesn't answer: the same rows would come back in the next batch.
            if (files.Failed > 0 || batch.Count < BatchSize) return (deleted, files.Failed);
        }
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
