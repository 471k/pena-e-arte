using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Appointments;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Infrastructure.Services;

/// <summary>
/// <see cref="IBookingCapNotifier"/> (W4). Reads by explicit studioId (IgnoreQueryFilters + StudioId: the guest
/// booking path runs anonymous, architecture.md IgnoreQueryFilters table, "BookingCapNotifier"); Subscriptions and
/// Studios carry no tenant filter. The once-a-month key is a successful Email NotificationLog row to the studio
/// (RecipientType Studio, the type every owner-addressed studio email uses) whose Subject is <see cref="Subject"/>
/// (or, until 1 Jan 2027, <see cref="LegacySubject"/>); a failed send writes IsSuccess false, so the next over-cap
/// booking tries again.
/// </summary>
public class BookingCapNotifier(
    IAppDbContext db,
    INotificationService notifications,
    IAppSettings appSettings,
    TimeProvider clock,
    ILogger<BookingCapNotifier> logger) : IBookingCapNotifier
{
    /// <summary>Marketing's K1 (PR-K, 6 Dec 2026). Also the once-a-month key: change it and every over-cap studio is
    /// emailed again that month, unless the old subject is still matched (see <see cref="LegacySubject"/>).</summary>
    public const string Subject = "Your studio is getting more bookings than your plan covers";

    /// <summary>The subject before PR-K (W4's placeholder). Still matched by the once-a-month check so a studio already
    /// told in December 2026 isn't emailed again this month. Remove on or after 1 Jan 2027: from then on no row with
    /// it can fall inside the current month.</summary>
    public const string LegacySubject = "Your studio has more booking requests than the Free plan includes";

    public async Task NotifyIfOverCapAsync(Guid studioId, CancellationToken ct = default)
    {
        try
        {
            await NotifyAsync(studioId, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // R6: the booking is already saved; the owner nudge is best effort.
            logger.LogError(ex, "Booking cap notice failed for studio {StudioId}; the booking stands", studioId);
        }
    }

    private async Task NotifyAsync(Guid studioId, CancellationToken ct)
    {
        int? cap = await db.Subscriptions
            .AsNoTracking()
            .Where(s => s.StudioId == studioId)
            .Select(s => s.Plan != null ? s.Plan.MaxAppointmentsPerMonth : null)
            .FirstOrDefaultAsync(ct);
        if (cap is not int max) return; // no plan (trial) or no cap: nothing to tell

        DateTime now = clock.GetUtcNow().UtcDateTime;
        DateTime monthStart = new(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);

        // Same rule as PlanLimitService's AppointmentsPerMonth count.
        // IgnoreQueryFilters approved: BookingCapNotifier, explicit studioId (guest bookings are anonymous).
        int count = await db.Appointments.IgnoreQueryFilters()
            .Where(a => a.StudioId == studioId && a.DeletedAt == null && a.CreatedAt >= monthStart)
            .CountAsync(ct);
        if (count <= max) return;

        // IgnoreQueryFilters approved: BookingCapNotifier, explicit studioId.
        bool alreadySent = await db.NotificationLogs.IgnoreQueryFilters()
            .AnyAsync(n => n.StudioId == studioId && n.DeletedAt == null
                           && n.Channel == NotificationChannel.Email
                           && n.RecipientType == NotificationRecipientType.Studio
                           && (n.Subject == Subject || n.Subject == LegacySubject)
                           // SentAt (written from the injected clock below), not TenantEntity.CreatedAt (wall clock):
                           // under a faked or skewed clock the two disagree (Clock sweep, 6 Dec). Older rows without
                           // SentAt fall back to CreatedAt.
                           && n.IsSuccess && (n.SentAt ?? n.CreatedAt) >= monthStart, ct);
        if (alreadySent) return;

        OwnerContact? owner = await db.Studios
            .Where(s => s.Id == studioId)
            .Select(s => new OwnerContact(s.Name, s.OwnerEmail))
            .FirstOrDefaultAsync(ct);
        if (owner is null || string.IsNullOrWhiteSpace(owner.OwnerEmail))
        {
            logger.LogWarning("Booking cap notice for studio {StudioId} not sent: no owner email", studioId);
            return;
        }

        string body = BuildBody(owner.Name, count, max, $"{appSettings.BaseUrl}/billing");
        bool sent = true;
        try
        {
            await notifications.SendEmailAsync(owner.OwnerEmail, Subject, body, ct);
        }
        catch (Exception ex)
        {
            sent = false;
            logger.LogWarning(ex, "Booking cap notice email failed for studio {StudioId}", studioId);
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
            logger.LogInformation("Booking cap notice sent for studio {StudioId} ({Count} of {Max} this month)",
                studioId, count, max);
    }

    private sealed record OwnerContact(string Name, string? OwnerEmail);

    // Marketing's K2 (unchanged) and K3 (PR-K, 6 Dec 2026).
    private static string BuildBody(string studioName, int count, int max, string billingUrl) =>
        $"""
        <!DOCTYPE html>
        <html>
        <body style="font-family:sans-serif;color:#222;max-width:600px;margin:auto">
          <h2 style="color:#1a1a1a">Your clients are booking more than your plan includes</h2>
          <p>{WebUtility.HtmlEncode(studioName)} received {count} booking requests this month. Your plan includes {max} a month.</p>
          <p>Every request came through: clients can still book, and nobody was turned away.
             Appointments your team adds stop at {max} until next month.</p>
          <p><a href="{WebUtility.HtmlEncode(billingUrl)}">Upgrade your plan</a> for unlimited bookings.</p>
        </body>
        </html>
        """;
}
