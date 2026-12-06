namespace Pena_e_Arte.Application.Billing.PokSubscriptions;

/// <summary>
/// When the launch offer ends (W1 S5a, O3; contracts §6, the offer-date form): 00:00 Europe/Tirane on the same calendar
/// day one month after launch; a day that month doesn't have rolls to the 1st of the month after. Launch = the day
/// production starts billing through POK (runbook step 7.2). The page names the day before as the "last day".
/// Runbook step 7.4 runs this and proposes the result as <c>LaunchOffer__EndsAtUtc</c>; nothing calls it at runtime.
/// </summary>
public static class LaunchOfferEnd
{
    public const string TiraneTimeZoneId = "Europe/Tirane";

    /// <summary>The offer's end as a UTC instant, for a launch on <paramref name="launchDayTirane"/> (a Tirana date).</summary>
    public static DateTime FromLaunchDay(DateOnly launchDayTirane)
    {
        DateOnly firstOfNextMonth = new DateOnly(launchDayTirane.Year, launchDayTirane.Month, 1).AddMonths(1);
        int daysInNextMonth = DateTime.DaysInMonth(firstOfNextMonth.Year, firstOfNextMonth.Month);
        DateOnly endDay = launchDayTirane.Day <= daysInNextMonth
            ? new DateOnly(firstOfNextMonth.Year, firstOfNextMonth.Month, launchDayTirane.Day)
            : firstOfNextMonth.AddMonths(1); // e.g. 31 Jan -> no 31 Feb -> 1 Mar

        // Midnight is never inside a European DST gap (the switch happens at 02:00/03:00), so this local time always exists.
        TimeZoneInfo tirane = TimeZoneInfo.FindSystemTimeZoneById(TiraneTimeZoneId);
        DateTime localMidnight = endDay.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        return TimeZoneInfo.ConvertTimeToUtc(localMidnight, tirane);
    }
}
