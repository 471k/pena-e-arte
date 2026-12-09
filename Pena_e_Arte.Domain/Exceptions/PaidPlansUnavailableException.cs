namespace Pena_e_Arte.Domain.Exceptions;

/// <summary>
/// W9: this environment runs with <c>Billing:Provider = None</c>, so nothing that needs POK Subscriptions can be
/// done here (a paid checkout, a plan change, a card change, a payment retry). The API answers 422 with the code
/// <c>PAID_PLANS_UNAVAILABLE</c>, like the "card payments aren't available" refusal of the card-deposit switch
/// (a <see cref="BusinessRuleViolationException"/>).
/// </summary>
public sealed class PaidPlansUnavailableException() : BusinessRuleViolationException(DefaultMessage)
{
    public const string DefaultMessage = "Paid plans can't be bought in this environment.";
}
