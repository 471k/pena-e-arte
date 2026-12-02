namespace Pena_e_Arte.Domain.Exceptions;

/// <summary>
/// POK can no longer refund this card payment: its order is older than POK's refund window
/// (<see cref="Services.CardRefundWindow.PokRefundWindowDays"/> days). Thrown by the pre-checks (cancellation, owner
/// refund) and by the POK provider when POK itself refuses for that reason. Mapped to 422 with code
/// CARD_REFUND_WINDOW_CLOSED. The message never carries the POK order id (POK's public read serves the whole order
/// to anyone holding it).
/// </summary>
public sealed class CardRefundWindowClosedException(string? message = null)
    : DomainException(message ?? StaffMessage)
{
    /// <summary>For the studio: what happened and what to do instead.</summary>
    public const string StaffMessage =
        "POK can only refund a card payment within 55 days, and this one is older, so it can't go back to the card. " +
        "Pay the client back another way (cash or bank transfer).";

    /// <summary>
    /// For the studio, when the refund was part of a cancellation: option 1 (2 Dec 2026) refuses the cancellation
    /// itself, so it says the booking stays as it is and how to get it closed (an open question for Desktop and Phi).
    /// </summary>
    public const string StaffCancelMessage =
        StaffMessage + " For now this booking can't be cancelled in TattooOS, so nothing was changed. " +
        "Use Send feedback so it can be closed.";

    /// <summary>For a client: never the studio's instructions.</summary>
    public const string ClientMessage =
        "This deposit can't go back to your card any more. Please contact the studio.";
}
