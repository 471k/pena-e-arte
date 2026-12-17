namespace Pena_e_Arte.Domain.Exceptions;

/// <summary>
/// RUN17 (D1): a paid charge was asked for (POK checkout, POK plan change, manual activation) but the studio's business
/// details for the tax invoice are missing or incomplete. The API answers 422 with the code
/// <c>BILLING_DETAILS_REQUIRED</c>, so the page can show the details form instead of a bare message.
/// </summary>
public sealed class BillingDetailsRequiredException(string message = BillingDetailsRequiredException.OwnerMessage)
    : BusinessRuleViolationException(message)
{
    public const string OwnerMessage =
        "Add your business details for the tax invoice before you pay: your NIPT, or your personal number if your studio has no NIPT.";

    public const string AdminMessage =
        "Enter the studio's business details for the tax invoice before activating a paid plan.";
}
