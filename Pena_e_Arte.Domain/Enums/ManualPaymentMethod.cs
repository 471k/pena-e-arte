namespace Pena_e_Arte.Domain.Enums;

/// <summary>
/// RUN18 add-on (CASH-INVOICE-TIMING, D1): how a studio paid for a manual activation. It decides the invoice deadline:
/// a cash payment is invoiced at the moment of payment (a cash invoice fiscalised then and handed to the studio), a bank
/// transfer within 72 hours of receipt. Stored as its name; no zero member, so "not recorded" is null, never a default.
/// </summary>
public enum ManualPaymentMethod
{
    Cash = 1,
    BankTransfer = 2,
}
