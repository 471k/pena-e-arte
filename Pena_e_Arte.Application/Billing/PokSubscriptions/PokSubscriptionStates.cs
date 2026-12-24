using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;

namespace Pena_e_Arte.Application.Billing.PokSubscriptions;

/// <summary>
/// How a studio's POK subscription is described to the owner (GET /billing/subscription) and the admin (subscriptions
/// list), in one place (W1 S3). null: no POK subscription. "past_due": a renewal failed, POK is retrying.
/// "cancelling": active, ends at the period end, then Free. "active": paying by card through POK. "pending": a checkout
/// that hasn't activated the studio (paid and confirming, or abandoned).
/// <para>A row billed on its stored POK plan counts as activated even when its period end has just passed (POK's
/// renewal can run hours late), so a late renewal never shows as "pending". Today's S2 cases keep their values.</para>
/// </summary>
public static class PokSubscriptionStates
{
    public const string Pending = "pending";
    public const string Active = "active";
    public const string PastDue = "past_due";
    public const string Cancelling = "cancelling";

    /// <summary><see cref="BilledBy"/> for a plan paid outside the app, in cash or by bank transfer.</summary>
    public const string PaidByHand = "Cash";

    /// <param name="plan">The row's stored POK plan row (<see cref="Subscription.PokSubscriptionPlanId"/>), or null.</param>
    public static string? Describe(Subscription subscription, PokSubscriptionPlan? plan, DateTime now)
    {
        if (subscription.PokSubscriptionId is null)
            return null;

        bool paidPeriodRunning = subscription is { Status: SubscriptionStatus.Active, BilledUnitAmount: > 0 }
            && subscription.CurrentPeriodEnd > now;
        bool billedOnPok = subscription.Status is SubscriptionStatus.Active or SubscriptionStatus.PastDue
            && plan is not null && plan.Id == subscription.PokSubscriptionPlanId
            && PokSubscriptionSync.IsBilledOn(subscription, plan);

        if (subscription.Status == SubscriptionStatus.PastDue)
            return billedOnPok ? PastDue : Pending;
        if (!paidPeriodRunning && !billedOnPok)
            return Pending;
        return subscription.CancelAtPeriodEnd ? Cancelling : Active;
    }

    /// <summary>"Pok", "Cash" or null (nothing billed: Free, a trial, ended), for the admin.
    /// <para>W9 (9 Dec 2026): "Stripe" is no longer an answer: nothing bills through Stripe, so a paid row without a
    /// POK plan reads as "Cash", which is how cancel and the period-end move treat it. The Stripe subscription id is
    /// out of the model since W9-COL.</para></summary>
    public static string? BilledBy(Subscription subscription, PokSubscriptionPlan? plan)
    {
        if (subscription.Status is not (SubscriptionStatus.Active or SubscriptionStatus.PastDue))
            return null;
        if (IsBilledOnStoredPlan(subscription, plan))
            return "Pok";
        return subscription.BilledUnitAmount > 0 ? PaidByHand : null;
    }

    /// <summary>
    /// D16: a past-due studio keeps full access when it is billed on its stored POK plan row (POK keeps retrying, then
    /// the studio drops to Free). A past-due cash plan with only a pending POK checkout isn't billed on the POK plan,
    /// so it keeps the 402. The studio read's flag uses this;
    /// <c>SubscriptionAccessService</c> runs the same rule in SQL for TenantMiddleware.
    /// </summary>
    public static bool KeepsAccessWhenPastDue(Subscription subscription, PokSubscriptionPlan? plan) =>
        IsBilledOnStoredPlan(subscription, plan);

    private static bool IsBilledOnStoredPlan(Subscription subscription, PokSubscriptionPlan? plan) =>
        subscription.PokSubscriptionId is not null && plan is not null && plan.Id == subscription.PokSubscriptionPlanId
        && PokSubscriptionSync.IsBilledOn(subscription, plan);
}
