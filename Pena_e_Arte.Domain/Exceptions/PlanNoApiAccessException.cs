namespace Pena_e_Arte.Domain.Exceptions;

/// <summary>
/// E9 gap 6 (9 Dec 2026): a call made with a studio API key while the studio's plan does not include API access (Free,
/// or no plan). The key is kept and works again on a plan that includes API access. The API answers 402 with the code
/// <c>PLAN_NO_API_ACCESS</c> (the plan-limit 402 shape: status, message, code).
/// </summary>
public sealed class PlanNoApiAccessException() : DomainException(DefaultMessage)
{
    public const string Code = "PLAN_NO_API_ACCESS";

    public const string DefaultMessage =
        "This studio's plan does not include API access. The API key is kept and works again after an upgrade.";
}
