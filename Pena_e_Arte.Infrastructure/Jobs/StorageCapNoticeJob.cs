using System.Net;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Infrastructure.Jobs;

/// <summary>
/// E9 gap 1 (9 Dec 2026): a client or guest got an upload URL although the studio is over its plan's storage limit
/// (clients are never blocked; ClientUploadStorageCap). This emails the owner, at most once per UTC day per studio.
/// <para>The once-a-day key is a successful Email NotificationLog row to the studio (RecipientType Studio) whose Subject
/// is <see cref="Subject"/>, the same pattern as BookingCapNotifier's once-a-month notice. A failed send writes
/// IsSuccess false, so the next client upload over the cap tries again. NotificationLogs carry the tenant filter, so the
/// studio is set as the tenant for this run (as SendCampaignJob does) and cleared at the end: no IgnoreQueryFilters.</para>
/// <para>One run at a time (<see cref="DisableConcurrentExecutionAttribute"/>, a Hangfire storage lock): a guest
/// picks several photos at once, and each upload URL enqueues this job, so without the lock two runs could both find no
/// row and both send. No retries: a failed send is recorded and retried by the next upload, never by Hangfire.</para>
/// </summary>
[AutomaticRetry(Attempts = 0)]
public class StorageCapNoticeJob(
    IAppDbContext db,
    INotificationService notifications,
    IAppSettings appSettings,
    ICurrentTenant tenant,
    TimeProvider clock,
    ILogger<StorageCapNoticeJob> logger)
{
    /// <summary>Also the once-a-day key: change it and every over-cap studio is emailed again that day.</summary>
    public const string Subject = "Your studio is over its storage limit";

    [DisableConcurrentExecution(timeoutInSeconds: 60)]
    public async Task SendAsync(Guid studioId, CancellationToken ct = default)
    {
        tenant.SetTenant(studioId);
        try
        {
            await SendForTenantAsync(studioId, ct);
        }
        finally
        {
            tenant.ClearTenant();
        }
    }

    private async Task SendForTenantAsync(Guid studioId, CancellationToken ct)
    {
        DateTime now = clock.GetUtcNow().UtcDateTime;
        DateTime dayStart = now.Date;

        // The tenant filter (set above) scopes this to the studio; the StudioId test restates it.
        bool alreadySent = await db.NotificationLogs
            .AnyAsync(n => n.StudioId == studioId
                           && n.Channel == NotificationChannel.Email
                           && n.RecipientType == NotificationRecipientType.Studio
                           && n.Subject == Subject
                           // SentAt (from the injected clock), not CreatedAt: as BookingCapNotifier.
                           && n.IsSuccess && (n.SentAt ?? n.CreatedAt) >= dayStart, ct);
        if (alreadySent)
        {
            logger.LogInformation("StorageCapNoticeJob {StudioId}: skipped, already sent today", studioId);
            return;
        }

        // Studios carry no tenant filter; read by id.
        OwnerContact? owner = await db.Studios
            .Where(s => s.Id == studioId)
            .Select(s => new OwnerContact(s.Name, s.OwnerEmail))
            .FirstOrDefaultAsync(ct);
        if (owner is null || string.IsNullOrWhiteSpace(owner.OwnerEmail))
        {
            logger.LogWarning("StorageCapNoticeJob {StudioId}: not sent, no owner email", studioId);
            return;
        }

        string body = BuildBody(owner.Name, $"{appSettings.BaseUrl}/billing");
        bool sent = true;
        try
        {
            await notifications.SendEmailAsync(owner.OwnerEmail, Subject, body, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            sent = false;
            logger.LogWarning(ex, "StorageCapNoticeJob {StudioId}: email failed", studioId);
        }

        db.NotificationLogs.Add(new NotificationLog
        {
            StudioId = studioId,
            RecipientId = studioId,
            RecipientType = NotificationRecipientType.Studio,
            Channel = NotificationChannel.Email,
            Subject = Subject,
            Body = body,
            SentAt = now,
            IsSuccess = sent,
        });
        await db.SaveChangesAsync(ct);

        if (sent)
            logger.LogInformation("StorageCapNoticeJob {StudioId}: sent", studioId);
    }

    private sealed record OwnerContact(string Name, string? OwnerEmail);

    private static string BuildBody(string studioName, string billingUrl) =>
        $"""
        <!DOCTYPE html>
        <html>
        <body style="font-family:sans-serif;color:#222;max-width:600px;margin:auto">
          <h2 style="color:#1a1a1a">You're over your storage limit</h2>
          <p>{WebUtility.HtmlEncode(studioName)} is using more storage than its plan includes.</p>
          <p>Clients can still book with photos, but you can't upload new files until you free space or upgrade.</p>
          <p><a href="{WebUtility.HtmlEncode(billingUrl)}">Manage your plan</a></p>
        </body>
        </html>
        """;
}
