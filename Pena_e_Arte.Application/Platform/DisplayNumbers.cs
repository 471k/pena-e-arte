namespace Pena_e_Arte.Application.Platform;

/// <summary>
/// The one rule for the usage and growth figures the product shows next to a plan or on the admin pages (PB7): each
/// is worked out in <see cref="decimal"/> from exact inputs and rounded ONCE, to one decimal, a half rounded up.
/// The same reasoning as <see cref="Pena_e_Arte.Application.Public.RatingDisplay"/>: on a double most one-decimal
/// midpoints are not midpoints at all, and <c>Math.Round</c>'s default mode rounds a half to the even digit, so
/// exactly 0.25 GB (268,435,456 bytes) showed as 0.2.
/// <para>These are display figures only. Nothing compares them with a plan limit: the limit check
/// (<c>PlanLimitService.EnsureWithinLimitAsync</c>) compares whole bytes with whole bytes.</para>
/// </summary>
public static class DisplayNumbers
{
    private const decimal BytesPerGb = 1024m * 1024m * 1024m;

    /// <summary>Storage in GB to one decimal, a half rounded up.</summary>
    public static decimal StorageGb(long bytes) =>
        Math.Round(bytes / BytesPerGb, 1, MidpointRounding.AwayFromZero);

    /// <summary>Change from <paramref name="before"/> to <paramref name="now"/> in percent, to one decimal, a half
    /// rounded away from zero; null when there is nothing to compare with.</summary>
    public static decimal? PercentChange(decimal now, decimal before) =>
        before == 0
            ? null
            : Math.Round((now - before) / before * 100m, 1, MidpointRounding.AwayFromZero);
}
