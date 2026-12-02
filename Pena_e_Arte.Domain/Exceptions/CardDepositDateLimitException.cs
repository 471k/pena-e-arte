namespace Pena_e_Arte.Domain.Exceptions;

/// <summary>
/// A booking that takes a card deposit can't start this late: a client or guest booking more than
/// <see cref="Services.CardRefundWindow.CardDepositMaxDaysAhead"/> days ahead, or a booking with a paid card deposit
/// moved more than that many days after the deposit's order. Mapped to 422 with code CARD_DEPOSIT_DATE_LIMIT; the body
/// carries <c>latestStart</c> (UTC), the latest start that is allowed.
/// </summary>
public sealed class CardDepositDateLimitException(string message, DateTime latestStartUtc) : DomainException(message)
{
    public DateTime LatestStartUtc { get; } = latestStartUtc;
}
