namespace Pena_e_Arte.Domain.Exceptions;

/// <summary>
/// Disconnecting POK is refused while card money is still moving through the studio's POK account (a card order the
/// client may still pay, a held deposit, an unconfirmed gift card or package purchase). Nothing was changed. Mapped
/// to 409 with code POK_PAYMENTS_IN_PROGRESS; the body carries <c>inProgressCount</c>.
/// </summary>
public sealed class PokPaymentsInProgressException(int count)
    : DomainException(count == 1
        ? "You have 1 card payment still in progress. Finish or cancel it before disconnecting POK."
        : $"You have {count} card payments still in progress. Finish or cancel them before disconnecting POK.")
{
    public int Count { get; } = count;
}

/// <summary>
/// The studio has paid card payments POK can still refund, and the owner hasn't confirmed that number (or confirmed a
/// stale one). Nothing was changed; the page shows the counts and sends the request again with the confirmed count.
/// Mapped to 409 with code POK_DISCONNECT_CONFIRMATION_REQUIRED; the body carries <c>refundableCount</c> and
/// <c>savedCardCount</c>.
/// </summary>
public sealed class PokDisconnectConfirmationRequiredException(int refundableCount, int savedCardCount)
    : DomainException(refundableCount == 1
        ? "After disconnecting, this card payment can only be refunded from POK Business, not from TattooOS."
        : $"After disconnecting, these {refundableCount} card payments can only be refunded from POK Business, not from TattooOS.")
{
    public int RefundableCount { get; } = refundableCount;
    public int SavedCardCount { get; } = savedCardCount;
}
