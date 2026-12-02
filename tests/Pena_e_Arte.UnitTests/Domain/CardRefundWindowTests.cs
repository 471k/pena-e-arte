using FluentAssertions;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Services;

namespace Pena_e_Arte.UnitTests.Services;

/// <summary>
/// POK's 55-day refund window and the 50-day card-deposit rule (2 Dec 2026, option 1): every limit at exactly its
/// boundary and one second past it, and the A2 anchor (the mint of the current order, not PaidAt).
/// </summary>
public class CardRefundWindowTests
{
    private static readonly DateTime Now = new(2027, 3, 10, 12, 0, 0, DateTimeKind.Utc);
    private static readonly TimeSpan FiftyDays = TimeSpan.FromDays(50);
    private static readonly TimeSpan FiftyFiveDays = TimeSpan.FromDays(55);
    private static readonly TimeSpan OneSecond = TimeSpan.FromSeconds(1);

    private static Payment Charged(DateTime mintedAt, DateTime? paidAt = null) => new()
    {
        Method = ClientPaymentMethod.Card,
        Status = PaymentStatus.Paid,
        ProviderReferenceId = "pok-order",
        Amount = 50m,
        Currency = "EUR",
        HoldExpiresAt = mintedAt.AddMinutes(CardRefundWindow.OrderLifetimeMinutes),
        PaidAt = paidAt ?? mintedAt,
    };

    [Fact]
    public void TheConstants_AreThePokWindowAndAFiveDayMargin()
    {
        CardRefundWindow.PokRefundWindowDays.Should().Be(55);
        CardRefundWindow.CardDepositMaxDaysAhead.Should().Be(50);
        CardRefundWindow.OrderLifetimeMinutes.Should().Be(1440, "every minted order is payable for 24 h");
    }

    // ── A2: the anchor ──────────────────────────────────────────────────────

    [Fact]
    public void TheAnchor_IsTheMintOfTheCurrentOrder_NotWhenTheAppLearnedOfTheCharge()
    {
        // A healed row: POK charged the card on the mint day, the webhook was missed, and a heal set PaidAt 6 days later.
        DateTime minted = Now - TimeSpan.FromDays(56);
        Payment healed = Charged(minted, paidAt: minted.AddDays(6));

        CardRefundWindow.OrderAnchor(healed).Should().Be(minted);
        CardRefundWindow.IsOpen(healed, Now).Should().BeFalse("56 days after the mint, although only 50 after PaidAt");
    }

    [Fact]
    public void WithoutHoldExpiresAt_TheAnchorIsPaidAt_ThenCreatedAt()
    {
        DateTime paid = Now.AddDays(-10);
        Payment legacy = new() { PaidAt = paid, CreatedAt = paid.AddDays(-3) };
        CardRefundWindow.OrderAnchor(legacy).Should().Be(paid);

        Payment neverPaid = new() { CreatedAt = paid.AddDays(-3) };
        CardRefundWindow.OrderAnchor(neverPaid).Should().Be(paid.AddDays(-3));
    }

    // ── POK's 55-day refund window ─────────────────────────────────────────

    [Fact]
    public void TheRefundWindow_IsOpenAtExactly55Days_AndClosedOneSecondLater()
    {
        CardRefundWindow.IsOpen(Charged(Now - FiftyFiveDays), Now).Should().BeTrue();
        CardRefundWindow.IsOpen(Charged(Now - FiftyFiveDays - OneSecond), Now).Should().BeFalse();
    }

    [Theory]
    [InlineData(CancellationProviderAction.Refund, true)]
    [InlineData(CancellationProviderAction.ReleaseHold, false)]
    [InlineData(CancellationProviderAction.CaptureWhole, false)]
    [InlineData(CancellationProviderAction.CaptureKeptShare, false)]
    [InlineData(CancellationProviderAction.None, false)]
    public void OnlyARefund_IsBlockedByTheWindow(CancellationProviderAction action, bool blocked)
    {
        Payment old = Charged(Now - FiftyFiveDays - OneSecond);
        CancellationDecision decision = new(action, 50m, 0m, null, null, CancellationClientOutcome.FullyRefunded);

        CardRefundWindow.BlocksRefund(decision, old, Now).Should().Be(blocked);
        CardRefundWindow.BlocksRefund(decision, Charged(Now - FiftyFiveDays), Now).Should().BeFalse();
    }

