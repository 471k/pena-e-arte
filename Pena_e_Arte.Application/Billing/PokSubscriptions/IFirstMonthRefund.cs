namespace Pena_e_Arte.Application.Billing.PokSubscriptions;

/// <summary>
/// The first-month refund (W1 S4d, D21): a POK card studio cancelling during its first paid period gets that first
/// charge back in full, by bank transfer, once per studio, and its plan ends now. Read from
/// <c>Billing:FirstMonthRefund:Enabled</c>; <b>off in every environment</b> until the lawyer's Terms line (L12) is in and
/// Phi switches it on (H-new-4). Off = no change anywhere.
/// </summary>
public interface IFirstMonthRefund
{
    bool Enabled { get; }
}
