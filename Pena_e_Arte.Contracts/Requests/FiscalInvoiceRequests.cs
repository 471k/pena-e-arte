namespace Pena_e_Arte.Contracts.Requests;

/// <summary>RUN17 (D4): the NIVF SelfCare gave the fiscal invoice, and its issue date.</summary>
public record RecordFiscalInvoiceRequest(string Nivf, DateOnly IssuedOn);

/// <summary>RUN17 (D6): whether an item needs a fiscal invoice; a reason when it doesn't.</summary>
public record SetFiscalInvoiceNeededRequest(bool Needed, string? Reason);
