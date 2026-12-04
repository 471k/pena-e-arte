using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;

namespace Pena_e_Arte.Application.Billing.PokSubscriptions;

/// <summary>A studio's subscription row (untracked) and whether it is paying through its POK subscription now.</summary>
public sealed record PokBilledSubscription(Subscription Subscription, bool BilledOnPok)
{
    /// <summary>W1 S3 placeholder until S4 builds in-app cancel for POK: the 409 the Stripe-era cancel and portal routes
    /// answer a POK-billed studio.</summary>
    public const string CancelInAppComingSoon =
        "Cancelling a card subscription in the app is coming soon. Meanwhile, use the cancel link in POK's email.";

    /// <summary>W1 S3, until S4: the admin's cancel would mark the row Cancelled while POK keeps charging, and POK's
    /// next renewal would then activate the studio again. So the admin cancels on POK, and the canceled event moves
    /// the studio to Free (the re-sync applies it at once).</summary>
    public const string AdminCancelOnPokFirst =
        "This studio pays by card through POK, so cancelling it here would leave POK charging it. Cancel the " +
        "subscription in POK's dashboard instead: the studio then moves to the Free plan on its own (Re-sync with POK " +
        "applies it at once). Cancelling from TattooOS is coming soon.";

    /// <summary>The POK merchant and subscription id; only meaningful when <see cref="BilledOnPok"/>.</summary>
    public string Merchant => Subscription.PokMerchantId!;
    public string PokSubscriptionId => Subscription.PokSubscriptionId!;

    /// <summary>
    /// Reads the studio's row untracked (so <see cref="PokSubscriptionSync"/> can lock and re-read it) and decides
    /// whether it is billed by card through POK: Active or PastDue, a POK subscription and merchant stored, and billed
    /// on the stored POK plan row (a cash studio with an open POK checkout is not). W1 S3: the owner's card and retry
    /// actions, the Stripe-route refusals and the admin re-sync all ask this.
    /// </summary>
    public static async Task<PokBilledSubscription> LoadAsync(IAppDbContext db, Guid studioId, CancellationToken ct)
    {
        Subscription subscription = await db.Subscriptions.AsNoTracking()
            .FirstOrDefaultAsync(s => s.StudioId == studioId, ct)
            ?? throw new NotFoundException(nameof(Subscription), studioId);

        if (subscription is not { Status: SubscriptionStatus.Active or SubscriptionStatus.PastDue, PokSubscriptionId: not null, PokMerchantId: not null }
            || subscription.PokSubscriptionPlanId is not { } planRowId)
            return new PokBilledSubscription(subscription, false);

        PokSubscriptionPlan? plan = await db.PokSubscriptionPlans.AsNoTracking().FirstOrDefaultAsync(p => p.Id == planRowId, ct);
        return new PokBilledSubscription(subscription, plan is not null && PokSubscriptionSync.IsBilledOn(subscription, plan));
    }
}
