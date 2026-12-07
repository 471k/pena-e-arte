using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Pena_e_Arte.Application.Billing.PokSubscriptions;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.UnitTests.ConsentForms;
using Pena_e_Arte.UnitTests.Helpers;
using Xunit;
using static Pena_e_Arte.UnitTests.Billing.PokSubscriptions.PokCheckoutTestData;

namespace Pena_e_Arte.UnitTests.Billing.PokSubscriptions;

// W1 S5a §4.3: which POK plan row checkout sells. The offer row only while LaunchOffer:EndsAtUtc is in the future and one
// exists; otherwise the standard row; never an offer row standing in for a missing standard one.
public class LaunchOfferCheckoutTests
{
    private const string OfferPokPlanId = "pokplan-solo-all-m-offer";

    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly ICurrentTenant _tenant = Substitute.For<ICurrentTenant>();
    private readonly IPokSubscriptionClient _pok = Substitute.For<IPokSubscriptionClient>();
    private readonly CapturingLogger<CreatePokSubscriptionCheckoutHandler> _logger = new();

    private static readonly ILaunchOffer Open = LaunchOfferTestData.EndingAt(UtcNow.AddDays(10));
    private static readonly ILaunchOffer Ended = LaunchOfferTestData.EndingAt(UtcNow.AddMinutes(-1));

    // The checkout log line carries two random ids (studio, subscription). Two random GUIDs contain "400" in about
    // 1 run in 56, so "the line has no 400 in it" failed in CI on 7 Dec 2026 on an id ending "...5f440045ac0b".
    // The ids are taken out before the line is searched for an amount.
    private static readonly Regex Ids = new("[0-9a-fA-F]{8}(-[0-9a-fA-F]{4}){3}-[0-9a-fA-F]{12}");
    private static string WithoutIds(string message) => Ids.Replace(message, "<id>");

