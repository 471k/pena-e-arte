namespace Pena_e_Arte.Infrastructure.Services;

/// <summary>
/// SubscriptionLifecycleSweepJob's switch, same pattern as OrphanedObjectSweepOptions. Report-only by default:
/// with no value, or any value other than "Apply", the job writes nothing and logs what it would move.
/// Set per environment as SubscriptionLifecycleSweep__Mode=Apply. Production moves to Apply only on Phi's go
/// (28 Nov spec), after its report-only counts have been read.
/// </summary>
public class SubscriptionLifecycleSweepOptions
{
    public const string Section = "SubscriptionLifecycleSweep";

    public string? Mode { get; init; }
}
