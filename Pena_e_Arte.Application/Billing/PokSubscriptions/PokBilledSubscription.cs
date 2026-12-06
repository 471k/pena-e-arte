using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;

namespace Pena_e_Arte.Application.Billing.PokSubscriptions;

/// <summary>A studio's subscription row (untracked) and whether it is paying through its POK subscription now.</summary>
public sealed record PokBilledSubscription(Subscription Subscription, bool BilledOnPok)
{
    /// <summary>W1 S4: the 409 the Stripe customer portal answers a POK-billed studio. A POK card plan is managed on the
    /// Billing page (cancel, update card, retry), not in Stripe's portal.</summary>
    public const string ManageOnBillingPage =
        "Your card plan is paid through POK, so it's managed right here on the Billing page: you can cancel it, " +
        "update your card or retry a payment.";

    /// <summary>W1 S4a placeholder until S4b: a yearly POK plan's cancel needs the bank-transfer refund.</summary>
    public const string CancelYearlyComingSoon =
        "Cancelling a yearly card plan in the app arrives in the next update. Meanwhile write to support and we'll " +
        "do it for you.";

    /// <summary>W1 S4a placeholder until S4b: an admin cancel of a yearly POK plan needs the bank-transfer refund. The
    /// admin can still cancel on POK and re-sync (the S3 path).</summary>
    public const string AdminYearlyOnPokComingSoon =
        "Refunds for card plans arrive in the next update, and with them cancelling a yearly card plan from here. " +
        "Until then, cancel the subscription in POK Business, then press \"Re-sync with POK\" on this studio.";

    /// <summary>W1 S4a placeholder until S4b: refund overrides on a POK card plan (paid by bank transfer).</summary>
    public const string AdminPokRefundsComingSoon =
        "Refunds for card plans arrive in the next update. Cancel without a refund now, or wait for the update.";

    /// <summary>W1 S4 (S4-1, the no-undo divergence): POK has no endpoint to undo a scheduled cancel.</summary>
    public static string CannotRestartEnding(DateTime endsOn) =>
        $"A card plan that's set to end can't be restarted before it ends. After {PokBillingEmails.FormatDate(endsOn)}, " +
        "choose a plan again on Billing.";

    public static string AlreadyEnding(DateTime endsOn) =>
        $"This plan is already set to end on {PokBillingEmails.FormatDate(endsOn)}.";

    /// <summary>The POK merchant and subscription id; only meaningful when <see cref="BilledOnPok"/>.</summary>
    public string Merchant => Subscription.PokMerchantId!;
    public string PokSubscriptionId => Subscription.PokSubscriptionId!;

    /// <summary>
    /// Reads the studio's row untracked (so <see cref="PokSubscriptionSync"/> can lock and re-read it) and decides
    /// whether it is billed by card through POK: Active or PastDue, a POK subscription and merchant stored, and billed
    /// on the stored POK plan row (a cash studio with an open POK checkout is not). W1 S3: the owner's card and retry
    /// actions, the Stripe-route refusals and the admin re-sync all ask this.
    /// </summary>
    public static async Task<PokBilledSubscription> LoadAsync(IAppDbContext db, Guid studioId, CancellationToken ct) =>
        await TryLoadAsync(db, studioId, ct) ?? throw new NotFoundException(nameof(Subscription), studioId);

    /// <summary>As <see cref="LoadAsync"/>, but null when the studio has no subscription row (W1 S4: the admin cancel and
    /// the suspension keep their own "no subscription" answers).</summary>
    public static async Task<PokBilledSubscription?> TryLoadAsync(IAppDbContext db, Guid studioId, CancellationToken ct)
    {
        Subscription? subscription = await db.Subscriptions.AsNoTracking()
            .FirstOrDefaultAsync(s => s.StudioId == studioId, ct);
        if (subscription is null)
            return null;

        if (subscription is not { Status: SubscriptionStatus.Active or SubscriptionStatus.PastDue, PokSubscriptionId: not null, PokMerchantId: not null }
            || subscription.PokSubscriptionPlanId is not { } planRowId)
            return new PokBilledSubscription(subscription, false);

        PokSubscriptionPlan? plan = await db.PokSubscriptionPlans.AsNoTracking().FirstOrDefaultAsync(p => p.Id == planRowId, ct);
        return new PokBilledSubscription(subscription, plan is not null && PokSubscriptionSync.IsBilledOn(subscription, plan));
    }
}
