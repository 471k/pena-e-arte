using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;

namespace Pena_e_Arte.Domain.Services;

/// <summary>
/// POK's refund age limit and the booking rule that keeps card deposits inside it (2 Dec 2026, option 1).
///
/// POK refuses to refund an SDK order more than 55 days old: staging answered HTTP 400 "SDKORDER NOT ELIGIBLE FOR
/// REFUND AFTER 55 DAYS" on day 60 after capture, having accepted the same refund on day 14 and day 30 (ST1). POK's
/// documentation doesn't mention it, and doesn't say what the 55 days count from (asked in the POK email, Q26). So a
/// card deposit is never taken more than <see cref="CardDepositMaxDaysAhead"/> days before its appointment, which
/// keeps every cancellation before the start inside POK's window with a 5-day margin for POK's counting.
///
/// Every limit compares UTC instants (whole multiples of 24 hours), never studio-local dates. Pure: no database, no
/// provider, no clock. Every caller passes its own "now", so a preview and its commit share one function:
/// <list type="bullet">
/// <item>booking: CreateAppointmentCoreAsync and both slot lists (<see cref="LatestCardDepositStart"/>);</item>
/// <item>minting a card order: CreateDepositPaymentHandler.ResolveOrCreateHoldAsync and CreatePaymentIntentHandler
/// (<see cref="CardPaymentOpensAt"/>);</item>
/// <item>moving a booking with a paid card deposit: <see cref="RescheduleEligibility.LatestNewStart"/>;</item>
/// <item>refunding: the cancellation, its preview, the owner's refund (<see cref="IsOpen"/>,
/// <see cref="BlocksRefund"/>).</item>
/// </list>
/// A fixed platform limit, not a studio setting: a deliberate divergence forced by POK (architecture.md Decisions Log,
/// 2 Dec 2026). Booking platforms let each business choose a window of months; a studio-chosen window capped at 50
/// days while card deposits are on is in the backlog.
/// </summary>
public static class CardRefundWindow
{
    /// <summary>How old a POK SDK order can be and still be refunded (measured on staging, 2 Dec 2026).</summary>
    public const int PokRefundWindowDays = 55;

    /// <summary>The furthest ahead of its appointment a card deposit is taken: POK's window less a 5-day margin.</summary>
    public const int CardDepositMaxDaysAhead = 50;

    /// <summary>How long a minted card order stays payable (POK's expiresAfterMinutes). Every order the app mints uses
    /// it, so <see cref="Payment.HoldExpiresAt"/> minus this is when the current order was minted.</summary>
    public const int OrderLifetimeMinutes = 1440;

    private static readonly TimeSpan RefundWindow = TimeSpan.FromDays(PokRefundWindowDays);
    private static readonly TimeSpan DepositHorizon = TimeSpan.FromDays(CardDepositMaxDaysAhead);

    /// <summary>
    /// The earliest known time of the payment's current POK order, which every age limit measures from. PaidAt alone
    /// is when the app learned of the charge, which can be later than when POK charged the card: a heal after a missed
    /// webhook sets it, and a legacy held deposit was captured days after POK created the order. So:
    /// HoldExpiresAt − <see cref="OrderLifetimeMinutes"/> (the mint of the current order) when set, else PaidAt, else
    /// CreatedAt.
    /// </summary>
    public static DateTime OrderAnchor(Payment payment) =>
        payment.HoldExpiresAt?.AddMinutes(-OrderLifetimeMinutes)
        ?? payment.PaidAt
        ?? payment.CreatedAt;

    /// <summary>True while POK can still refund this payment's order to the card: at most
    /// <see cref="PokRefundWindowDays"/> × 24 h after <see cref="OrderAnchor"/>.</summary>
    public static bool IsOpen(Payment payment, DateTime nowUtc) =>
        nowUtc - OrderAnchor(payment) <= RefundWindow;

    /// <summary>
    /// True when a cancellation's decision needs a card refund that POK would now refuse. The cancellation and its
    /// preview both ask this after <see cref="CancellationOutcome.Decide"/>, so the dialog and the save agree. A held
    /// deposit is released, not refunded, so only the Refund action is affected.
    /// </summary>
    public static bool BlocksRefund(CancellationDecision decision, Payment? payment, DateTime nowUtc) =>
        decision.ProviderAction == CancellationProviderAction.Refund
        && payment is not null
        && !IsOpen(payment, nowUtc);

    /// <summary>The latest appointment start a card deposit can be taken for now: now + 50 × 24 h.</summary>
    public static DateTime LatestCardDepositStart(DateTime nowUtc) => nowUtc + DepositHorizon;

    /// <summary>True when a card deposit can be taken now for an appointment at <paramref name="appointmentStartUtc"/>:
    /// it starts at most 50 × 24 h from now.</summary>
    public static bool CanTakeCardDepositFor(DateTime appointmentStartUtc, DateTime nowUtc) =>
        appointmentStartUtc - nowUtc <= DepositHorizon;

    /// <summary>When a card deposit for this appointment can first be taken: its start − 50 × 24 h.</summary>
    public static DateTime CardPaymentOpensAt(DateTime appointmentStartUtc) => appointmentStartUtc - DepositHorizon;

    /// <summary>For the client's own reads: when card payment of a deposit due opens, while it is still in the future;
    /// null when no deposit is due or card payment is already open. Whether the studio takes cards at all is the
    /// page's payment-capabilities check, not this.</summary>
    public static DateTime? CardPaymentOpensLater(decimal depositAmount, DateTime appointmentStartUtc, DateTime nowUtc) =>
        depositAmount > 0m && !CanTakeCardDepositFor(appointmentStartUtc, nowUtc)
            ? CardPaymentOpensAt(appointmentStartUtc)
            : null;

    /// <summary>
    /// A card deposit the platform may still have to refund through POK: card, with a POK order, and charged (Paid,
    /// or Refunded with part of it still kept). Cash, held (Captured) and never-paid rows aren't.
    /// </summary>
    public static bool IsRefundableCardDeposit(Payment? payment) =>
        payment is { Method: ClientPaymentMethod.Card, ProviderReferenceId: { Length: > 0 } }
        && (payment.Status == PaymentStatus.Paid
            || (payment.Status == PaymentStatus.Refunded && payment.RefundedAmount is decimal refunded && refunded < payment.Amount));

    /// <summary>The latest start a booking holding this card deposit may move to: <see cref="OrderAnchor"/> + 50 × 24 h,
    /// so a cancellation before the new start is still inside POK's window.</summary>
    public static DateTime LatestStartFor(Payment payment) => OrderAnchor(payment) + DepositHorizon;
}
