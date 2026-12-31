using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Billing;
using Pena_e_Arte.Application.Billing.PokSubscriptions;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Application.Platform.Revenue;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Persistence;

namespace Pena_e_Arte.Infrastructure.Jobs;

/// <summary>
/// The steps around the end of a month paid in cash or by bank transfer (<see cref="UnpaidCashPlan"/>), run by
/// <see cref="SubscriptionLifecycleSweepJob"/> as its rule 6: the email three days before it ends, the one that it ended,
/// the reminder three days later, and the move to the Free plan seven days after the email that it ended was accepted.
/// <para><b>Nothing happens twice, however many runs there are at once.</b> Each email is claimed first with one
/// conditional UPDATE that asks the whole rule again, so a payment recorded a moment earlier sends nothing. The move runs
/// under the studio's subscription row lock and reads the row after taking it, so a payment recorded meanwhile wins. A
/// failed send gives its claim back and the next hour tries again; a run that died while sending the first email is picked
/// up an hour later (<see cref="UnpaidCashPlan.ClaimLapsesAfter"/>).</para>
/// <para>Logs hold studio ids and what happened, never a name, an address or a plan's price.</para>
/// </summary>
public class UnpaidCashPlanSteps(
    AppDbContext db,
    INotificationService notifications,
    IPlanLimitService planLimits,
    IBillingProviderSettings billing,
    TimeProvider clock,
    ILogger<UnpaidCashPlanSteps> logger)
{
    public const string AuditActorRole = "billing-job";

    internal enum StepOutcome
    {
        /// <summary>Paid, excluded, or done by another run since it was read.</summary>
        NothingToDo,
        EmailSent,
        EmailFailed,
        MovedToFree,
    }

    internal Task<StepOutcome> RunAsync(Subscription read, UnpaidCashStep step, CancellationToken ct) => step switch
    {
        UnpaidCashStep.EndsSoon => SendEndsSoonAsync(read, ct),
        UnpaidCashStep.FirstEmail => SendFirstEmailAsync(read, ct),
        UnpaidCashStep.Reminder => SendReminderAsync(read, ct),
        UnpaidCashStep.MoveToFree => MoveToFreeAsync(read, ct),
        _ => Task.FromResult(StepOutcome.NothingToDo),
    };

    private async Task<StepOutcome> SendEndsSoonAsync(Subscription read, CancellationToken ct)
    {
        DateTime now = Now();
        DateTime end = read.CurrentPeriodEnd;

        int claimed = await db.Subscriptions
            .WhereCashPlanEndsSoon(db, now)
            .Where(s => s.Id == read.Id && s.CurrentPeriodEnd == end)
            .ExecuteUpdateAsync(set => set.SetProperty(s => s.CashEndsSoonFor, (DateTime?)end), ct);
        if (claimed == 0)
            return StepOutcome.NothingToDo;

        string endsOn = DateIn(read.Studio, end);
        try
        {
            bool sent = await SendAsync(read.Studio, CashPlanEmails.EndsSoonSubject(PlanName(read), endsOn),
                CashPlanEmails.EndsSoonBody(read.Studio.Name, PlanName(read), endsOn, CanPayByCard(read.Studio)),
                kind: null, now, ct);
            if (!sent) await GiveBackAsync();
            return sent ? StepOutcome.EmailSent : StepOutcome.EmailFailed;
        }
        catch (OperationCanceledException)
        {
            // The app is stopping in the middle of it. Twice is better than never: the claim doesn't lapse by itself here.
            await GiveBackAsync();
            throw;
        }

        Task GiveBackAsync() => db.Subscriptions
            .Where(s => s.Id == read.Id && s.CashEndsSoonFor == end)
            .ExecuteUpdateAsync(set => set.SetProperty(s => s.CashEndsSoonFor, (DateTime?)null), CancellationToken.None);
    }

    private async Task<StepOutcome> SendFirstEmailAsync(Subscription read, CancellationToken ct)
    {
        DateTime now = Now();
        DateTime end = read.CurrentPeriodEnd;
        DateTime claimLapsed = now - UnpaidCashPlan.ClaimLapsesAfter;
        DateTime noticeLapsed = now - UnpaidCashPlan.NoticeLapsesAfter;

        int claimed = await db.Subscriptions
            .WhereUnpaidCashPlanMovesToFree(db, now)
            .Where(s => s.Id == read.Id && s.CurrentPeriodEnd == end
                && (s.CashNoticeFor != end
                    || s.CashNoticeAt <= noticeLapsed
                    || (s.CashNoticeAt == null && (s.CashReminderFor == null || s.CashReminderFor <= claimLapsed))))
            .ExecuteUpdateAsync(set => set
                .SetProperty(s => s.CashNoticeFor, (DateTime?)end)
                .SetProperty(s => s.CashNoticeAt, (DateTime?)null)
                .SetProperty(s => s.CashReminderFor, (DateTime?)now), ct);
        if (claimed == 0)
            return StepOutcome.NothingToDo;

        // The seven days are counted from now: this is the moment the email is handed over.
        string staysUntil = DateIn(read.Studio, UnpaidCashPlan.MovesToFreeOn(read, now));
        bool sent = await SendAsync(read.Studio, CashPlanEmails.MonthEndedSubject(PlanName(read)),
            CashPlanEmails.MonthEndedBody(read.Studio.Name, PlanName(read), DateIn(read.Studio, end), staysUntil, CanPayByCard(read.Studio)),
            NotificationKinds.CashPlanEnded, now, ct);

        // Only this run's own claim: a run that took over a lapsed one keeps it. Not cancellable: the email is out.
        await db.Subscriptions
            .Where(s => s.Id == read.Id && s.CashNoticeFor == end && s.CashNoticeAt == null && s.CashReminderFor == now)
            .ExecuteUpdateAsync(set => set
                .SetProperty(s => s.CashNoticeFor, sent ? end : null)
                .SetProperty(s => s.CashNoticeAt, sent ? now : null)
                .SetProperty(s => s.CashReminderFor, (DateTime?)null), CancellationToken.None);
        return sent ? StepOutcome.EmailSent : StepOutcome.EmailFailed;
    }

    private async Task<StepOutcome> SendReminderAsync(Subscription read, CancellationToken ct)
    {
        DateTime now = Now();
        DateTime end = read.CurrentPeriodEnd;

        int claimed = await db.Subscriptions
            .WhereUnpaidCashPlanMovesToFree(db, now)
            .Where(s => s.Id == read.Id && s.CurrentPeriodEnd == end && s.CashNoticeFor == end && s.CashNoticeAt != null
                && s.CashReminderFor != end)
            .ExecuteUpdateAsync(set => set.SetProperty(s => s.CashReminderFor, (DateTime?)end), ct);
        if (claimed == 0)
            return StepOutcome.NothingToDo;

        string staysUntil = DateIn(read.Studio, UnpaidCashPlan.MovesToFreeOn(read, now));
        bool sent = await SendAsync(read.Studio, CashPlanEmails.ReminderSubject(PlanName(read), staysUntil),
            CashPlanEmails.ReminderBody(read.Studio.Name, PlanName(read), DateIn(read.Studio, end), staysUntil, CanPayByCard(read.Studio)),
            kind: null, now, ct);
        if (!sent)
            await db.Subscriptions
                .Where(s => s.Id == read.Id && s.CashReminderFor == end)
                .ExecuteUpdateAsync(set => set.SetProperty(s => s.CashReminderFor, (DateTime?)null), CancellationToken.None);
        return sent ? StepOutcome.EmailSent : StepOutcome.EmailFailed;
    }

    private async Task<StepOutcome> MoveToFreeAsync(Subscription read, CancellationToken ct)
    {
        Studio studio = read.Studio;
        string previousPlan = PlanName(read);

        await using (IBookingClaim claim = await db.ClaimSubscriptionAsync(read.StudioId, ct))
        {
            // Under the lock: the row as it is now, and only if the whole rule still holds for the end the owner was
            // told about. A payment recorded since moved that end.
            DateTime now = Now();
            Subscription? subscription = await db.Subscriptions
                .WhereUnpaidCashPlanMovesToFree(db, now)
                .FirstOrDefaultAsync(s => s.Id == read.Id && s.CurrentPeriodEnd == read.CurrentPeriodEnd, ct);
            if (subscription is null || UnpaidCashPlan.StepDue(subscription, now) != UnpaidCashStep.MoveToFree)
                return StepOutcome.NothingToDo; // disposing the claim rolls back: it only held the lock

            // As rule 4: the churn names the plan it left, and is recorded even when its MRR reads 0.
            RevenueEventRecorder.Record(db, subscription, MrrRules.Billed(subscription), MrrAmount.None, RevenueEventType.Churn,
                nameof(SubscriptionLifecycleSweepJob), stripeEventId: null, occurredAt: now, recordWhenUnchanged: true);
            db.AuditLogEntries.Add(AuditLogEntry.Create(
                actorUserId: Guid.Empty,
                actorRole: AuditActorRole,
                action: AuditActions.SubscriptionMovedToFreeUnpaid,
                targetType: AuditTargetTypes.Subscription,
                targetId: subscription.StudioId,
                studioId: subscription.StudioId,
                metadata: $$"""{"fromPlanId":"{{subscription.PlanId}}","paidUntil":"{{subscription.CurrentPeriodEnd:yyyy-MM-ddTHH:mm:ssZ}}"}"""));
            FreePlanState.Apply(subscription, await FreePlanState.FindPlanIdAsync(db, ct), now, pokSubscriptionEnded: false);

            await db.SaveChangesAsync(ct);
            await claim.CommitAsync(ct);
        }

        // The move stands whatever becomes of its email.
        PlanUsageSnapshot? usage = await UsageOnFreeAsync(studio.Id, ct);
        await SendAsync(studio, CashPlanEmails.MovedToFreeSubject,
            CashPlanEmails.MovedToFreeBody(studio.Name, previousPlan, usage), kind: null, Now(), ct);
        return StepOutcome.MovedToFree;
    }

    private async Task<PlanUsageSnapshot?> UsageOnFreeAsync(Guid studioId, CancellationToken ct)
    {
        try
        {
            return await planLimits.GetStudioUsageSnapshotAsync(studioId, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Plan usage could not be read for studio {StudioId}; its email leaves out what stops", studioId);
            return null;
        }
    }

    /// <summary>One email to the owner, with its row in the notification log. Never throws for a failed send.</summary>
    private async Task<bool> SendAsync(
        Studio studio, string subject, string body, string? kind, DateTime now, CancellationToken ct)
    {
        bool sent = false;
        if (string.IsNullOrWhiteSpace(studio.OwnerEmail))
        {
            logger.LogWarning("Unpaid plan email for studio {StudioId} not sent: no owner address", studio.Id);
        }
        else
        {
            try
            {
                await notifications.SendEmailAsync(studio.OwnerEmail, subject, body, PlatformContacts.SupportEmail, ct);
                sent = true;
            }
            // An email service that doesn't answer in time cancels too (TaskCanceledException). Only the app's own stop goes on.
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Unpaid plan email for studio {StudioId} failed", studio.Id);
            }
        }

        db.NotificationLogs.Add(new NotificationLog
        {
            StudioId = studio.Id,
            RecipientId = studio.Id,
            RecipientType = NotificationRecipientType.Studio,
            Channel = NotificationChannel.Email,
            Subject = subject,
            Body = body,
            SentAt = now,
            IsSuccess = sent,
            Kind = kind,
        });
        await db.SaveChangesAsync(CancellationToken.None);
        return sent;
    }

    private bool CanPayByCard(Studio studio) => CashPlanEmails.CanPayByCard(billing.Provider, studio.Currency);

    private static string PlanName(Subscription subscription) => subscription.Plan?.Name ?? "paid";

    private static string DateIn(Studio studio, DateTime utc) => PokBillingEmails.FormatDateIn(utc, studio.Timezone);

    /// <summary>Whole seconds, so a claim read back from the database equals the one that was written.</summary>
    private DateTime Now()
    {
        DateTime now = clock.GetUtcNow().UtcDateTime;
        return now.AddTicks(-(now.Ticks % TimeSpan.TicksPerSecond));
    }
}
