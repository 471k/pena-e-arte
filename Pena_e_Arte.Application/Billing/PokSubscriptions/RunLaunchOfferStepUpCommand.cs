using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Domain.Money;

namespace Pena_e_Arte.Application.Billing.PokSubscriptions;

/// <summary>S5b: <c>LaunchOffer:StepUpEnabled</c>. Off (the default in every environment): the step-up job does
/// nothing at all.</summary>
public interface ILaunchOfferStepUpSwitch
{
    bool Enabled { get; }
}

/// <summary>S5b: the dates of the step-up, in one place for the job and the tests.</summary>
public static class LaunchOfferStepUpRules
{
    /// <summary>The move is scheduled at most this many days before the renewal it applies to (the offer subscription
    /// is set to end at that period end; until then the owner can still cancel the plan the usual way).</summary>
    public const int ScheduleAheadDays = 7;

    /// <summary>RUN8 S5B-30: published Terms §6 promise notice "at least 30 days before any price change takes effect".</summary>
    public const int MinimumNoticeDays = 30;

    /// <summary>
    /// <b>The minimum notice, in Europe/Tirane</b> (the zone the offer's end is computed in, <see cref="LaunchOfferEnd"/>):
    /// the <b>later</b> of (a) one calendar month (the same local day and time one month after the notice was sent; a day
    /// that month doesn't have rolls to the 1st of the month after, the same rule as the offer's end) and (b)
    /// <see cref="MinimumNoticeDays"/> whole days (30 × 24 hours) after the notice (RUN8 S5B-30, Terms §6: "at least 30
    /// days"). A notice on 1 Feb therefore allows 3 Mar, not 1 Mar (28 days); one on 8 Jan still allows 8 Feb (31 days).
    /// The 30 days are counted in elapsed time, not local clock time, so a spring clock change never makes them 23 hours
    /// short; across it the move lands an hour later on the local clock.
    /// </summary>
    public static DateTime EarliestMove(DateTime noticeSentAtUtc)
    {
        TimeZoneInfo tirane = TimeZoneInfo.FindSystemTimeZoneById(LaunchOfferEnd.TiraneTimeZoneId);
        DateTime local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(noticeSentAtUtc, DateTimeKind.Utc), tirane);
        DateTime firstOfNextMonth = new DateTime(local.Year, local.Month, 1, 0, 0, 0, DateTimeKind.Unspecified).AddMonths(1);
        int daysInNextMonth = DateTime.DaysInMonth(firstOfNextMonth.Year, firstOfNextMonth.Month);
        DateTime day = local.Day <= daysInNextMonth
            ? new DateTime(firstOfNextMonth.Year, firstOfNextMonth.Month, local.Day, 0, 0, 0, DateTimeKind.Unspecified)
            : firstOfNextMonth.AddMonths(1);
        DateTime target = day.Add(local.TimeOfDay);
        if (tirane.IsInvalidTime(target))
            target = target.AddHours(1); // inside the spring gap: the first instant after it
        DateTime oneMonthUtc = TimeZoneInfo.ConvertTimeToUtc(target, tirane);
        DateTime thirtyDaysUtc = DateTime.SpecifyKind(noticeSentAtUtc, DateTimeKind.Utc).AddDays(MinimumNoticeDays);
        return thirtyDaysUtc > oneMonthUtc ? thirtyDaysUtc : oneMonthUtc;
    }

    /// <summary>RUN16: the first renewal on or after <paramref name="earliest"/>, counted on from the current period's
    /// end in whole periods (months from that end, so a 31st doesn't drift). Null when none is within 10 years.</summary>
    public static DateTime? RenewalOnOrAfter(DateTime currentPeriodEnd, BillingInterval interval, DateTime earliest)
    {
        for (int periods = 0; periods <= 120; periods++)
        {
            DateTime renewal = interval == BillingInterval.Yearly ? currentPeriodEnd.AddYears(periods) : currentPeriodEnd.AddMonths(periods);
            if (renewal >= earliest)
                return renewal;
        }

        return null;
    }

    /// <summary>RUN16: the move waits for the minimum notice and for the start (Europe/Tirane) of the day the notice
    /// names, so the standard price is never charged before the day the studio was told.</summary>
    public static DateTime NotBefore(DateTime earliest, DateTime renewalUtc)
    {
        TimeZoneInfo tirane = TimeZoneInfo.FindSystemTimeZoneById(LaunchOfferEnd.TiraneTimeZoneId);
        DateTime localDay = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(renewalUtc, DateTimeKind.Utc), tirane).Date;
        DateTime dayStartUtc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(localDay, DateTimeKind.Unspecified), tirane);
        return dayStartUtc > earliest ? dayStartUtc : earliest;
    }
}

