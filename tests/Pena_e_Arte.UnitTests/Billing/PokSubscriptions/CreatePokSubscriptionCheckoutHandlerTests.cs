using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Pena_e_Arte.Application.Billing.PokSubscriptions;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.UnitTests.Helpers;
using Xunit;
using static Pena_e_Arte.UnitTests.Billing.PokSubscriptions.PokCheckoutTestData;

namespace Pena_e_Arte.UnitTests.Billing.PokSubscriptions;

// W1 S2 Phase 3: the owner's POK checkout. Refusals in order, reuse/replace of an earlier checkout, and the studio
// is never activated here.
public class CreatePokSubscriptionCheckoutHandlerTests
{
    private const string ConfirmUrl = "https://checkout.example.test/confirm/abc";

    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly ICurrentTenant _tenant = Substitute.For<ICurrentTenant>();
    private readonly IPokSubscriptionClient _pok = Substitute.For<IPokSubscriptionClient>();

    public CreatePokSubscriptionCheckoutHandlerTests()
    {
        _pok.CreateSubscriptionAsync(Merchant, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(PokSub("poksub-new-0001", "pending", confirmUrl: ConfirmUrl));
    }

    private CreatePokSubscriptionCheckoutHandler Sut(BillingProvider provider = BillingProvider.Pok, ILaunchOffer? offer = null) => new(
        _db, _tenant, _pok, PokTestSettings.Pok(Merchant, provider), offer ?? LaunchOfferTestData.Off, new FixedTimeProvider(Now),
        NullLogger<CreatePokSubscriptionCheckoutHandler>.Instance);

    private static CreatePokSubscriptionCheckoutCommand Solo(string interval = "Monthly") =>
        new(new CreatePokCheckoutRequest(PokPlanCatalog.SoloPlanId, interval));

    private Subscription SeedFor(string currency = "ALL", Action<Subscription>? shape = null)
    {
        (Studio studio, Subscription subscription, _, _) = Seed(_db, currency, shape);
        _tenant.StudioId.Returns(studio.Id);
        return subscription;
    }

    [Fact]
    public async Task A_trial_studio_gets_POKs_checkout_page_and_stays_trialing()
    {
        SeedFor();

        PokCheckoutResponse result = await Sut().Handle(Solo(), default);

        result.ConfirmUrl.Should().Be(ConfirmUrl);
        Subscription stored = await _db.Subscriptions.SingleAsync();
        stored.PokSubscriptionId.Should().Be("poksub-new-0001");
        stored.PokMerchantId.Should().Be(Merchant);
        stored.PokSubscriptionPlanId.Should().NotBeNull();
        stored.Status.Should().Be(SubscriptionStatus.Trialing);
        await _pok.Received(1).CreateSubscriptionAsync(Merchant, "pokplan-solo-all-m", stored.StudioId.ToString(),
            CreatePokSubscriptionCheckoutHandler.CheckoutExpiresAfterMinutes, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task An_EUR_studio_buys_the_EUR_plan()
    {
        SeedFor("eur");

        await Sut().Handle(Solo(), default);

        await _pok.Received(1).CreateSubscriptionAsync(Merchant, "pokplan-solo-eur-m", Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task In_Stripe_mode_the_endpoint_does_not_exist()
    {
        SeedFor();

        Func<Task> act = () => Sut(BillingProvider.Stripe).Handle(Solo(), default);

        await act.Should().ThrowAsync<NotFoundException>();
        await _pok.DidNotReceiveWithAnyArgs().CreateSubscriptionAsync(default!, default!, default!, default, default);
    }

    [Fact]
    public async Task The_Free_plan_or_an_unknown_plan_is_refused()
    {
        SeedFor();

        Func<Task> act = () => Sut().Handle(new CreatePokSubscriptionCheckoutCommand(new CreatePokCheckoutRequest(Guid.NewGuid(), "Monthly")), default);

        await act.Should().ThrowAsync<BusinessRuleViolationException>().WithMessage("*can't be bought by card*");
    }

    [Theory]
    [InlineData("")]
    [InlineData("USD")]
    public async Task A_studio_whose_currency_is_not_ALL_or_EUR_is_refused(string currency)
    {
        SeedFor(currency);

        Func<Task> act = () => Sut().Handle(Solo(), default);

        await act.Should().ThrowAsync<BusinessRuleViolationException>().WithMessage("*ALL or EUR*");
    }

    [Fact]
    public async Task A_live_Stripe_subscription_is_refused()
    {
        SeedFor(shape: s => { s.Status = SubscriptionStatus.Active; s.StripeSubscriptionId = "sub_stripe"; });

        Func<Task> act = () => Sut().Handle(Solo(), default);

        await act.Should().ThrowAsync<BusinessRuleViolationException>().WithMessage("*change plan*");
    }

    [Fact]
    public async Task A_Stripe_subscription_still_retrying_a_past_due_card_is_refused()
    {
        // W1 S3 rulings §2 (S2 gap): Stripe keeps retrying, so a POK checkout could charge the studio twice.
        SeedFor(shape: s => { s.Status = SubscriptionStatus.PastDue; s.StripeSubscriptionId = "sub_stripe"; });

        Func<Task> act = () => Sut().Handle(Solo(), default);

        await act.Should().ThrowAsync<BusinessRuleViolationException>().WithMessage("*still being retried*");
        await _pok.DidNotReceiveWithAnyArgs().CreateSubscriptionAsync(default!, default!, default!, default, default);
    }

    [Fact]
    public async Task A_running_cash_period_is_refused_until_it_ends()
    {
        SeedFor(shape: s => { s.Status = SubscriptionStatus.Active; s.BilledUnitAmount = 2000m; s.CurrentPeriodEnd = UtcNow.AddDays(5); });

        Func<Task> act = () => Sut().Handle(Solo(), default);

        await act.Should().ThrowAsync<BusinessRuleViolationException>().WithMessage("*paid period runs until*");
    }

    [Fact]
    public async Task An_activated_POK_subscription_is_refused()
    {
        SeedFor(shape: s =>
        {
            s.Status = SubscriptionStatus.Active; s.BilledUnitAmount = 2000m; s.CurrentPeriodEnd = UtcNow.AddDays(20);
            s.PokSubscriptionId = "poksub-live"; s.PokMerchantId = Merchant;
        });

        Func<Task> act = () => Sut().Handle(Solo(), default);

        await act.Should().ThrowAsync<BusinessRuleViolationException>().WithMessage("*change plan*");
    }

    [Fact]
    public async Task A_Free_studio_can_upgrade_and_retry_a_pending_checkout()
    {
        SeedFor(shape: s =>
        {
            s.Status = SubscriptionStatus.Active; s.BilledUnitAmount = 0m; s.CurrentPeriodEnd = UtcNow.AddYears(50);
        });

        await Sut().Handle(Solo(), default);
        _pok.GetSubscriptionAsync(Merchant, "poksub-new-0001", Arg.Any<CancellationToken>())
            .Returns(PokSub("poksub-new-0001", "pending", confirmUrl: ConfirmUrl));
        _db.ChangeTracker.Clear();

        PokCheckoutResponse again = await Sut().Handle(Solo(), default);

        again.ConfirmUrl.Should().Be(ConfirmUrl);
        await _pok.Received(1).CreateSubscriptionAsync(Merchant, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_plan_not_provisioned_on_the_active_merchant_is_refused()
    {
        SeedFor();

        Func<Task> act = () => Sut().Handle(new CreatePokSubscriptionCheckoutCommand(
            new CreatePokCheckoutRequest(PokPlanCatalog.StudioPlanId, "Monthly")), default);

        await act.Should().ThrowAsync<BusinessRuleViolationException>().WithMessage("*isn't available yet*");
    }

    [Fact]
    public async Task A_founding_row_is_never_used_by_checkout()
    {
        SeedFor();
        // Remove the regular ALL row: only the founding one is left for Solo monthly ALL.
        _db.PokSubscriptionPlans.RemoveRange(_db.PokSubscriptionPlans.Where(p => p.PokPlanId == "pokplan-solo-all-m"));
        await _db.SaveChangesAsync();

        Func<Task> act = () => Sut().Handle(Solo(), default);

        await act.Should().ThrowAsync<BusinessRuleViolationException>().WithMessage("*isn't available yet*");
    }

    [Fact]
    public async Task A_pending_checkout_for_another_plan_is_cancelled_before_a_new_one()
    {
        Guid otherRow = Guid.NewGuid();
        SeedFor(shape: s => { s.PokSubscriptionId = "poksub-old"; s.PokMerchantId = Merchant; s.PokSubscriptionPlanId = otherRow; });
        _pok.GetSubscriptionAsync(Merchant, "poksub-old", Arg.Any<CancellationToken>()).Returns(PokSub("poksub-old", "pending", confirmUrl: "https://old"));

        PokCheckoutResponse result = await Sut().Handle(Solo(), default);

        result.ConfirmUrl.Should().Be(ConfirmUrl);
        await _pok.Received(1).CancelSubscriptionAsync(Merchant, "poksub-old", false, Arg.Any<CancellationToken>());
        (await _db.Subscriptions.SingleAsync()).PokSubscriptionId.Should().Be("poksub-new-0001");
    }

    [Fact]
    public async Task If_POK_will_not_cancel_the_other_pending_checkout_no_second_one_is_created()
    {
        SeedFor(shape: s => { s.PokSubscriptionId = "poksub-old"; s.PokMerchantId = Merchant; s.PokSubscriptionPlanId = Guid.NewGuid(); });
        _pok.GetSubscriptionAsync(Merchant, "poksub-old", Arg.Any<CancellationToken>()).Returns(PokSub("poksub-old", "pending"));
        _pok.CancelSubscriptionAsync(Merchant, "poksub-old", false, Arg.Any<CancellationToken>())
            .ThrowsAsync(new PokSubscriptionRequestRejectedException(409, null));

        Func<Task> act = () => Sut().Handle(Solo(), default);

        await act.Should().ThrowAsync<BusinessRuleViolationException>().WithMessage("*open checkout*");
        await _pok.DidNotReceiveWithAnyArgs().CreateSubscriptionAsync(default!, default!, default!, default, default);
    }

    [Fact]
    public async Task A_paid_but_unconfirmed_checkout_is_never_replaced()
    {
        SeedFor(shape: s => { s.PokSubscriptionId = "poksub-paid"; s.PokMerchantId = Merchant; s.PokSubscriptionPlanId = Guid.NewGuid(); });
        _pok.GetSubscriptionAsync(Merchant, "poksub-paid", Arg.Any<CancellationToken>()).Returns(PokSub("poksub-paid", "active", cycles: 1));

        Func<Task> act = () => Sut().Handle(Solo(), default);

        await act.Should().ThrowAsync<BusinessRuleViolationException>().WithMessage("*still confirming*");
        await _pok.DidNotReceiveWithAnyArgs().CreateSubscriptionAsync(default!, default!, default!, default, default);
    }

    [Fact]
    public async Task An_expired_checkout_is_replaced()
    {
        SeedFor(shape: s => { s.PokSubscriptionId = "poksub-expired"; s.PokMerchantId = Merchant; s.PokSubscriptionPlanId = Guid.NewGuid(); });
        _pok.GetSubscriptionAsync(Merchant, "poksub-expired", Arg.Any<CancellationToken>()).Returns(PokSub("poksub-expired", "expired"));

        await Sut().Handle(Solo(), default);

        await _pok.DidNotReceiveWithAnyArgs().CancelSubscriptionAsync(default!, default!, default, default);
        (await _db.Subscriptions.SingleAsync()).PokSubscriptionId.Should().Be("poksub-new-0001");
    }

    [Fact]
    public void The_validator_accepts_only_Monthly_and_Yearly()
    {
        CreatePokSubscriptionCheckoutValidator validator = new();
        validator.Validate(Solo("Yearly")).IsValid.Should().BeTrue();
        validator.Validate(Solo("Weekly")).IsValid.Should().BeFalse();
        validator.Validate(new CreatePokSubscriptionCheckoutCommand(new CreatePokCheckoutRequest(Guid.Empty, "Monthly"))).IsValid.Should().BeFalse();
    }
}
