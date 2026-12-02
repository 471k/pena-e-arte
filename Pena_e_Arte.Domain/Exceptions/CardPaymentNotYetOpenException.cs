namespace Pena_e_Arte.Domain.Exceptions;

/// <summary>
/// A card deposit can't be taken yet: the appointment is more than
/// <see cref="Services.CardRefundWindow.CardDepositMaxDaysAhead"/> days away, so a later refund could fall outside
/// POK's refund window. Thrown before a new card order is minted. Mapped to 422 with code CARD_PAYMENT_NOT_YET_OPEN;
/// the body carries <c>cardPaymentOpensAt</c> (UTC) so the page can say when card payment opens.
/// </summary>
public sealed class CardPaymentNotYetOpenException(DateTime cardPaymentOpensAtUtc)
    : DomainException(
        "Card payment for this booking opens 50 days before the appointment. Until then, you can pay the deposit in cash at the studio.")
{
    public DateTime CardPaymentOpensAtUtc { get; } = cardPaymentOpensAtUtc;
}