public sealed record LaunchOfferStepUpRun(int Notified, int Scheduled, int Closed);

/// <summary>
/// S5b: launch-offer subscribers move to the standard price of their plan. Hourly, from <c>LaunchOfferStepUpJob</c>.
/// <para><b>Does nothing at all</b> (no notice, no row, no call to POK, one log line) while
/// <see cref="ILaunchOfferStepUpSwitch"/> is off, while <c>LaunchOffer:EndsAtUtc</c> is unset, and before that instant.</para>
/// <para>After the offer's end, three passes, each per studio under its subscription lock and safe to repeat:</para>
/// <list type="number">
/// <item><b>Notice.</b> One email per subscriber still paying an offer price, recorded in <see cref="LaunchOfferStepUp"/>
/// (one row per subscription). <see cref="LaunchOfferStepUp.NoticeSentAt"/> is set only after the email was sent; a
/// send that failed is tried again next run.</item>
/// <item><b>Schedule.</b> Never for a renewal before <see cref="LaunchOfferStepUp.NotBefore"/>
/// (<see cref="LaunchOfferStepUpRules.EarliestMove"/>: the later of one calendar month and 30 days after the notice). A notice that went out
/// late delays the move to a later renewal; it is never skipped. Within
/// <see cref="LaunchOfferStepUpRules.ScheduleAheadDays"/> days of the first renewal on or after that instant, the
/// offer subscription is set to end at its period end with the same plan pending (the existing downgrade machinery,
/// which emails the owner), and, when the saved-card route is on, a <see cref="PokPeriodEndCharge"/> is stored for the
/// standard price. Not moved: a studio that cancelled, is past due (it waits), or is no longer on the notified offer
/// subscription (it already pays another price).</item>
/// <item><b>Close.</b> The row ends as moved (the studio pays the standard price) or fell back.</item>
/// </list>
/// <para><b>If the saved card can't be charged, or that route is off:</b> the offer subscription has ended, so the
/// studio is on the Free plan with its plan waiting, Billing shows "Confirm with your card" at the standard price, and
/// an email says so. It is never left on the offer price and never dropped silently.</para>
/// <para>Platform scope: no tenant query filter on these tables. Logs ids only (POK ids by prefix).</para>
/// </summary>
public record RunLaunchOfferStepUpCommand : IRequest<LaunchOfferStepUpRun?>;

public class RunLaunchOfferStepUpValidator : AbstractValidator<RunLaunchOfferStepUpCommand>
{
    // No input.
}

