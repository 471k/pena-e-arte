using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Billing.PokSubscriptions;

/// <summary>
/// W9: the one check every owner action that needs POK Subscriptions runs first (a paid checkout and its return page,
/// a plan change and its quote, a card change, a payment retry, a cancel on POK, the admin's re-sync). With <c>Billing:Provider = None</c> it refuses with
/// <see cref="PaidPlansUnavailableException"/> (422, code <c>PAID_PLANS_UNAVAILABLE</c>) before POK is called.
/// </summary>
public static class PaidPlans
{
    public static void EnsureAvailable(IBillingProviderSettings settings)
    {
        if (settings.Provider != BillingProvider.Pok)
            throw new PaidPlansUnavailableException();
    }
}