    public LaunchOfferCheckoutTests()
    {
        _pok.CreateSubscriptionAsync(Merchant, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(PokSub("poksub-new-0001", "pending", confirmUrl: "https://checkout.example.test/confirm/abc"));
    }

    private CreatePokSubscriptionCheckoutHandler Sut(ILaunchOffer offer) =>
        new(_db, _tenant, _pok, PokTestSettings.Pok(Merchant), offer, new FixedTimeProvider(Now), _logger);

    private static CreatePokSubscriptionCheckoutCommand SoloMonthly() =>
        new(new CreatePokCheckoutRequest(PokPlanCatalog.SoloPlanId, "Monthly"));

    /// <summary>The shared seed (Solo monthly ALL + EUR standard rows and a founding row), optionally an ALL offer row.</summary>
    private (PokSubscriptionPlan SoloAll, PokSubscriptionPlan? Offer) SeedWith(bool offerRow = true, Action<Subscription>? shape = null)
    {
        (Studio studio, _, PokSubscriptionPlan soloAll, _) = Seed(_db, "ALL", shape);
        _tenant.StudioId.Returns(studio.Id);
        if (!offerRow)
            return (soloAll, null);

        PokSubscriptionPlan offer = PlanRow(PokPlanCatalog.SoloPlanId, BillingInterval.Monthly, "ALL", 400m, OfferPokPlanId);
        offer.IsLaunchOffer = true;
        _db.PokSubscriptionPlans.Add(offer);
        _db.SaveChanges();
        _db.ChangeTracker.Clear();
        return (soloAll, offer);
    }

    [Fact]
    public async Task While_the_offer_is_open_checkout_sells_the_offer_plan_and_logs_its_kind()
    {
        (_, PokSubscriptionPlan? offer) = SeedWith();

        await Sut(Open).Handle(SoloMonthly(), default);

        await _pok.Received(1).CreateSubscriptionAsync(Merchant, OfferPokPlanId, Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
        (await _db.Subscriptions.SingleAsync()).PokSubscriptionPlanId.Should().Be(offer!.Id);
        _logger.Entries.Should().Contain(e => e.Level == LogLevel.Information && e.Message.Contains("plan kind launch_offer"));
        _logger.Entries.Should().NotContain(e => WithoutIds(e.Message).Contains("400") || e.Message.Contains("Test studio"),
            because: "no amounts or studio names in logs");
    }

    [Fact]
    public void The_amount_check_ignores_ids_but_still_sees_an_amount()
    {
        const string line = "POK checkout started for studio cab969a6-8ed0-4787-84bc-0aae8eae3e8d, "
            + "subscription 17fb629f-f21d-4f66-a14d-5f440045ac0b, plan kind launch_offer";

        line.Should().Contain("400", "this is the id that failed the check in CI");
        WithoutIds(line).Should().NotContain("400");
        WithoutIds(line + ", amount 400 ALL").Should().Contain("400");
    }

    [Fact]
    public async Task With_no_offer_configured_checkout_sells_the_standard_plan()
    {
        (PokSubscriptionPlan soloAll, _) = SeedWith();

        await Sut(LaunchOfferTestData.Off).Handle(SoloMonthly(), default);

        await _pok.Received(1).CreateSubscriptionAsync(Merchant, "pokplan-solo-all-m", Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
        (await _db.Subscriptions.SingleAsync()).PokSubscriptionPlanId.Should().Be(soloAll.Id);
        _logger.Entries.Should().Contain(e => e.Message.Contains("plan kind standard"));
    }

    [Fact]
    public async Task After_the_end_checkout_sells_the_standard_plan_even_though_the_offer_row_is_still_active()
    {
        SeedWith();

        await Sut(Ended).Handle(SoloMonthly(), default);

        await _pok.Received(1).CreateSubscriptionAsync(Merchant, "pokplan-solo-all-m", Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task While_the_offer_is_open_a_plan_with_no_offer_row_sells_the_standard_plan()
    {
        SeedWith(offerRow: false);

        await Sut(Open).Handle(SoloMonthly(), default);

        await _pok.Received(1).CreateSubscriptionAsync(Merchant, "pokplan-solo-all-m", Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_missing_standard_row_never_falls_back_to_the_offer_row_once_the_offer_is_closed()
    {
        SeedWith();
        _db.PokSubscriptionPlans.RemoveRange(_db.PokSubscriptionPlans.Where(p => p.PokPlanId == "pokplan-solo-all-m"));
        await _db.SaveChangesAsync();

        Func<Task> act = () => Sut(Ended).Handle(SoloMonthly(), default);

        await act.Should().ThrowAsync<BusinessRuleViolationException>().WithMessage("*isn't available yet*");
        await _pok.DidNotReceiveWithAnyArgs().CreateSubscriptionAsync(default!, default!, default!, default, default);
    }

    [Fact]
    public async Task An_EUR_offer_row_is_never_sold_to_an_ALL_studio()
    {
        SeedWith(offerRow: false);
        PokSubscriptionPlan eurOffer = PlanRow(PokPlanCatalog.SoloPlanId, BillingInterval.Monthly, "EUR", 4.40m, "pokplan-eur-offer");
        eurOffer.IsLaunchOffer = true;
        _db.PokSubscriptionPlans.Add(eurOffer);
        await _db.SaveChangesAsync();

        await Sut(Open).Handle(SoloMonthly(), default);

        await _pok.Received(1).CreateSubscriptionAsync(Merchant, "pokplan-solo-all-m", Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_pending_offer_checkout_still_open_while_the_offer_runs_is_reused()
    {
        (_, PokSubscriptionPlan? offer) = SeedWith();
        _db.ChangeTracker.Clear();
        Subscription stored = await _db.Subscriptions.SingleAsync();
        stored.PokSubscriptionId = "poksub-offer";
        stored.PokMerchantId = Merchant;
        stored.PokSubscriptionPlanId = offer!.Id;
        await _db.SaveChangesAsync();
        _pok.GetSubscriptionAsync(Merchant, "poksub-offer", Arg.Any<CancellationToken>())
            .Returns(PokSub("poksub-offer", "pending", confirmUrl: "https://offer-checkout"));

        (await Sut(Open).Handle(SoloMonthly(), default)).ConfirmUrl.Should().Be("https://offer-checkout");

        await _pok.DidNotReceiveWithAnyArgs().CreateSubscriptionAsync(default!, default!, default!, default, default);
    }

    [Fact]
    public async Task A_pending_offer_checkout_left_open_past_the_end_is_cancelled_and_replaced_by_a_standard_one()
    {
        (PokSubscriptionPlan soloAll, PokSubscriptionPlan? offer) = SeedWith();
        Subscription stored = await _db.Subscriptions.SingleAsync();
        stored.PokSubscriptionId = "poksub-offer";
        stored.PokMerchantId = Merchant;
        stored.PokSubscriptionPlanId = offer!.Id;
        await _db.SaveChangesAsync();
        _pok.GetSubscriptionAsync(Merchant, "poksub-offer", Arg.Any<CancellationToken>())
            .Returns(PokSub("poksub-offer", "pending", confirmUrl: "https://offer-checkout"));

        await Sut(Ended).Handle(SoloMonthly(), default);

        await _pok.Received(1).CancelSubscriptionAsync(Merchant, "poksub-offer", false, Arg.Any<CancellationToken>());
        await _pok.Received(1).CreateSubscriptionAsync(Merchant, "pokplan-solo-all-m", Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
        _db.ChangeTracker.Clear();
        (await _db.Subscriptions.SingleAsync()).PokSubscriptionPlanId.Should().Be(soloAll.Id);
    }
}
