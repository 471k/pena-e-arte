namespace Pena_e_Arte.Application.SupportAssistant;

/// <summary>
/// How many AI answers someone may still have (P17, D5). A place is taken before the model is called, in one step that
/// can't be passed twice, so many questions at once can't share the last one; a failed call gives it back.
/// </summary>
public interface ISupportQuota
{
    Task<SupportQuotaPlace> TakeAsync(SupportCaller caller);

    Task GiveBackAsync(SupportQuotaPlace place);
}

/// <param name="Full">The name of the reply when there is no place left; null when one was taken.</param>
/// <param name="Pools">What was counted, exactly as it was counted, so that the same is given back after midnight too.</param>
public sealed record SupportQuotaPlace(string? Full, IReadOnlyList<string> Pools, string Period)
{
    public const string FullForStudio = "quotaStudio";
    public const string FullForPerson = "quotaPersonal";

    /// <summary>Nobody's own limit is used up: the one for everyone is, or the month's ceiling. "quotaGuest" is the only
    /// reply that says just that ("I can't take more questions right now").</summary>
    public const string FullForEveryone = "quotaGuest";

    /// <summary>The admin isn't counted.</summary>
    public static readonly SupportQuotaPlace Unlimited = new(null, [], string.Empty);

    public static SupportQuotaPlace None(string reply) => new(reply, [], string.Empty);
}
