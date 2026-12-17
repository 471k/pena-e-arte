namespace Pena_e_Arte.Contracts.Responses;

/// <summary>RUN17 (D3): the platform admin's "Invoices to issue" list, with the counts of the period shown. With an open
/// filter (Open, Due or Overdue) only due and overdue items are read, so Issued and NotNeeded count 0 there.</summary>
public record InvoicesToIssueResponse(IReadOnlyList<InvoiceToIssueResponse> Items, InvoiceCountsResponse Counts);

public record InvoiceCountsResponse(int Due, int Overdue, int Issued, int NotNeeded);

/// <summary>The admin menu's badge: items due or overdue.</summary>
public record InvoicesToIssueCountResponse(int Open, int Overdue);

/// <param name="Kind">"Charge", "Refund" (a corrective invoice for <paramref name="CorrectsSourceId"/>) or "ManualActivation".</param>
/// <param name="Status">"Due", "Overdue", "Issued" or "NotNeeded".</param>
/// <param name="AmountLek">The amount in lek: the amount itself for a lek charge, converted at <paramref name="Rate"/> (Bank
/// of Albania, <paramref name="RateDate"/>) for a euro one; null when no rate is stored for it.</param>
/// <param name="PaymentMethod">RUN18 add-on: on a manual activation, "Cash" (invoice due at once) or "BankTransfer" (72
/// hours); null when not recorded (older activations) and on every other kind.</param>
public record InvoiceToIssueResponse(
    string Kind,
    Guid SourceId,
    Guid StudioId,
    string StudioName,
    bool IsTestStudio,
    DateTime ReceivedAt,
    DateTime DueBy,
    string Status,
    InvoiceBuyerResponse Buyer,
    string? PlanName,
    string? Interval,
    DateTime? PeriodStart,
    DateTime? PeriodEnd,
    decimal Amount,
    string Currency,
    decimal? AmountLek,
    decimal? Rate,
    DateOnly? RateDate,
    Guid? CorrectsSourceId,
    string? CorrectsNivf,
    string? Nivf,
    DateOnly? IssuedOn,
    DateTime? RecordedAt,
    string? NotNeededReason,
    string? PaymentMethod = null);

/// <summary>The buyer the invoice names. For an issued item, as recorded with its NIVF (<paramref name="FromIssuedRecord"/>);
/// otherwise the studio's current details. <paramref name="PersonalNumber"/> is the full number, only on a due or overdue
/// item and only in this admin list (D2); <paramref name="PersonalNumberUnreadable"/> says it is stored but could not be
/// decrypted.</summary>
public record InvoiceBuyerResponse(
    bool IsComplete,
    bool FromIssuedRecord,
    string? Name,
    string? Address,
    string IdKind,
    string? Nipt,
    string? PersonalNumber,
    string? PersonalNumberLast3,
    bool PersonalNumberUnreadable);
