namespace Pena_e_Arte.Domain.Enums;

/// <summary>How a subscription refund reaches the studio (W1 S4b). Stripe: refunded through Stripe (Status follows
/// Stripe's answer). BankTransfer: owed by TattooOS and paid by hand (POK has no subscription refund endpoint): Pending
/// means owed, Succeeded means paid (PaidAt, PaidByUserId, TransferReference); Failed is not used.</summary>
public enum RefundMethod
{
    Stripe,
    BankTransfer,
}
