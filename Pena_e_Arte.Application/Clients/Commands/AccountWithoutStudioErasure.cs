using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Common;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Application.Platform.Storage;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Clients.Commands;

/// <summary>
/// Deletes a client's account that belongs to no studio, with everything in it, at once (EXPORT-WITHOUT-STUDIO, Phi,
/// 25 December 2026). The 30 days of <see cref="ClientDataErasure"/> exist so that a studio can take an erasure back; here
/// there is none.
/// <para>What goes, by the person's own user id: booking drafts, chats with the assistant and their pictures, what they sent
/// as a client to us or to a studio, saved pictures, reviews, notification settings and markers, tour and help-search
/// records, and their count in the assistant's monthly limit. <see cref="IIdentityService.DeleteUserAsync"/> takes the
/// login, its sessions and the policy-notice row. A visit in the traffic figures stays without the person. The audit log
/// keeps the id and nothing else. <c>TablesWithAUserIdTests</c> has the fate of every other table.</para>
/// </summary>
internal static class AccountWithoutStudioErasure
{
    internal const string TryLater = "We couldn't delete everything just now. Try again in a few minutes.";

    /// <returns>False when the person is a client of a studio after all: then the login is still there, and the ordinary
    /// erasure is the right one.</returns>
    /// <exception cref="BusinessRuleViolationException">A file couldn't be deleted. Every row is still there, and so is the
    /// login, so the person can try again.</exception>
    public static async Task<bool> TryExecuteAsync(
        IAppDbContext db, IIdentityService identity, IR2Service r2, ILogger logger, Guid userId, CancellationToken ct)
    {
        if (await IsClientSomewhereAsync()) return false;

        // IgnoreQueryFilters: usage #57, everything of one login that is being erased. See architecture.md.
        List<BookingDraft> drafts = await db.BookingDrafts
            .IgnoreQueryFilters()
            .Include(d => d.Attachments)
            .Where(d => d.UserId == userId)
            .ToListAsync(ct);
        List<SupportScreenshot> pictures = await db.SupportScreenshots.Where(s => s.UserId == userId).ToListAsync(ct);
        // Also bug reports and ideas: the person was told that everything goes. What somebody wrote as an artist or an
        // owner belongs to that work, as in the ordinary erasure.
        List<FeedbackReport> reports = await db.FeedbackReports
            .Include(r => r.Messages)
            .Include(r => r.ChatReads)
            .Where(r => r.SubmitterUserId == userId && r.SubmitterRole == ClientRole)
            .ToListAsync(ct);

        List<BookingDraftAttachment> draftPhotos = drafts.SelectMany(d => d.Attachments).ToList();
        List<string?> files =
            [.. draftPhotos.Select(p => p.ImageUrl), .. pictures.Select(p => p.ImageUrl), .. reports.SelectMany(r => r.AttachmentUrls)];
        if (files.Count > 0)
        {
            // Files first: once the rows are gone, nothing says any more which files were theirs.
            HashSet<Guid> removing = [.. draftPhotos.Select(p => p.Id), .. pictures.Select(p => p.Id), .. reports.Select(r => r.Id)];
            IReadOnlySet<string> namedElsewhere = await PersonalFileDeletion.KeysNamedElsewhereAsync(db, r2, removing, ct);
            FileDeletionCounts counts = new();
            bool allGone = await PersonalFileDeletion.TryDeleteAsync(r2, files, namedElsewhere, counts, ct);
            // Counts only: never a key, an address or a name.
            logger.LogInformation(
                "Deleting an account without a studio: {FilesDeleted} file(s) deleted, {FilesKept} kept because another row names them, {FilesFailed} failed",
                counts.Deleted, counts.KeptShared, counts.Failed);
            if (!allGone) throw new BusinessRuleViolationException(TryLater);
        }

        // They may have booked in another tab while the files went.
        if (await IsClientSomewhereAsync()) return false;

        db.BookingDraftAttachments.RemoveRange(draftPhotos);
        db.BookingDrafts.RemoveRange(drafts);
        db.SupportScreenshots.RemoveRange(pictures);
        db.FeedbackReports.RemoveRange(reports);
        db.SupportConversations.RemoveRange(
            await db.SupportConversations.Include(c => c.Messages).Where(c => c.UserId == userId).ToListAsync(ct));
        string assistantPool = $"user:{userId:N}"; // SupportQuota's key for one person
        db.SupportQuotaUsages.RemoveRange(await db.SupportQuotaUsages.Where(q => q.PoolKey == assistantPool).ToListAsync(ct));
        db.SavedPortfolioImages.RemoveRange(await db.SavedPortfolioImages.Where(s => s.UserId == userId).ToListAsync(ct));
        db.Reviews.RemoveRange(await db.Reviews.Where(r => r.AuthorUserId == userId).ToListAsync(ct));
        db.ClientNotificationPreferences.RemoveRange(
            await db.ClientNotificationPreferences.Where(p => p.UserId == userId).ToListAsync(ct));
        db.NotificationSeenMarkers.RemoveRange(await db.NotificationSeenMarkers.Where(m => m.UserId == userId).ToListAsync(ct));
        db.UserOnboardingStates.RemoveRange(await db.UserOnboardingStates.Where(s => s.UserId == userId).ToListAsync(ct));
        // IgnoreQueryFilters: usage #57, as above.
        db.HelpSearchLogs.RemoveRange(
            await db.HelpSearchLogs.IgnoreQueryFilters().Where(l => l.UserId == userId).ToListAsync(ct));
        foreach (TrafficEvent visit in await db.TrafficEvents.Where(e => e.UserId == userId).ToListAsync(ct))
            visit.ForgetUser();
        await db.SaveChangesAsync(ct);

        // The last look: with a studio in between, the login has to stay for the thirty days that studio has.
        if (await IsClientSomewhereAsync()) return false;
        // Last of all: until now they could still sign in and try again.
        await identity.DeleteUserAsync(userId, ct);
        return true;

        async Task<bool> IsClientSomewhereAsync() => (await db.FindAllClientRecordsForUserAsync(userId, ct)).Count > 0;
    }

    private const string ClientRole = "client";
}
