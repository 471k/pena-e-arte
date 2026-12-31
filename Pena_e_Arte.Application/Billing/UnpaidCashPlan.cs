using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Application.Platform.Invoices;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;

namespace Pena_e_Arte.Application.Billing;

/// <summary>
/// CASH-PLANS (23 Dec 2026): a plan paid in cash or by bank transfer whose paid month has ended with no payment recorded.
/// The studio keeps the plan for <see cref="DaysToPay"/> days after the owner was told, then moves to Free
/// (SubscriptionLifecycleSweepJob, rule 6). Which plans, when the next step is due and the dates people are shown are
/// decided here and nowhere else: the sweep, the owner's and the admin's answers and the admin alert all read this.
/// Also which plans are told three days before that month ends (<see cref="WhereCashPlanEndsSoon"/>, CASH-MONTH-REMINDER).
/// <para>Every date is a day in Tirana, where the platform is run: "three days later" is the same time of day three days
/// on, also over a change of summer time.</para>
/// </summary>
public static class UnpaidCashPlan
{
    /// <summary>How long the plan stays after the first email was accepted.</summary>
    public const int DaysToPay = 7;

    /// <summary>When the second email goes, counted from the first.</summary>
    public const int ReminderAfterDays = 3;

    /// <summary>How long before the end of a paid month its owner is told that it ends (Phi, 25 Dec 2026).</summary>
    public const int EndsSoonDays = 3;

    /// <summary>Nobody who paid within these days is told that a month ends: a payment that came very late pays for a month
    /// that may end at once, and would be answered with a request for more money.</summary>
    public const int PaidLatelyDays = 7;

    /// <summary>Emails and moves only from 08:00 and before 20:00 in Tirana, so nobody hears of it at night.</summary>
    public const int FirstHourTirane = 8;
    public const int EndHourTirane = 20;

    /// <summary>On its last day the plan stays until this hour: "pay by 28 December" includes the 28th.</summary>
    public const int MoveHourTirane = 19;

    /// <summary>A first email that was started and never finished (a crash) may be started again after this long.</summary>
    public static readonly TimeSpan ClaimLapsesAfter = TimeSpan.FromHours(1);

    /// <summary>A notice this old whose move never came (the studio was suspended meanwhile, or a card payment was open)
    /// counts for nothing: the owner is told again and gets seven full days, instead of a plan that is gone within the
    /// hour. Two days past the last one, so an ordinary delay of the sweep is not one of these.</summary>
    public static readonly TimeSpan NoticeLapsesAfter = TimeSpan.FromDays(DaysToPay + 2);

    /// <summary>
    /// The plans whose paid month is over and unpaid, also those the admin excluded: Active, not on POK (an open card
    /// checkout has a POK subscription too, and the plan waits for it), billed above zero (not Free), not set to end
    /// (rule 4 moves those), its period over, the studio not suspended, and no saved-card charge on its way (the plan is
    /// kept past its end on purpose then). Subscription and Studio carry no tenant filter; a caller who wants one studio
    /// says which.
    /// </summary>
    public static IQueryable<Subscription> WhereUnpaidCashPlan(
        this IQueryable<Subscription> subscriptions, IAppDbContext db, DateTime now) =>
        subscriptions.WhereCashPlanGoesOn(db).Where(s => s.CurrentPeriodEnd <= now);

    /// <summary>The unpaid plans that get the emails and move to Free: all but those the admin excluded ("Exclude From
    /// Dunning" stops both).</summary>
    public static IQueryable<Subscription> WhereUnpaidCashPlanMovesToFree(
        this IQueryable<Subscription> subscriptions, IAppDbContext db, DateTime now) =>
        subscriptions.WhereUnpaidCashPlan(db, now).Where(s => !s.DunningExcludedManually);

    /// <summary>
    /// The plans whose paid month ends within the next <see cref="EndsSoonDays"/> days and whose owner hasn't been told
    /// so for this end: the same plans as <see cref="WhereUnpaidCashPlanMovesToFree"/>, a few days earlier. Not one that
    /// paid within the last <see cref="PaidLatelyDays"/> days. Once the month is over it's too late for this email: the
    /// one that says it has ended takes over.
    /// </summary>
    public static IQueryable<Subscription> WhereCashPlanEndsSoon(
        this IQueryable<Subscription> subscriptions, IAppDbContext db, DateTime now)
    {
        DateTime endsBy = InvoiceDeadlines.AddTiraneDays(now, EndsSoonDays);
        DateTime paidLately = now.AddDays(-PaidLatelyDays);
        return subscriptions.WhereCashPlanGoesOn(db).Where(s =>
            !s.DunningExcludedManually
            && s.CurrentPeriodEnd > now
            && s.CurrentPeriodEnd <= endsBy
            && s.CashEndsSoonFor != s.CurrentPeriodEnd
            && !db.SubscriptionRevenueEvents.Any(e => e.SubscriptionId == s.Id
                && e.Source == InvoiceItemsLoader.ManualActivationSource && e.MrrAfter > 0m && e.OccurredAt > paidLately));
    }

