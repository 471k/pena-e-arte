namespace Pena_e_Arte.Domain.Enums;

/// <summary>S5b: where a launch-offer subscriber's move to the standard price stands (<c>LaunchOfferStepUp</c>).</summary>
public enum LaunchOfferStepUpState
{
    /// <summary>The row exists but the notice email has not been sent successfully yet.</summary>
    Pending,
    /// <summary>The notice was sent; the move waits for the first renewal at least a month later.</summary>
    Notified,
    /// <summary>The offer subscription ends at its period end and the standard price follows.</summary>
    Scheduled,
    /// <summary>The studio pays the standard price.</summary>
    Moved,
    /// <summary>The offer subscription ended and the standard price was not paid: Free, "Confirm with your card".</summary>
    FellBack,
    /// <summary>No move: the studio cancelled, changed plan or left the offer price before it was due.</summary>
    Skipped,
}
