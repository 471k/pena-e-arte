namespace Pena_e_Arte.Domain.Enums;

/// <summary>How a subscription refund reaches the studio (W1 S4b). Stripe: history since W9 (9 Dec 2026), a refund
/// that went through Stripe; the member stays because rows store it (as text) and it is the column's default; no
/// new refund uses it. BankTransfer: owed by TattooOS and paid by hand (POK has no subscription refund endpoint): Pending
/// means owed, Succeeded means paid (PaidAt, PaidByUserId, TransferReference); Failed is not used.</summary>
public enum RefundMethod
{
    Stripe,
    BankTransfer,
}