    /// <summary>What both rules share: a plan paid by hand that is meant to go on after the paid month.</summary>
    private static IQueryable<Subscription> WhereCashPlanGoesOn(this IQueryable<Subscription> subscriptions, IAppDbContext db) =>
        subscriptions.Where(s =>
            s.Status == SubscriptionStatus.Active
            && s.PokSubscriptionId == null
            && s.BilledUnitAmount > 0m
            && !s.CancelAtPeriodEnd
            && s.Studio.IsActive
            && !db.PokPeriodEndCharges.Any(c => c.SubscriptionId == s.Id
                && (c.Status == PokPeriodEndChargeStatus.Scheduled || c.Status == PokPeriodEndChargeStatus.Retrying)));

    /// <summary>Whether it is an hour in Tirana at which owners are written to.</summary>
    public static bool IsTimeToWrite(DateTime now) =>
        InvoiceDeadlines.ToTirane(now).Hour is >= FirstHourTirane and < EndHourTirane;

    /// <summary>Whether a row can be unpaid at all, without a query: false for every studio that is paid up, on a card
    /// plan or on Free. <see cref="WhereUnpaidCashPlan"/> decides.</summary>
    public static bool MayBeUnpaid(Subscription subscription, DateTime now) =>
        subscription.PokSubscriptionId is null && subscription.CurrentPeriodEnd <= now;

    /// <summary>When the owner was told about this end of the period (the first email was accepted); null before, and
    /// when that was too long ago to act on (<see cref="NoticeLapsesAfter"/>).</summary>
    public static DateTime? NoticeAcceptedAt(Subscription subscription, DateTime now) =>
        subscription.CashNoticeFor == subscription.CurrentPeriodEnd
        && subscription.CashNoticeAt is { } at && at > now - NoticeLapsesAfter
            ? at
            : null;

    /// <summary>The day the plan moves to Free, as UTC. Before the first email it is seven days from now at the
    /// earliest: the days only start when the owner has been told.</summary>
    public static DateTime MovesToFreeOn(Subscription subscription, DateTime now) =>
        InvoiceDeadlines.AddTiraneDays(NoticeAcceptedAt(subscription, now) ?? now, DaysToPay);

    /// <summary>What an unpaid plan needs now. Asked only for a row <see cref="WhereUnpaidCashPlanMovesToFree"/> matches.</summary>
    public static UnpaidCashStep StepDue(Subscription subscription, DateTime now)
    {
        if (!IsTimeToWrite(now))
            return UnpaidCashStep.None;
        DateTime local = InvoiceDeadlines.ToTirane(now);

        if (NoticeAcceptedAt(subscription, now) is not { } noticeAt)
            return CanClaimNotice(subscription, now) ? UnpaidCashStep.FirstEmail : UnpaidCashStep.None;

        DateTime lastDay = InvoiceDeadlines.ToTirane(noticeAt).AddDays(DaysToPay);
        if (local >= lastDay && (local.Date > lastDay.Date || local.Hour >= MoveHourTirane))
            return UnpaidCashStep.MoveToFree;

        return local >= InvoiceDeadlines.ToTirane(noticeAt).AddDays(ReminderAfterDays)
               && subscription.CashReminderFor != subscription.CurrentPeriodEnd
            ? UnpaidCashStep.Reminder
            : UnpaidCashStep.None;
    }

    /// <summary>Another run may be sending the first email right now; its claim holds for <see cref="ClaimLapsesAfter"/>.
    /// The conditional UPDATE that takes the claim asks the same.</summary>
    private static bool CanClaimNotice(Subscription subscription, DateTime now) =>
        subscription.CashNoticeFor != subscription.CurrentPeriodEnd
        || subscription.CashNoticeAt is not null // lapsed, or NoticeAcceptedAt had returned it
        || subscription.CashReminderFor is not { } claimedAt
        || claimedAt <= now - ClaimLapsesAfter;
}

public enum UnpaidCashStep
{
    None,

    /// <summary>Three days before the paid month ends (<see cref="UnpaidCashPlan.WhereCashPlanEndsSoon"/>). Nothing is
    /// unpaid yet, so <see cref="UnpaidCashPlan.StepDue"/> never answers this one.</summary>
    EndsSoon,

    /// <summary>The paid month has ended: how to pay the next one, and until when.</summary>
    FirstEmail,

    /// <summary>Three days later: still nothing recorded.</summary>
    Reminder,

    /// <summary>Seven days after the first email: to the Free plan.</summary>
    MoveToFree,
}
