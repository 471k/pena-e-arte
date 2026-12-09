using Microsoft.Extensions.Logging;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Infrastructure.Jobs;

/// <summary>
/// W9: every job that talks to POK Subscriptions asks this first. With <c>Billing:Provider = None</c> the job does
/// nothing and logs one Information line (an environment without POK must not fail its jobs every hour).
/// </summary>
internal static class PokJobSwitch
{
    /// <summary>True when the job must not run; the skip has been logged.</summary>
    public static bool Skips(IBillingProviderSettings billing, ILogger logger, string job)
    {
        if (billing.Provider == BillingProvider.Pok)
            return false;

        logger.LogInformation(
            "{Job}: skipped, Billing:Provider is None (no POK Subscriptions in this environment)", job);
        return true;
    }
}
