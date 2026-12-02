using Microsoft.Extensions.Logging;

namespace Pena_e_Arte.Application.Billing;

/// <summary>
/// D7: the yearly saving shown next to a plan, from its active Monthly and Yearly prices. Shared by the admin's
/// and the owner's plan reads (GetPlatformPlansHandler, GetOwnerPlansHandler) so the two can never disagree.
/// </summary>
internal static class PlanYearlySaving
{
    /// <summary>
    /// (saving, months free), or (null, null) when either price is missing, Monthly is 0, or the Yearly price
    /// saves nothing against twelve Monthly payments (logged as a warning: a catalogue mistake to fix).
    /// </summary>
    public static (decimal? Amount, decimal? MonthsFree) For(Guid planId, decimal? monthly, decimal? yearly, ILogger logger)
    {
        if (monthly is not decimal monthlyPrice || yearly is not decimal yearlyPrice || monthlyPrice == 0)
            return (null, null);

        decimal saving = monthlyPrice * 12 - yearlyPrice;
        decimal? monthsFree = YearlySavingCalculator.MonthsFree(monthlyPrice, yearlyPrice);
        if (monthsFree is null)
        {
            logger.LogWarning(
                "Plan {PlanId} yearly price does not save against monthly (computed saving {Saving})",
                planId, saving);
            return (null, null);
        }

        return (saving, monthsFree);
    }
}
