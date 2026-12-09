using FluentAssertions;
using NSubstitute;
using Pena_e_Arte.Application.Billing.Commands;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Billing;

/// <summary>
/// W9 (9 Dec 2026): POST /billing/subscription activates the Free plan only. A paid plan is bought through POK's
/// checkout (CreatePokSubscriptionCheckoutHandlerTests) or activated by the TattooOS team; here it is refused. The
/// tests of the Stripe subscription, the Stripe customer, the referral coupon and the first Stripe invoice went with
/// that code.
/// </summary>
public class CreateSubscriptionHandlerTests
{
    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly ICurrentTenant _tenant = Substitute.For<ICurrentTenant>();
    private readonly Guid _studioId = Guid.NewGuid();

    public CreateSubscriptionHandlerTests() => _tenant.StudioId.Returns(_studioId);

    private CreateSubscriptionHandler CreateSut() => new(_db, _tenant);

    private Task<SubscriptionResponse> ChooseAsync(Guid planId, string interval = "Monthly") =>
        CreateSut().Handle(new CreateSubscriptionCommand(new CreateSubscriptionRequest(planId, interval)), default);

    // ── The Free plan ────────────────────────────────────────────────────

    [Theory]
    [InlineData(SubscriptionStatus.Trialing)]
    [InlineData(SubscriptionStatus.GracePeriod)]
    [InlineData(SubscriptionStatus.PastDue)]
    [InlineData(SubscriptionStatus.Cancelled)]
    public async Task Handle_FreePlan_ActivatesTheSubscription_AndPersistsIt(SubscriptionStatus before)
    {
        Guid planId = await SeedPlan(priceMonthly: 0m);
        await SeedSubscription(before);

        SubscriptionResponse result = await ChooseAsync(planId);

        result.Status.Should().Be(SubscriptionStatus.Active.ToString());
        result.PlanId.Should().Be(planId);
        result.StripeSubscriptionId.Should().BeNull();
        Subscription stored = _db.Subscriptions.Single(s => s.StudioId == _studioId);
        stored.Status.Should().Be(SubscriptionStatus.Active);
        stored.PlanId.Should().Be(planId);
        stored.TrialExpiresAt.Should().BeNull();
    }

    [Fact]
    public async Task Handle_FreePlan_SetsFarFuturePeriodEnd()
    {
        Guid planId = await SeedPlan(priceMonthly: 0m);
        await SeedSubscription(SubscriptionStatus.Trialing);

        SubscriptionResponse result = await ChooseAsync(planId);

        result.CurrentPeriodEnd.Should().BeAfter(DateTime.UtcNow.AddYears(49));
    }

    [Fact]
    public async Task Handle_FreePlan_SnapshotsZeroBilledAmount()
    {
        Guid planId = await SeedPlan(priceMonthly: 0m);
        await SeedSubscription(SubscriptionStatus.Trialing);

        await ChooseAsync(planId);

        Subscription stored = _db.Subscriptions.Single(s => s.StudioId == _studioId);
        stored.BilledUnitAmount.Should().Be(0m);
        stored.BilledCurrency.Should().Be("eur");
    }

    [Fact]
    public async Task Handle_FreePlan_WritesNoLedgerEvent()
    {
        Guid planId = await SeedPlan(priceMonthly: 0m);
        await SeedSubscription(SubscriptionStatus.Trialing);

        await ChooseAsync(planId);

        _db.SubscriptionRevenueEvents.Should().BeEmpty();
    }

    // Nothing is discounted on Free, so no redemption is recorded and the code stays usable; the pending code on
    // the studio is cleared at this first plan choice, as before W9.
    [Fact]
    public async Task Handle_FreePlan_ClearsThePendingReferralCode_AndRecordsNoRedemption()
    {
        Guid planId = await SeedPlan(priceMonthly: 0m);
        Guid referralCodeId = await SeedActiveReferralCode();
        await SeedSubscription(SubscriptionStatus.Trialing, pendingReferralCodeId: referralCodeId);

        await ChooseAsync(planId);

        _db.Studios.Single(s => s.Id == _studioId).PendingReferralCodeId.Should().BeNull();
        _db.ReferralRedemptions.Should().BeEmpty();
        _db.ReferralCodes.Single(c => c.Id == referralCodeId).IsActive.Should().BeTrue();
    }

    [Fact]
    public async Task Handle_SoloStudioChoosingFree_KeepsIsSolo()
    {
        // IsSolo is never cleared by a plan choice: AcceptStudioJoinInviteCommand and
        // InviteSoloArtistToJoinCommand both hard-gate on it.
        Guid planId = await SeedPlan(priceMonthly: 0m);
        await SeedSubscription(SubscriptionStatus.Trialing, isSolo: true);

        await ChooseAsync(planId);

        _db.Studios.Single(s => s.Id == _studioId).IsSolo.Should().BeTrue();
    }

    // ── A paid plan is refused (W9) ──────────────────────────────────────
    // Before W9: a Stripe-linked price created a Stripe subscription, and a paid price with no Stripe link was
    // activated for a month with nothing paid. Both are gone. A stored Stripe price id changes nothing.

