namespace Pena_e_Arte.Application.Billing.PokSubscriptions;

/// <summary>
/// The launch offer (W1 S5a): 80% off for new subscriptions started before <see cref="EndsAtUtc"/>. Read from the
/// <c>LaunchOffer</c> config section; absent = no offer anywhere (checkout, public plans, owner plans). The end is a fixed
/// instant in the production overlay (<c>LaunchOffer__EndsAtUtc</c>), moved only on Phi's go and after reading counsel's
/// answer 3.3 (no countdown once it has been moved). A client never computes it.
/// The offer's amounts are never derived from <see cref="PercentOff"/>: they are the offer plans' own frozen prices.
/// </summary>
public interface ILaunchOffer
{
    /// <summary>The instant the offer closes (UTC), or null when no offer is configured.</summary>
    DateTime? EndsAtUtc { get; }

    /// <summary>The discount shown next to the offer prices (default 80). Display only.</summary>
    int PercentOff { get; }

    /// <summary>True while an offer is configured and <paramref name="nowUtc"/> is before its end (at the end = closed).</summary>
    bool IsOpen(DateTime nowUtc);
}