    // ── The 50-day card-deposit rule ───────────────────────────────────────

    [Fact]
    public void ACardDeposit_CanBeTakenExactly50DaysAhead_ButNotOneSecondMore()
    {
        CardRefundWindow.CanTakeCardDepositFor(Now + FiftyDays, Now).Should().BeTrue();
        CardRefundWindow.CanTakeCardDepositFor(Now + FiftyDays + OneSecond, Now).Should().BeFalse();
        CardRefundWindow.LatestCardDepositStart(Now).Should().Be(Now + FiftyDays);
    }

    [Fact]
    public void CardPaymentOpens50DaysBeforeTheStart()
    {
        DateTime start = Now.AddDays(70);
        CardRefundWindow.CardPaymentOpensAt(start).Should().Be(start - FiftyDays);
        CardRefundWindow.CanTakeCardDepositFor(start, CardRefundWindow.CardPaymentOpensAt(start)).Should().BeTrue();
    }

    [Fact]
    public void CardPaymentOpensLater_OnlyForADepositDue_AndOnlyWhileStillAhead()
    {
        DateTime start = Now + FiftyDays + OneSecond;
        CardRefundWindow.CardPaymentOpensLater(50m, start, Now).Should().Be(start - FiftyDays);
        CardRefundWindow.CardPaymentOpensLater(0m, start, Now).Should().BeNull("no deposit is due");
        CardRefundWindow.CardPaymentOpensLater(50m, Now + FiftyDays, Now).Should().BeNull("card payment is open");
    }

    // ── Moving a booking with a charged card deposit ───────────────────────

    [Fact]
    public void ABookingWithAChargedCardDeposit_MovesUpTo50DaysAfterTheMint_ButNotOneSecondMore()
    {
        DateTime minted = Now.AddDays(-10);
        Payment paid = Charged(minted);

        RescheduleEligibility.LatestNewStart(paid).Should().Be(minted + FiftyDays);
        RescheduleEligibility.IsWithinCardDepositLimit(paid, minted + FiftyDays).Should().BeTrue();
        RescheduleEligibility.IsWithinCardDepositLimit(paid, minted + FiftyDays + OneSecond).Should().BeFalse();
    }

    public static TheoryData<string, Payment?, bool> RefundableCases() => new()
    {
        { "no payment", null, false },
        { "charged card", Charged(Now), true },
        { "card partly refunded", new Payment { Method = ClientPaymentMethod.Card, Status = PaymentStatus.Refunded, ProviderReferenceId = "o", Amount = 50m, RefundedAmount = 20m }, true },
        { "card fully refunded", new Payment { Method = ClientPaymentMethod.Card, Status = PaymentStatus.Refunded, ProviderReferenceId = "o", Amount = 50m, RefundedAmount = 50m }, false },
        { "legacy full refund (no amount)", new Payment { Method = ClientPaymentMethod.Card, Status = PaymentStatus.Refunded, ProviderReferenceId = "o", Amount = 50m }, false },
        { "held card", new Payment { Method = ClientPaymentMethod.Card, Status = PaymentStatus.Captured, ProviderReferenceId = "o", Amount = 50m }, false },
        { "unpaid card", new Payment { Method = ClientPaymentMethod.Card, Status = PaymentStatus.Pending, ProviderReferenceId = "o", Amount = 50m }, false },
        { "cash received", new Payment { Method = ClientPaymentMethod.Cash, Status = PaymentStatus.Paid, Amount = 50m }, false },
        { "card, no reference", new Payment { Method = ClientPaymentMethod.Card, Status = PaymentStatus.Paid, Amount = 50m }, false },
    };

    [Theory]
    [MemberData(nameof(RefundableCases))]
    public void OnlyACardDepositStillOwedBack_LimitsAMove(string label, Payment? payment, bool limited)
    {
        CardRefundWindow.IsRefundableCardDeposit(payment).Should().Be(limited, label);
        (RescheduleEligibility.LatestNewStart(payment) is not null).Should().Be(limited, label);
    }
}