    [Theory]
    [InlineData(null, SubscriptionStatus.Trialing)]
    [InlineData(null, SubscriptionStatus.GracePeriod)]
    [InlineData("price_monthly_abc", SubscriptionStatus.Trialing)]
    public async Task Handle_PaidPlan_IsRefused_AndNothingChanges(string? storedStripePriceId, SubscriptionStatus before)
    {
        Guid planId = await SeedPlan(storedStripePriceId, priceMonthly: 49m);
        Guid referralCodeId = await SeedActiveReferralCode();
        await SeedSubscription(before, pendingReferralCodeId: referralCodeId);

        Func<Task> act = () => ChooseAsync(planId);

        (await act.Should().ThrowAsync<BusinessRuleViolationException>())
            .Which.Message.Should().Be(CreateSubscriptionHandler.PaidPlanMessage);
        _db.ChangeTracker.Clear();
        Subscription stored = _db.Subscriptions.Single(s => s.StudioId == _studioId);
        stored.Status.Should().Be(before);
        stored.PlanId.Should().BeNull();
        stored.StripeSubscriptionId.Should().BeNull();
        stored.BilledUnitAmount.Should().BeNull();
        Studio studio = _db.Studios.Single(s => s.Id == _studioId);
        studio.StripeCustomerId.Should().BeNull();
        studio.PendingReferralCodeId.Should().Be(referralCodeId, "a refused choice is not the studio's first plan choice");
        _db.SubscriptionRevenueEvents.Should().BeEmpty();
        _db.SubscriptionInvoicePayments.Should().BeEmpty();
    }

    [Fact]
    public void PaidPlanMessage_SendsTheOwnerToTheBillingPage()
    {
        CreateSubscriptionHandler.PaidPlanMessage.Should()
            .Be("This plan is paid by card. Choose it on the Billing page and continue to the payment page.");
    }

    // ── Refusals that were there before ──────────────────────────────────

    [Fact]
    public async Task Handle_PlanNotFound_ThrowsNotFoundException()
    {
        await SeedSubscription(SubscriptionStatus.Trialing);

        Func<Task> act = () => ChooseAsync(Guid.NewGuid());

        await act.Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task Handle_SubscriptionNotFound_ThrowsNotFoundException()
    {
        Guid planId = await SeedPlan(priceMonthly: 0m);

        Func<Task> act = () => ChooseAsync(planId);

        await act.Should().ThrowAsync<NotFoundException>();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(49)]
    public async Task Handle_AlreadyActiveSubscription_ThrowsBusinessRuleViolationException(int priceMonthly)
    {
        Guid planId = await SeedPlan(priceMonthly: priceMonthly);
        await SeedSubscription(SubscriptionStatus.Active);

        Func<Task> act = () => ChooseAsync(planId);

        await act.Should().ThrowAsync<BusinessRuleViolationException>()
            .WithMessage("*already has an active subscription*");
    }

    [Fact]
    public async Task Handle_NoActivePriceAtThatInterval_IsRefused()
    {
        Guid planId = await SeedPlan(priceMonthly: 0m);
        await SeedSubscription(SubscriptionStatus.Trialing);

        Func<Task> act = () => ChooseAsync(planId, "Yearly");

        await act.Should().ThrowAsync<BusinessRuleViolationException>()
            .WithMessage("*not available at that billing interval*");
    }

    // ── Seeds ────────────────────────────────────────────────────────────

    private async Task<Guid> SeedPlan(string? stripePriceIdMonthly = null, decimal priceMonthly = 49m)
    {
        Plan plan = new() { Name = priceMonthly == 0m ? "Free" : "Pro" };
        plan.Prices.Add(new PlanPrice
        {
            Interval = BillingInterval.Monthly,
            Price = priceMonthly,
            StripePriceId = stripePriceIdMonthly,
        });
        _db.Plans.Add(plan);
        await _db.SaveChangesAsync();
        return plan.Id;
    }

    private async Task<Guid> SeedActiveReferralCode()
    {
        ReferralCode code = new()
        {
            StudioId = Guid.NewGuid(),
            Code = "REFCODE1",
            IsActive = true,
        };
        _db.ReferralCodes.Add(code);
        await _db.SaveChangesAsync();
        return code.Id;
    }

    private async Task SeedSubscription(
        SubscriptionStatus status, Guid? pendingReferralCodeId = null, bool isSolo = false)
    {
        Studio studio = new()
        {
            Id = _studioId,
            Name = "Test Studio",
            Slug = "test-studio",
            City = "Lisboa",
            OwnerEmail = "owner@test.com",
            IsActive = true,
            IsSolo = isSolo,
            TrialExpiresAt = DateTime.UtcNow.AddDays(14),
            PendingReferralCodeId = pendingReferralCodeId,
        };
        _db.Studios.Add(studio);

        _db.Subscriptions.Add(new Subscription
        {
            StudioId = _studioId,
            Status = status,
            TrialExpiresAt = DateTime.UtcNow.AddDays(14),
            GracePeriodEnd = DateTime.UtcNow.AddDays(21),
            CurrentPeriodEnd = DateTime.UtcNow.AddDays(14)
        });
        await _db.SaveChangesAsync();
    }
}
