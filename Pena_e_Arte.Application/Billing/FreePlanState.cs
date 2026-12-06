using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Application.Platform.Revenue;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;

namespace Pena_e_Arte.Application.Billing;

/// <summary>
/// What "on the Free plan" means for a <see cref="Subscription"/> row, in one place (W1 S3, ruling R5). Used wherever a
/// studio lands on Free: a direct Free subscribe (<see cref="Commands.CreateSubscriptionHandler"/>), a new solo artist
/// (RegisterSoloArtistCommand), and every POK drop (terminal POK state, trial end and grace end in Pok mode).
/// <para>Free never expires: <see cref="Subscription.CurrentPeriodEnd"/> is a far-future sentinel, so the row stays in
/// the Active pass-through state. This is deliberately not the "+1 month" of a cash-billed paid plan, so a future
/// cash-expiry job can't sweep Free studios into it.</para>
/// <para>The Free plan is found by name, as RegisterSoloArtistCommand always has (DataSeeder's id constant lives in
/// Infrastructure, out of the Application layer's reach).</para>
/// </summary>
public static class FreePlanState
{
    public const string PlanName = "Free";

    /// <summary>How far ahead the "never expires" period end is set.</summary>
    public const int NeverExpiresYears = 50;

    public static DateTime NeverExpires(DateTime now) => now.AddYears(NeverExpiresYears);

    public static async Task<Guid> FindPlanIdAsync(IAppDbContext db, CancellationToken ct) =>
        await db.Plans.Where(p => p.Name == PlanName).Select(p => (Guid?)p.Id).FirstOrDefaultAsync(ct)
        ?? throw new InvalidOperationException("Free plan not seeded — DataSeeder must run first.");

    /// <summary>
    /// Puts the row on Free: plan, Monthly, Active, never-expiring period, no trial, billed 0 in the platform currency,
    /// nothing scheduled (no period-end cancel, no pending plan change), not past due. The caller records any revenue
    /// movement (computed BEFORE this call) and saves.
    /// <para><paramref name="pokSubscriptionEnded"/>: true when the drop is BECAUSE the studio's POK subscription ended
    /// (R6): its three POK fields are cleared. Every other drop (trial or grace end, choosing Free) keeps them: the only
    /// POK subscription such a row can point to is an open checkout, and an owner who pays it a minute later must
    /// still be activated by it (<see cref="PokSubscriptions.PokActivation"/>), not charged and left on Free. If the
    /// checkout ends unpaid instead, the event job clears the fields (R7).</para>
    /// </summary>
    public static void Apply(Subscription subscription, Guid freePlanId, DateTime now, bool pokSubscriptionEnded)
    {
        subscription.PlanId = freePlanId;
        subscription.BillingInterval = BillingInterval.Monthly;
        subscription.Status = SubscriptionStatus.Active;
        subscription.CurrentPeriodEnd = NeverExpires(now);
        subscription.TrialExpiresAt = null;
        subscription.BilledUnitAmount = 0m;
        subscription.BilledQuantity = 1;
        subscription.BilledCurrency = MrrRules.PlatformCurrency;
        subscription.CancelAtPeriodEnd = false;
        subscription.PastDueSince = null;
        subscription.PokNextRetryAt = null;
        subscription.PendingPlanId = null;
        subscription.PendingBillingInterval = null;
        if (!pokSubscriptionEnded)
            return;
        subscription.PokSubscriptionId = null;
        subscription.PokSubscriptionPlanId = null;
        subscription.PokMerchantId = null;
    }
}
