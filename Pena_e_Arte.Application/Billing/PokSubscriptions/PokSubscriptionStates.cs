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

    /// <summary>"Pok", "Stripe", "Cash" or null (nothing billed: Free, a trial, ended), for the admin.</summary>
    public static string? BilledBy(Subscription subscription, PokSubscriptionPlan? plan)
    {
        if (subscription.StripeSubscriptionId is not null)
            return "Stripe";
        if (subscription.Status is not (SubscriptionStatus.Active or SubscriptionStatus.PastDue))
            return null;
        if (subscription.PokSubscriptionId is not null && plan is not null && plan.Id == subscription.PokSubscriptionPlanId
            && PokSubscriptionSync.IsBilledOn(subscription, plan))
            return "Pok";
        return subscription.BilledUnitAmount > 0 ? "Cash" : null;
    }
}
