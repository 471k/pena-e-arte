using Pena_e_Arte.Application.Billing.PokSubscriptions;

namespace Pena_e_Arte.Application.Legal;

/// <summary>
/// The times around the day a legal text changes (PRIVACY-NOTICE, N2). Both are midnights in Tirana, like the launch
/// offer's end (<see cref="LaunchOfferEnd"/>).
/// </summary>
/// <param name="EffectiveDate">The day the new text is published, a date in Tirana.</param>
public sealed record PolicyNoticeSchedule(DateOnly EffectiveDate)
{
    /// <summary>Full days between the last email and the change (Legal, 24 December 2026).</summary>
    public const int NoticeDays = 7;

    private static readonly TimeZoneInfo Tirane = TimeZoneInfo.FindSystemTimeZoneById(LaunchOfferEnd.TiraneTimeZoneId);

    /// <summary>The notice in the app is over from here on.</summary>
    public DateTime EffectiveAtUtc => MidnightUtc(EffectiveDate);

    /// <summary>No email goes out from here on.</summary>
    public DateTime EmailDeadlineUtc => MidnightUtc(EffectiveDate.AddDays(-NoticeDays));

    /// <summary>
    /// The first day the text can change if the first emails go out on <paramref name="firstSendDay"/> (a UTC day, like the
    /// daily limit): the days it takes to reach everyone, then the seven days of notice.
    /// </summary>
    public static DateOnly EarliestEffectiveDate(int accounts, int maxPerDay, DateOnly firstSendDay)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(accounts);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxPerDay, 1);
        int sendingDays = (int)Math.Ceiling(accounts / (decimal)maxPerDay);
        return firstSendDay.AddDays(sendingDays + NoticeDays);
    }

    // Midnight is never inside a European change of the clocks (02:00/03:00), so this local time always exists once.
    private static DateTime MidnightUtc(DateOnly day) =>
        TimeZoneInfo.ConvertTimeToUtc(day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified), Tirane);
}
