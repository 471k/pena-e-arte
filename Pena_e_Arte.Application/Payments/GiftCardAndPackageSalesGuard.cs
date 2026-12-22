using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Payments;

/// <summary>
/// Gift cards and packages are sold online only when the platform has the sale switched on
/// (<c>Payments:GiftCardAndPackageSalesEnabled</c>, surfaced as Capabilities.GiftCardAndPackageSalesEnabled,
/// which PokPaymentProvider reports only while card deposits are on too). Off everywhere until the payment
/// step exists (go-live backlog C-3): today a purchase creates a pending order nobody can pay, and one pending
/// gift card locks the studio's currency. PurchaseGiftCardCommand and PurchasePackageCommand call this first,
/// before they read the studio, so the answer never says whether a studio exists. Everything about cards and
/// packages that already exist (balance, redeem, void, using a session) doesn't call it and keeps working.
/// GetPaymentCapabilitiesQuery reports the same switch as GiftCardAndPackageSalesAvailable to hide the UI.
/// </summary>
public static class GiftCardAndPackageSalesGuard
{
    public const string NotOnSaleMessage =
        "Gift cards and packages can't be bought online yet. Please contact the studio.";

    public static void EnsureOnSale(IPaymentProvider provider)
    {
        if (!provider.Capabilities.GiftCardAndPackageSalesEnabled)
        {
            throw new BusinessRuleViolationException(NotOnSaleMessage);
        }
    }
}
