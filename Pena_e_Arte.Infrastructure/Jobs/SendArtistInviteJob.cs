using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Persistence;

namespace Pena_e_Arte.Infrastructure.Jobs;

public class SendArtistInviteJob(
    IIdentityService identity,
    INotificationService notifications,
    IEmailRenderer emailRenderer,
    IAppSettings appSettings,
    AppDbContext db,
    ILogger<SendArtistInviteJob> logger)
{
    /// <summary>
    /// Takes ids only and reads the name, address and studio from the artist row. The hangfire_ tables are 3-byte
    /// utf8 (AddHangfireSchema), so a typed name with an emoji in it could not be stored as a job argument: the
    /// enqueue threw after the artist was saved, and no invite was ever queued (30 Nov 2026). Ids also keep the
    /// address and name out of hangfire_job.Arguments.
    /// </summary>
    public async Task SendAsync(Guid artistId, bool isRejoiningArtist = false, CancellationToken ct = default)
    {
        // IgnoreQueryFilters usage #58: a job has no tenant, so the Artist filter would match nothing. Dropping it
        // also drops the soft-delete half, so DeletedAt == null is restored here: an artist removed between the
        // enqueue and this run must not be sent a set-password link.
        InviteRecipient? recipient = await db.Artists
            .IgnoreQueryFilters()
            .Where(a => a.Id == artistId && a.DeletedAt == null)
            .Select(a => new InviteRecipient(a.Email, a.FirstName, a.StudioId))
            .FirstOrDefaultAsync(ct);

        if (recipient is null)
        {
            // Returned, not thrown: a missing row never succeeds on retry, and the retries are for send failures.
            // Ids only (CLAUDE.md rule 3). The studio id is not logged because the filtered read cannot see the
            // row any more; a second unfiltered read just to log it would be a wider usage than #58 allows.
            logger.LogWarning("SendArtistInviteJob {ArtistId}: skipped, the artist no longer exists or was removed", artistId);
            return;
        }

        await SendCoreAsync(recipient.Email, recipient.FirstName, recipient.StudioId, isRejoiningArtist, ct);
    }

    private sealed record InviteRecipient(string Email, string FirstName, Guid StudioId);

    /// <summary>
    /// The pre-30 Nov 2026 signature, kept only so invites already sitting in hangfire_job (queued or waiting on a
    /// retry when this deploys) still resolve: Hangfire binds a stored job by method name and parameter types, and a
    /// missing method fails the job outright. Nothing enqueues it any more. Safe to delete once no job with this
    /// signature remains in hangfire_job.
    /// </summary>
    public Task SendAsync(string email, string firstName, Guid studioId, bool isRejoiningArtist = false, CancellationToken ct = default) =>
        SendCoreAsync(email, firstName, studioId, isRejoiningArtist, ct);

    private async Task SendCoreAsync(string email, string firstName, Guid studioId, bool isRejoiningArtist, CancellationToken ct)
    {
        (_, string? token, _) = await identity.GeneratePasswordResetTokenAsync(email);
        if (token is null)
        {
            // Studio id only: the address is PII (CLAUDE.md rule 3), and this line logged it until 17 Nov 2026.
            logger.LogWarning("SendArtistInviteJob {StudioId}: skipped, could not generate an invite token (user may not exist)", studioId);
            return;
        }

        string studioName = await db.Studios
            .IgnoreQueryFilters()
            .Where(s => s.Id == studioId)
            .Select(s => s.Name)
            .FirstOrDefaultAsync(ct) ?? "your studio";

        string setPasswordUrl = $"{appSettings.BaseUrl}/reset-password" +
            $"?email={Uri.EscapeDataString(email)}" +
            $"&token={Uri.EscapeDataString(token)}";

        string html = emailRenderer.RenderArtistInvite(firstName, studioName, setPasswordUrl, isRejoiningArtist);

        string subject = isRejoiningArtist
            ? $"You've been added to {studioName}"
            : $"You've been invited to {studioName}";

        // Let send failures propagate so Hangfire's automatic-retry policy kicks in —
        // swallowing them here made every failed invite look "succeeded" in the dashboard.
        await notifications.SendEmailAsync(email, subject, html, ct);
        logger.LogInformation("SendArtistInviteJob {StudioId}: invite sent (rejoining: {IsRejoining})", studioId, isRejoiningArtist);
    }
}
