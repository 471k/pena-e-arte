namespace Pena_e_Arte.Domain.Enums;

/// <summary>RUN17 (D3): what a fiscal invoice to issue is for. Stored by name (no 0 value, so no default can hide a
/// missing kind).</summary>
public enum FiscalInvoiceSourceKind
{
    /// <summary>A succeeded POK subscription charge (<c>SubscriptionInvoicePayment</c>).</summary>
    Charge = 1,

    /// <summary>A paid subscription refund (<c>SubscriptionRefund</c>): a corrective invoice for its charge.</summary>
    Refund = 2,

    /// <summary>A paid plan activated by the admin for cash (the revenue ledger row of
    /// <c>ActivateSubscriptionManuallyHandler</c>).</summary>
    ManualActivation = 3,
}
