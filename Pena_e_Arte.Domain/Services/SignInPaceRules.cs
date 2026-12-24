namespace Pena_e_Arte.Domain.Services;

/// <summary>
/// How wrong passwords slow the next try down. The numbers live here only: <c>RedisSignInPace</c> hands them to its
/// script. An account is never locked by wrong passwords, and a correct one starts the count again.
/// </summary>
public static class SignInPaceRules
{
    /// <summary>From this try in a row, for one email from one network, every wrong one is followed by a wait.</summary>
    public const int PairStartsAt = 5;

    /// <summary>The same for one email from everywhere together.</summary>
    public const int AccountStartsAt = 30;

    /// <summary>How long a count is kept after the last try.</summary>
    public static readonly TimeSpan CountKeptFor = TimeSpan.FromHours(24);

    /// <summary>A wait this long is worth a line in the log.</summary>
    public static readonly TimeSpan LoggedFrom = TimeSpan.FromMinutes(4);

    /// <summary>The first wait, the second, and so on; the last one repeats.</summary>
    public static IReadOnlyList<TimeSpan> Waits { get; } =
        [.. new[] { 30, 60, 120, 240, 480, 900 }.Select(seconds => TimeSpan.FromSeconds(seconds))];

    /// <summary>The wait that follows this many tries in a row, when waits start at <paramref name="startsAt"/>.</summary>
    public static TimeSpan WaitAfter(int tries, int startsAt) =>
        tries < startsAt ? TimeSpan.Zero : Waits[Math.Min(tries - startsAt, Waits.Count - 1)];
}
