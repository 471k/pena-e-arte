namespace Pena_e_Arte.Contracts.Responses;

/// <summary>
/// What an admin cancellation will do, shown before it is confirmed (slice 8 phase 3, D03). Built by the same rule the
/// cancel command applies (AdminCancellationQuotes), and sent back with the cancel so the server can refuse a stale one.
/// <para>Cancellation by an admin is immediate: the subscription becomes Cancelled now, whatever the interval.</para>
/// <para>RefundApplies is true only for a POK card plan with a charge to refund against; otherwise every rule
/// refunds nothing and no refund row is written. FormulaRefund / FullRefund are what "formula" and "full" would refund;
/// "none" is always 0.</para>
/// </summary>
public record AdminCancellationQuoteResponse(
    string Status,
    string? PlanName,
    string BillingInterval,
    // Always false since W9 (9 Dec 2026). Kept for browser tabs on a bundle from before W9; it can go after one release.
    bool BilledThroughStripe,
    bool RefundApplies,
    string? Currency,
    decimal FormulaRefund,
    decimal FullRefund,
    int? MonthsUsed,
    decimal? AmountPaid,
    Guid? InvoiceId,
    // W1 S4a: who bills the plan, so the admin dialog can word the cancel: "Pok" (POK cancels it now and refunds
    // nothing automatically) or "None" (cash, transfer, the Free plan, a trial). W9: never "Stripe".
    string Provider = "None");