public class RunLaunchOfferStepUpHandler(
    IAppDbContext db,
    ILaunchOfferStepUpSwitch stepUp,
    ILaunchOffer launchOffer,
    ISavedCardPlanChange savedCard,
    PokCancellation cancellation,
    INotificationService notifications,
    TimeProvider clock,
    ILogger<RunLaunchOfferStepUpHandler> logger)
    : IRequestHandler<RunLaunchOfferStepUpCommand, LaunchOfferStepUpRun?>
{
    public const string Source = "LaunchOfferStepUp";

    public async Task<LaunchOfferStepUpRun?> Handle(RunLaunchOfferStepUpCommand command, CancellationToken ct)
    {
        if (!stepUp.Enabled)
        {
            logger.LogInformation("Launch-offer step-up: switched off (LaunchOffer:StepUpEnabled), nothing done");
            return null;
        }

        DateTime now = clock.GetUtcNow().UtcDateTime;
        if (launchOffer.EndsAtUtc is not { } endsAt || now < endsAt)
        {
            logger.LogInformation("Launch-offer step-up: the offer has no end date or has not ended, nothing done");
            return null;
        }

        int notified = 0, scheduled = 0, closed = 0;

        List<Guid> offerRows = await db.PokSubscriptionPlans.AsNoTracking()
            .Where(p => p.IsLaunchOffer).Select(p => p.Id).ToListAsync(ct);
        List<Guid> onOffer = await db.Subscriptions.AsNoTracking()
            .Where(s => s.Status == SubscriptionStatus.Active && s.PokSubscriptionId != null && !s.CancelAtPeriodEnd
                && s.PokSubscriptionPlanId != null && offerRows.Contains(s.PokSubscriptionPlanId.Value))
            .Select(s => s.StudioId)
            .ToListAsync(ct);
        foreach (Guid studioId in onOffer)
            notified += await GuardedAsync(studioId, "notice", () => NotifyAsync(studioId, ct)) ? 1 : 0;

        List<Guid> waiting = await db.LaunchOfferStepUps.AsNoTracking()
            .Where(s => s.State == LaunchOfferStepUpState.Notified).Select(s => s.StudioId).ToListAsync(ct);
        foreach (Guid studioId in waiting)
            scheduled += await GuardedAsync(studioId, "schedule", () => ScheduleAsync(studioId, ct)) ? 1 : 0;

        List<Guid> open = await db.LaunchOfferStepUps.AsNoTracking()
            .Where(s => s.State == LaunchOfferStepUpState.Scheduled || s.State == LaunchOfferStepUpState.FellBack)
            .Select(s => s.StudioId).ToListAsync(ct);
        foreach (Guid studioId in open)
            closed += await GuardedAsync(studioId, "close", () => CloseAsync(studioId, ct)) ? 1 : 0;

        logger.LogInformation("Launch-offer step-up: {Notified} notified, {Scheduled} scheduled, {Closed} closed",
            notified, scheduled, closed);
        return new LaunchOfferStepUpRun(notified, scheduled, closed);
    }

    /// <summary>One studio's failure never stops the others; its row is read again next run.</summary>
    private async Task<bool> GuardedAsync(Guid studioId, string pass, Func<Task<bool>> work)
    {
        try
        {
            return await work();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError("Launch-offer step-up ({Pass}) failed for studio {StudioId} ({ErrorType}); left for the next run",
                pass, studioId, ex.GetType().Name);
            return false;
        }
    }

    // ── 1. notice ────────────────────────────────────────────────────────────────────────────────────────────

    private async Task<bool> NotifyAsync(Guid studioId, CancellationToken ct)
    {
        await using IBookingClaim claim = await db.ClaimSubscriptionAsync(studioId, ct);

        Subscription? subscription = await db.Subscriptions.Include(s => s.Studio).FirstOrDefaultAsync(s => s.StudioId == studioId, ct);
        if (subscription is not { Status: SubscriptionStatus.Active, PokSubscriptionId: not null, PokMerchantId: not null, CancelAtPeriodEnd: false }
            || subscription.PokSubscriptionPlanId is not { } offerRowId)
            return false;

        PokSubscriptionPlan? offer = await db.PokSubscriptionPlans.AsNoTracking().FirstOrDefaultAsync(p => p.Id == offerRowId, ct);
        if (offer is not { IsLaunchOffer: true } || !PokSubscriptionSync.IsBilledOn(subscription, offer))
            return false; // not paying an offer price: nothing to step up

        LaunchOfferStepUp? row = await db.LaunchOfferStepUps.FirstOrDefaultAsync(s => s.SubscriptionId == subscription.Id, ct);
        if (row is not null && (row.State != LaunchOfferStepUpState.Pending || row.PokSubscriptionId != subscription.PokSubscriptionId))
            return false; // noticed already (or closed): once per subscription

        PokSubscriptionPlan? standard = await StandardRowAsync(offer, subscription.PokMerchantId, ct);
        if (standard is null)
        {
            logger.LogError("Launch-offer step-up: no active standard POK plan row for studio {StudioId} (plan {PlanId}, {Interval}); no notice sent",
                studioId, offer.PlanId, offer.BillingInterval);
            return false;
        }

        // RUN16: the approved notice (counsel 3.2) says the standard price is charged to the card and nothing needs doing.
        // That is true only when the saved-card charge applies at the move; otherwise the studio would move to the Free
        // plan and have to confirm. No approved notice exists for that case, so none is sent and nothing moves.
        if (!PokPeriodEndCharger.Applies(savedCard.Enabled, subscription.PokMerchantId, standard))
        {
            logger.LogWarning("Launch-offer step-up: the saved-card charge does not apply for studio {StudioId}; the approved notice would not be true, so none is sent and the offer price stays",
                studioId);
            return false;
        }

        DateTime now = clock.GetUtcNow().UtcDateTime;
        DateTime earliest = LaunchOfferStepUpRules.EarliestMove(now);
        if (LaunchOfferStepUpRules.RenewalOnOrAfter(subscription.CurrentPeriodEnd, offer.BillingInterval, earliest) is not { } renewal)
        {
            logger.LogError("Launch-offer step-up: no renewal date for studio {StudioId} within reach; no notice sent", studioId);
            return false;
        }

        if (row is null)
        {
            row = new LaunchOfferStepUp
            {
                SubscriptionId = subscription.Id,
                StudioId = studioId,
                PokSubscriptionId = subscription.PokSubscriptionId,
                OfferPokSubscriptionPlanId = offer.Id,
                CreatedAt = now,
            };
            db.LaunchOfferStepUps.Add(row);
        }

        // The price the notice names is the stored plan price, and the move later charges exactly this.
        row.StandardPokSubscriptionPlanId = standard.Id;
        row.StandardAmount = standard.Amount;
        row.Currency = standard.Currency;

        // The notice names a day; the move never happens at a renewal before that day starts, nor before the minimum
        // notice (a renewal that lands earlier than predicted keeps the offer price one more period).
        DateTime notBefore = LaunchOfferStepUpRules.NotBefore(earliest, renewal);
        string renewalDay = PokBillingEmails.FormatDateIn(renewal, LaunchOfferEnd.TiraneTimeZoneId);
        string plan = PokPlanCatalog.TierName(offer.PlanId) ?? "current";
        string subject = PokBillingEmails.LaunchOfferStepUpNoticeSubject(renewalDay);
        await PokBillingEmails.SendAsync(db, notifications, subscription.Studio, subject,
            PokBillingEmails.LaunchOfferStepUpNoticeBody(subscription.Studio.Name, plan,
                MoneyText.Format(offer.Amount, offer.Currency), MoneyText.Format(standard.Amount, standard.Currency),
                offer.BillingInterval, renewalDay),
            now, logger, "launch-offer-step-up-notice", ct);
        bool sent = db.NotificationLogs.Local.Any(n => n.StudioId == studioId && n.Subject == subject && n.SentAt == now && n.IsSuccess);
        if (sent)
        {
            // Only a notice that was really sent starts the month.
            row.NoticeSentAt = now;
            row.NotBefore = notBefore;
            row.State = LaunchOfferStepUpState.Notified;
        }

        await db.SaveChangesAsync(ct);
        await claim.CommitAsync(ct);
        if (sent)
            logger.LogInformation("Launch-offer step-up: notice sent to studio {StudioId}; no move before {NotBefore:o}", studioId, notBefore);
        return sent;
    }

    private async Task<PokSubscriptionPlan?> StandardRowAsync(PokSubscriptionPlan offer, string merchant, CancellationToken ct) =>
        await db.PokSubscriptionPlans.AsNoTracking()
            .Where(p => p.PokMerchantId == merchant && p.PlanId == offer.PlanId && p.BillingInterval == offer.BillingInterval
                && p.Currency == offer.Currency && !p.IsLaunchOffer && !p.IsFounding && p.IsActive)
            .OrderBy(p => p.CreatedAt)
            .FirstOrDefaultAsync(ct);

    // ── 2. schedule ──────────────────────────────────────────────────────────────────────────────────────────

    private sealed record ScheduleDecision(
        PokSubscriptionPlan Offer, PokSubscriptionPlan Standard, bool Automatic, bool EndingForStepUp, Subscription Subscription,
        DateTime? PriorEndRequest);

    private async Task<bool> ScheduleAsync(Guid studioId, CancellationToken ct)
    {
        ScheduleDecision? decision = await DecideScheduleAsync(studioId, ct);
        if (decision is null)
            return false;

        if (!decision.EndingForStepUp)
        {
            // The existing downgrade machinery: POK ends the offer subscription at its period end, the same plan is
            // stored as pending, and the owner is emailed. Never cancelled now: the paid period runs to its end.
            // #596 (e): outside this job's lock, so the sync's change is committed before its email is sent; and the
            // request was marked first (EndRequestedAt), so POK's later event is read as the step-up, not as a
            // cancellation, if the save after POK's answer fails.
            PokChargeNotice notice = new(PokPeriodEndChargeKind.StepUp, decision.Standard.Amount, decision.Standard.Currency, decision.Automatic);
            try
            {
                await cancellation.CancelAsync(new PokBilledSubscription(decision.Subscription, true), atPeriodEnd: true, Source, ct,
                    new PokScheduledChange(decision.Offer.PlanId, decision.Offer.BillingInterval, notice));
            }
            catch (Exception ex) when (ex is ConflictException or ServiceUnavailableException)
            {
                logger.LogWarning("Launch-offer step-up: POK did not schedule the end of the offer subscription of studio {StudioId} ({ErrorType}); tried again next run",
                    studioId, ex.GetType().Name);
                if (decision.PriorEndRequest is null)
                    await ClearEndRequestAsync(studioId, ct);
                return false;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // #596 (e): the rare case. POK may have accepted the end, and the save that records it here failed.
                // No email was sent (the sync sends after its commit). The request stays marked: POK's event, or the
                // next run, stores the plan as pending and sends the step-up's email, never the Free one.
                ForgetUnsavedChanges();
                logger.LogError("Launch-offer step-up: the end of the offer subscription of studio {StudioId}, subscription {SubscriptionId}, was asked of POK but not recorded here ({ErrorType}); no email sent, POK's event or the next run finishes it",
                    studioId, decision.Subscription.Id, ex.GetType().Name);
                return false;
            }
        }

        try
        {
            return await RecordScheduledAsync(studioId, decision, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // #596 (e): the end is recorded (and its email sent) but not the step-up's own row: the next run finishes it
            // (endingForStepUp), without a second call to POK or a second email.
            ForgetUnsavedChanges();
            logger.LogError("Launch-offer step-up: the move of studio {StudioId}, subscription {SubscriptionId}, was not recorded after POK scheduled the end ({ErrorType}); the next run finishes it, no email sent",
                studioId, decision.Subscription.Id, ex.GetType().Name);
            return false;
        }
    }

    /// <summary>The checks of the schedule pass, under the studio's lock. Returns null when nothing is to be done now
    /// (a skip is recorded); otherwise marks the request to POK (#596 (e)) and returns what to schedule.</summary>
    private async Task<ScheduleDecision?> DecideScheduleAsync(Guid studioId, CancellationToken ct)
    {
        await using IBookingClaim claim = await db.ClaimSubscriptionAsync(studioId, ct);

        LaunchOfferStepUp? row = await db.LaunchOfferStepUps
            .FirstOrDefaultAsync(s => s.StudioId == studioId && s.State == LaunchOfferStepUpState.Notified, ct);
        if (row is not { NoticeSentAt: not null, NotBefore: { } notBefore })
            return null;

        DateTime now = clock.GetUtcNow().UtcDateTime;
        Subscription? subscription = await db.Subscriptions.AsNoTracking().FirstOrDefaultAsync(s => s.StudioId == studioId, ct);
        PokSubscriptionPlan? offer = await db.PokSubscriptionPlans.AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == row.OfferPokSubscriptionPlanId, ct);

        // POK accepted the end of the offer subscription in an earlier run that did not get to record it: finish it.
        bool endingForStepUp = subscription is { CancelAtPeriodEnd: true } && offer is not null
            && subscription.PendingPlanId == offer.PlanId && subscription.PendingBillingInterval == offer.BillingInterval;
        string? skip = subscription is null || offer is null ? "NoSubscription"
            : subscription.PokSubscriptionId != row.PokSubscriptionId || subscription.PokSubscriptionPlanId != offer.Id
                || !PokSubscriptionSync.IsBilledOn(subscription, offer) ? "NoLongerOnOfferPrice"
            : subscription.CancelAtPeriodEnd && !endingForStepUp ? "CancelledOrChanging"
            : subscription.Status is not (SubscriptionStatus.Active or SubscriptionStatus.PastDue) ? "Status" + subscription.Status
            : null;
        if (skip is not null)
        {
            row.State = LaunchOfferStepUpState.Skipped;
            row.Outcome = skip;
            row.ClosedAt = now;
            await db.SaveChangesAsync(ct);
            await claim.CommitAsync(ct);
            logger.LogInformation("Launch-offer step-up: studio {StudioId} is not moved ({Outcome})", studioId, skip);
            return null;
        }

        // A past-due studio is not moved while its payment is failing: it waits.
        if (subscription!.Status != SubscriptionStatus.Active)
            return null;
        // The renewal this applies to: never one before the notice is a month old, and only once it is near.
        DateTime renewal = subscription.CurrentPeriodEnd;
        if (renewal < notBefore || renewal <= now
            || (!endingForStepUp && renewal - now > TimeSpan.FromDays(LaunchOfferStepUpRules.ScheduleAheadDays)))
            return null;

        PokSubscriptionPlan? standard = await db.PokSubscriptionPlans.AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == row.StandardPokSubscriptionPlanId, ct);
        if (standard is not { IsActive: true, IsLaunchOffer: false } || standard.Amount != row.StandardAmount
            || !string.Equals(standard.Currency, row.Currency, StringComparison.OrdinalIgnoreCase))
        {
            logger.LogError("Launch-offer step-up: the standard price studio {StudioId} was told has changed or is gone; not moved",
                studioId);
            return null;
        }

        DateTime? prior = row.EndRequestedAt;
        if (!endingForStepUp)
        {
            row.EndRequestedAt ??= now;
            await db.SaveChangesAsync(ct);
            await claim.CommitAsync(ct);
        }

        db.LaunchOfferStepUps.Entry(row).State = EntityState.Detached;
        bool automatic = PokPeriodEndCharger.Applies(savedCard.Enabled, subscription.PokMerchantId, standard);
        return new ScheduleDecision(offer!, standard, automatic, endingForStepUp, subscription, prior);
    }

    /// <summary>POK refused or did not answer: the request is not pending any more, so a later cancellation by the owner
    /// is read as theirs.</summary>
    private async Task ClearEndRequestAsync(Guid studioId, CancellationToken ct)
    {
        await using IBookingClaim claim = await db.ClaimSubscriptionAsync(studioId, ct);
        LaunchOfferStepUp? row = await db.LaunchOfferStepUps
            .FirstOrDefaultAsync(s => s.StudioId == studioId && s.State == LaunchOfferStepUpState.Notified, ct);
        if (row is null)
            return;
        row.EndRequestedAt = null;
        await db.SaveChangesAsync(ct);
        await claim.CommitAsync(ct);
    }

    /// <summary>After a failed save, the rows this context still holds as changed are dropped, so the next studio's save
    /// in this run never writes them.</summary>
    private void ForgetUnsavedChanges()
    {
        foreach (Subscription s in db.Subscriptions.Local.ToList())
            db.Subscriptions.Entry(s).State = EntityState.Detached;
        foreach (LaunchOfferStepUp s in db.LaunchOfferStepUps.Local.ToList())
            db.LaunchOfferStepUps.Entry(s).State = EntityState.Detached;
        foreach (PokPeriodEndCharge c in db.PokPeriodEndCharges.Local.ToList())
            db.PokPeriodEndCharges.Entry(c).State = EntityState.Detached;
        foreach (SubscriptionRevenueEvent r in db.SubscriptionRevenueEvents.Local.ToList())
            db.SubscriptionRevenueEvents.Entry(r).State = EntityState.Detached;
        foreach (AuditLogEntry a in db.AuditLogEntries.Local.ToList())
            db.AuditLogEntries.Entry(a).State = EntityState.Detached;
    }

    /// <summary>After POK's answer is applied: the saved-card charge (when that route is on), the step-up's state and
    /// its audit entry, under the studio's lock.</summary>
    private async Task<bool> RecordScheduledAsync(Guid studioId, ScheduleDecision decision, CancellationToken ct)
    {
        await using IBookingClaim claim = await db.ClaimSubscriptionAsync(studioId, ct);
        LaunchOfferStepUp? row = await db.LaunchOfferStepUps
            .FirstOrDefaultAsync(s => s.StudioId == studioId && s.State == LaunchOfferStepUpState.Notified, ct);
        if (row is null)
            return false;

        DateTime now = clock.GetUtcNow().UtcDateTime;
        PokSubscriptionPlan offer = decision.Offer;
        PokSubscriptionPlan standard = decision.Standard;
        bool automatic = decision.Automatic;
        Subscription after = await db.Subscriptions.FirstAsync(s => s.StudioId == studioId, ct);
        if (!after.CancelAtPeriodEnd || after.PokSubscriptionId != row.PokSubscriptionId)
        {
            logger.LogError("Launch-offer step-up: the offer subscription of studio {StudioId} is not set to end after POK's answer; tried again next run", studioId);
            return false;
        }

        // POK had the flag already (an event applied it first): the plan must still be pending, or the studio would end on Free with nothing waiting.
        after.PendingPlanId ??= offer.PlanId;
        after.PendingBillingInterval ??= offer.BillingInterval;

        if (automatic)
        {
            List<PokPeriodEndCharge> earlier = await db.PokPeriodEndCharges
                .Where(c => c.StudioId == studioId && c.Status == PokPeriodEndChargeStatus.Scheduled).ToListAsync(ct);
            foreach (PokPeriodEndCharge old in earlier)
            {
                old.Status = PokPeriodEndChargeStatus.Superseded;
                old.Outcome = "Rescheduled";
                old.ClosedAt = now;
            }

            db.PokPeriodEndCharges.Add(new PokPeriodEndCharge
            {
                SubscriptionId = after.Id,
                StudioId = studioId,
                Kind = PokPeriodEndChargeKind.StepUp,
                PokMerchantId = standard.PokMerchantId,
                SourcePokSubscriptionId = row.PokSubscriptionId,
                PokSubscriptionPlanId = standard.Id,
                Amount = standard.Amount,
                Currency = standard.Currency,
                DueAt = after.CurrentPeriodEnd,
                CreatedAt = now,
            });
        }

        row.State = LaunchOfferStepUpState.Scheduled;
        row.DueAt = after.CurrentPeriodEnd;
        // One audit entry per move (spec): ids and codes only.
        db.AuditLogEntries.Add(AuditLogEntry.Create(
            actorUserId: Guid.Empty,
            actorRole: PokPeriodEndCharger.AuditActorRole,
            action: AuditActions.SubscriptionLaunchOfferStepUpScheduled,
            targetType: AuditTargetTypes.Subscription,
            targetId: studioId,
            studioId: studioId,
            metadata: $$"""{"savedCard":{{(automatic ? "true" : "false")}},"pokSubscription":"{{PokIds.Prefix(row.PokSubscriptionId)}}"}"""));
        await db.SaveChangesAsync(ct);
        await claim.CommitAsync(ct);
        logger.LogInformation("Launch-offer step-up: studio {StudioId} moves to the standard price at its renewal {DueAt:o}; saved card {Automatic}",
            studioId, after.CurrentPeriodEnd, automatic);
        return true;
    }

    // ── 3. close ─────────────────────────────────────────────────────────────────────────────────────────────

    private async Task<bool> CloseAsync(Guid studioId, CancellationToken ct)
    {
        await using IBookingClaim claim = await db.ClaimSubscriptionAsync(studioId, ct);

        LaunchOfferStepUp? row = await db.LaunchOfferStepUps.FirstOrDefaultAsync(s => s.StudioId == studioId
            && (s.State == LaunchOfferStepUpState.Scheduled || s.State == LaunchOfferStepUpState.FellBack), ct);
        if (row is null)
            return false;

        DateTime now = clock.GetUtcNow().UtcDateTime;
        Subscription? subscription = await db.Subscriptions.AsNoTracking().FirstOrDefaultAsync(s => s.StudioId == studioId, ct);
        PokSubscriptionPlan? standard = await db.PokSubscriptionPlans.AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == row.StandardPokSubscriptionPlanId, ct);
        bool paysStandard = subscription is { Status: SubscriptionStatus.Active or SubscriptionStatus.PastDue }
            && standard is not null && subscription.PokSubscriptionPlanId == standard.Id
            && PokSubscriptionSync.IsBilledOn(subscription, standard);

        if (paysStandard)
        {
            row.State = LaunchOfferStepUpState.Moved;
            row.Outcome = "ConfirmedWithCard"; // a saved-card move closes its row itself ("SavedCard")
            row.ClosedAt = now;
        }
        else if (row.State == LaunchOfferStepUpState.Scheduled && row.DueAt is { } due && now > due.AddDays(1)
            && !await db.PokPeriodEndCharges.AnyAsync(c => c.SubscriptionId == row.SubscriptionId
                && (c.Status == PokPeriodEndChargeStatus.Scheduled || c.Status == PokPeriodEndChargeStatus.Retrying), ct))
        {
            // #596 (b): not while the saved card is still being tried (the charge closes this row itself).
            row.State = LaunchOfferStepUpState.FellBack;
            row.Outcome = "NotConfirmed";
        }
        else
        {
            return false;
        }

        await db.SaveChangesAsync(ct);
        await claim.CommitAsync(ct);
        logger.LogInformation("Launch-offer step-up: studio {StudioId} is {State} ({Outcome})", studioId, row.State, row.Outcome);
        return true;
    }
}
