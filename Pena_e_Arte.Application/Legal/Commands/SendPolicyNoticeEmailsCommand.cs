using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Application.Platform;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Legal.Commands;

/// <summary>
/// Tells every account holder by email, once, before the Privacy Policy changes (PRIVACY-NOTICE, N1 to N9). Run every ten
/// minutes by <c>PolicyNoticeEmailJob</c>; does nothing while <see cref="IPolicyNoticeSettings"/> is switched off.
/// <list type="bullet">
/// <item><b>Slowly.</b> The platform sends through Resend's free plan, 100 emails a day for everyone. At 100 every studio's
/// booking emails stop, so a run stays under <see cref="IPolicyNoticeSettings.MaxEmailsPerDay"/> and stops when the whole
/// platform reaches <see cref="IPolicyNoticeSettings.PlatformDailyCeiling"/>.</item>
/// <item><b>All or nobody.</b> When the days left are too few to reach everyone seven days ahead, nothing goes out.</item>
/// <item><b>Rather twice than not at all.</b> The opposite of <c>SendCampaignJob</c>: a try whose end wasn't recorded is made
/// again.</item>
/// </list>
/// It isn't marketing: no unsubscribe link, and no notification preference applies. Logs ids and counts, never an address.
/// </summary>
public record SendPolicyNoticeEmailsCommand : IRequest<PolicyNoticeRun>;

public enum PolicyNoticeRunOutcome
{
    Off,
    PastDeadline,
    TooLate,
    Ran,
}

/// <param name="Waiting">People who still get a try, after this run.</param>
/// <param name="RoomLeft">Notices that could still go out today.</param>
public record PolicyNoticeRun(PolicyNoticeRunOutcome Outcome, int Sent = 0, int Failed = 0, int Waiting = 0, int RoomLeft = 0);

public class SendPolicyNoticeEmailsValidator : AbstractValidator<SendPolicyNoticeEmailsCommand>
{
    // No input.
}

