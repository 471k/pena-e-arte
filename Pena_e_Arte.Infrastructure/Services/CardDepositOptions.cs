namespace Pena_e_Arte.Infrastructure.Services;

/// <summary>
/// <c>Payments:CardDepositsEnabled</c> — the kill switch for card payments (go-live blocker C-13 in
/// docs/specs/pok-flow-a-go-live-blockers-2026-10-07.md). Off unless configured: production and
/// staging leave it unset until Phi approves card deposits there; the local stack turns it on.
/// PokPaymentProvider reports it as <c>PaymentProviderCapabilities.CardPaymentsEnabled</c>.
/// </summary>
public sealed class CardDepositOptions
{
    public const string Section = "Payments";

    public bool CardDepositsEnabled { get; init; }

    /// <summary><c>Payments:SavedCardsEnabled</c> — saved cards (add a card, pay with a saved card).
    /// Off unless configured: the tokenisation calls don't match POK's documented API yet (go-live
    /// backlog C-9). Only meaningful while card deposits are on.</summary>
    public bool SavedCardsEnabled { get; init; }

    /// <summary><c>Payments:GiftCardAndPackageSalesEnabled</c> — buying gift cards and packages online.
    /// Off everywhere until C-3 option (b) builds the payment step: the purchase only creates a pending
    /// order, and no page shows a card form for it, so nobody can pay. <b>Turning this on without that step
    /// brings the fault back.</b> Only meaningful while card deposits are on.</summary>
    public bool GiftCardAndPackageSalesEnabled { get; init; }
}