public class SendPolicyNoticeEmailsHandler(
    IAppDbContext db,
    IIdentityService identity,
    INotificationService notifications,
    IPolicyNoticeSettings settings,
    TimeProvider clock,
    ILogger<SendPolicyNoticeEmailsHandler> logger)
    : IRequestHandler<SendPolicyNoticeEmailsCommand, PolicyNoticeRun>
{
    private const string Key = PolicyNotices.Key;

    /// <summary>Between two emails, like campaigns. Resend allows ten requests a second.</summary>
    private static readonly TimeSpan ThrottleDelay = TimeSpan.FromMilliseconds(200);

    public async Task<PolicyNoticeRun> Handle(SendPolicyNoticeEmailsCommand command, CancellationToken ct)
    {
        if (settings.EffectiveDate is not { } effectiveDate || !settings.EmailsEnabled)
        {
            logger.LogInformation("Policy notice {NoticeKey}: switched off, nothing sent", Key);
            return new PolicyNoticeRun(PolicyNoticeRunOutcome.Off);
        }

        PolicyNoticeSchedule schedule = new(effectiveDate);
        DateTime now = Now();
        if (now >= schedule.EmailDeadlineUtc)
        {
            await WarnAboutUnsentAsync(ct);
            return new PolicyNoticeRun(PolicyNoticeRunOutcome.PastDeadline);
        }

        List<PolicyNoticeReceipt>? receipts = await BringUpToDateAsync(now, ct);
        if (receipts is null)
            return new PolicyNoticeRun(PolicyNoticeRunOutcome.Ran);

        // Nobody has it yet and the days left don't reach everyone: a notice for a part of the people is no notice.
        if (receipts.TrueForAll(r => r.EmailSentAt is null))
        {
            int people = receipts.Count(r => r.EmailState != PolicyNoticeEmailState.NotNeeded);
            DateOnly earliest = PolicyNoticeSchedule.EarliestEffectiveDate(
                people, settings.MaxEmailsPerDay, DateOnly.FromDateTime(now));
            if (earliest > effectiveDate)
            {
                logger.LogWarning(
                    "Policy notice {NoticeKey}: {EffectiveDate} is too early to tell everyone seven days ahead, nothing sent. Earliest date: {EarliestDate}",
                    Key, effectiveDate, earliest);
                return new PolicyNoticeRun(PolicyNoticeRunOutcome.TooLate, Waiting: people);
            }
        }

        int room = await RoomTodayAsync(now, ct);
        List<PolicyNoticeReceipt> due = receipts
            .Where(r => r.IsDue(now))
            .OrderBy(r => r.CreatedAt).ThenBy(r => r.Id)
            .Take(room)
            .ToList();
        (int sent, int failed) = await SendAsync(due, schedule, ct);

        int waiting = receipts.Count(MayStillBeTried);
        logger.LogInformation(
            "Policy notice {NoticeKey}: {Sent} sent, {Failed} failed, {Waiting} waiting, room for {RoomLeft} more today",
            Key, sent, failed, waiting, room - sent);
        return new PolicyNoticeRun(PolicyNoticeRunOutcome.Ran, sent, failed, waiting, room - sent);
    }

    private DateTime Now() => clock.GetUtcNow().UtcDateTime;

    private static bool MayStillBeTried(PolicyNoticeReceipt receipt) => receipt.EmailState switch
    {
        PolicyNoticeEmailState.Pending => true,
        PolicyNoticeEmailState.Sending or PolicyNoticeEmailState.Failed => receipt.Attempts < PolicyNoticeReceipt.MaxAttempts,
        _ => false,
    };

    /// <summary>One row for each open account; an account closed since then needs no email any more. Null when the rows
    /// couldn't be saved.</summary>
    private async Task<List<PolicyNoticeReceipt>?> BringUpToDateAsync(DateTime now, CancellationToken ct)
    {
        HashSet<Guid> open = [.. await identity.GetOpenAccountIdsAsync(ct)];
        List<PolicyNoticeReceipt> receipts = await db.PolicyNoticeReceipts.Where(r => r.NoticeKey == Key).ToListAsync(ct);
        HashSet<Guid> known = [.. receipts.Select(r => r.UserId)];

        foreach (PolicyNoticeReceipt receipt in receipts)
            receipt.FollowAccount(open.Contains(receipt.UserId), now);
        List<PolicyNoticeReceipt> added = open.Where(id => !known.Contains(id))
            .Select(id => PolicyNoticeReceipt.Create(Key, id, needsEmail: true, now))
            .ToList();
        db.PolicyNoticeReceipts.AddRange(added);

        try
        {
            await db.SaveChangesAsync(ct);
            return [.. receipts, .. added];
        }
        catch (DbUpdateException ex)
        {
            // Somebody closed the notice in the app at this moment, and that made their row first (unique index).
            logger.LogWarning("Policy notice {NoticeKey}: the list of people couldn't be saved ({ErrorType}); the next run tries again",
                Key, ex.GetType().Name);
            return null;
        }
    }

    private async Task<int> RoomTodayAsync(DateTime now, CancellationToken ct)
    {
        EmailsToday today = await PlatformEmailVolume.CountTodayAsync(db, now, ct);
        int room = settings.MaxEmailsPerDay - today.PolicyNotices;
        if (settings.PlatformDailyCeiling > 0)
            room = Math.Min(room, settings.PlatformDailyCeiling - today.Total);
        return Math.Max(room, 0);
    }

    private async Task<(int Sent, int Failed)> SendAsync(
        List<PolicyNoticeReceipt> due, PolicyNoticeSchedule schedule, CancellationToken ct)
    {
        string subject = PolicyNotices.Subject(schedule.EffectiveDate);
        string html = PolicyNotices.EmailHtml(schedule.EffectiveDate);
        int sent = 0, failed = 0;
        try
        {
            for (int i = 0; i < due.Count && Now() < schedule.EmailDeadlineUtc; i++)
            {
                if (i > 0)
                    await Task.Delay(ThrottleDelay, ct);
                bool? wentOut = await SendOneAsync(due[i], subject, html, ct);
                if (wentOut is true) sent++;
                else if (wentOut is false) failed++;
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // The server is stopping. An email on its way stays Sending and is tried again after an hour.
        }

        return (sent, failed);
    }

    /// <summary>True: sent. False: the provider failed. Null: not tried.</summary>
    private async Task<bool?> SendOneAsync(PolicyNoticeReceipt receipt, string subject, string html, CancellationToken ct)
    {
        receipt.StartSending(Now());
        if (!await SaveAsync(receipt, ct))
            return null;

        bool sent = false;
        try
        {
            string? address = await identity.GetUserEmailAsync(receipt.UserId, ct);
            if (string.IsNullOrWhiteSpace(address))
            {
                receipt.FollowAccount(isOpen: false, Now());
                await SaveAsync(receipt, CancellationToken.None);
                return null;
            }

            await notifications.SendEmailAsync(address, subject, html, ct);
            sent = true;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            // The type only: a provider's message can repeat the address.
            logger.LogWarning("Policy notice {NoticeKey}: try {Attempt} for user {UserId} failed ({ErrorType})",
                Key, receipt.Attempts, receipt.UserId, ex.GetType().Name);
        }

        if (sent) receipt.MarkSent(Now());
        else receipt.MarkFailed(Now());
        // Not the run's token: an email that went out is written down even while the server stops.
        await SaveAsync(receipt, CancellationToken.None);
        return sent;
    }

    /// <summary>False when the row couldn't be saved: the account was deleted meanwhile, or the database refused.</summary>
    private async Task<bool> SaveAsync(PolicyNoticeReceipt receipt, CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateException ex)
        {
            db.PolicyNoticeReceipts.Entry(receipt).State = EntityState.Detached; // or it fails every later save too
            logger.LogWarning("Policy notice {NoticeKey}: the row of user {UserId} couldn't be saved ({ErrorType})",
                Key, receipt.UserId, ex.GetType().Name);
            return false;
        }
    }

    private async Task WarnAboutUnsentAsync(CancellationToken ct)
    {
        int unsent = await db.PolicyNoticeReceipts.CountAsync(
            r => r.NoticeKey == Key
                && (r.EmailState == PolicyNoticeEmailState.Pending || r.EmailState == PolicyNoticeEmailState.Sending
                    || r.EmailState == PolicyNoticeEmailState.Failed), ct);
        if (unsent > 0)
            logger.LogWarning("Policy notice {NoticeKey}: the last day for emails is over and {Unsent} didn't go out", Key, unsent);
    }
}
