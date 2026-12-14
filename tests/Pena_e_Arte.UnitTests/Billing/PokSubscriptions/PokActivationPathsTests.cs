using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Pena_e_Arte.Application.Billing.PokSubscriptions;
using Pena_e_Arte.Application.Billing.Queries;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.UnitTests.Helpers;
using Xunit;
using static Pena_e_Arte.UnitTests.Billing.PokSubscriptions.PokCheckoutTestData;

namespace Pena_e_Arte.UnitTests.Billing.PokSubscriptions;

// W1 S2 Phase 4: activation, and only activation. Both paths (return page, webhook job) call PokActivation; neither
// trusts the id it was given; a second activation records no second revenue event.
public class PokActivationPathsTests
{
    private const string PokId = "poksub-paid-0001";

    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly ICurrentTenant _tenant = Substitute.For<ICurrentTenant>();
    private readonly IPokSubscriptionClient _pok = Substitute.For<IPokSubscriptionClient>();
    private readonly FixedTimeProvider _clock = new(Now);

    private FinalizePokCheckoutHandler Finalize() => new(
        _db, _tenant, _pok, PokTestSettings.Pok(Merchant), _clock, TestPokUpgradeCompletion.Create(_db, _pok, _clock),
        NullLogger<FinalizePokCheckoutHandler>.Instance);

    private readonly INotificationService _notifications = Substitute.For<INotificationService>();

    private ProcessPokSubscriptionEventHandler Process() => new(
        _db, _pok,
        new PokSubscriptionSync(_db, Substitute.For<ISubscriptionAccessService>(), _notifications, _clock, NullLogger<PokSubscriptionSync>.Instance),
        _notifications, _clock, TestPokUpgradeCompletion.Create(_db, _pok, _clock), NullLogger<ProcessPokSubscriptionEventHandler>.Instance);

    /// <summary>A trial studio with a stored (not yet activated) POK checkout for Solo monthly ALL.</summary>
    private (Studio Studio, PokSubscriptionPlan Plan) SeedCheckout(string currency = "ALL", Action<Subscription>? shape = null)
    {
        (Studio studio, _, PokSubscriptionPlan soloAll, PokSubscriptionPlan soloEur) = Seed(_db, currency);
        PokSubscriptionPlan plan = currency.Equals("EUR", StringComparison.OrdinalIgnoreCase) ? soloEur : soloAll;
        Subscription subscription = _db.Subscriptions.Single(s => s.StudioId == studio.Id);
        subscription.PokSubscriptionId = PokId;
        subscription.PokMerchantId = Merchant;
        subscription.PokSubscriptionPlanId = plan.Id;
        shape?.Invoke(subscription);
        _db.SaveChanges();
        _db.ChangeTracker.Clear();
        _tenant.StudioId.Returns(studio.Id);
        return (studio, plan);
    }

    private Guid StoreEvent(string type, string status = "active")
    {
        PokSubscriptionEvent stored = new()
        {
            EventId = $"evt-{Guid.NewGuid():N}",
            EventType = type,
            PokSubscriptionId = PokId,
            PokPlanId = "pokplan-solo-all-m",
            SubscriptionStatus = status,
            EventCreatedAt = UtcNow,
            ReceivedAt = UtcNow,
            RawBody = "{}",
        };
        _db.PokSubscriptionEvents.Add(stored);
        _db.SaveChanges();
        _db.ChangeTracker.Clear();
        return stored.Id;
    }

    private void PokSays(string status, int cycles = 1) =>
        _pok.GetSubscriptionAsync(Merchant, PokId, Arg.Any<CancellationToken>()).Returns(PokSub(PokId, status, cycles));

    // ---- return page ------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_paid_checkout_activates_the_studio_with_the_plan_rows_amount_and_currency()
    {
        SeedCheckout();
        PokSays("active");

        PokCheckoutStatusResponse result = await Finalize().Handle(new FinalizePokCheckoutCommand(PokId), default);

        result.Status.Should().Be("active");
        result.Subscription!.Status.Should().Be("Active");
        Subscription sub = await _db.Subscriptions.SingleAsync();
        sub.Status.Should().Be(SubscriptionStatus.Active);
        sub.PlanId.Should().Be(PokPlanCatalog.SoloPlanId);
        sub.BillingInterval.Should().Be(BillingInterval.Monthly);
        sub.BilledUnitAmount.Should().Be(2000m);
        sub.BilledQuantity.Should().Be(1);
        sub.BilledCurrency.Should().Be("all");
        sub.CurrentPeriodEnd.Should().Be(UtcNow.AddMonths(1));
        sub.TrialExpiresAt.Should().BeNull();
        // MRR2 (11 Dec 2026): a lek plan starting is in the revenue history, in lek. (It used to leave no row.)
        SubscriptionRevenueEvent started = await _db.SubscriptionRevenueEvents.SingleAsync();
        started.Type.Should().Be(RevenueEventType.New);
        started.MrrBefore.Should().Be(0m);
        started.MrrAfter.Should().Be(2000m);
        started.Currency.Should().Be("all");
        started.PreviousCurrency.Should().BeNull();
        started.OccurredAt.Should().Be(UtcNow, "RUN11: the row carries the activation's clock");
    }

    [Fact]
    public async Task An_EUR_studio_is_billed_in_eur()
    {
        SeedCheckout("EUR");
        PokSays("active");

        await Finalize().Handle(new FinalizePokCheckoutCommand(PokId), default);

        Subscription sub = await _db.Subscriptions.SingleAsync();
        sub.BilledCurrency.Should().Be("eur");
        sub.BilledUnitAmount.Should().Be(22m);
        (await _db.SubscriptionRevenueEvents.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task An_id_that_is_not_the_callers_stored_one_answers_not_found_and_never_asks_POK()
    {
        SeedCheckout();

        Func<Task> act = () => Finalize().Handle(new FinalizePokCheckoutCommand("poksub-someone-else"), default);

        await act.Should().ThrowAsync<NotFoundException>();
        await _pok.DidNotReceiveWithAnyArgs().GetSubscriptionAsync(default!, default!, default);
        (await _db.Subscriptions.SingleAsync()).Status.Should().Be(SubscriptionStatus.Trialing);
    }

    [Theory]
    [InlineData("pending", "pending")]
    [InlineData("expired", "failed")]
    [InlineData("canceled", "failed")]
    public async Task Pending_and_failed_checkouts_change_nothing(string pokStatus, string expected)
    {
        SeedCheckout();
        PokSays(pokStatus, 0);

        PokCheckoutStatusResponse result = await Finalize().Handle(new FinalizePokCheckoutCommand(PokId), default);

        result.Status.Should().Be(expected);
        result.Subscription.Should().BeNull();
        (await _db.Subscriptions.SingleAsync()).Status.Should().Be(SubscriptionStatus.Trialing);
        (await _db.SubscriptionRevenueEvents.AnyAsync()).Should().BeFalse();
    }

    [Theory]
    [InlineData(SubscriptionStatus.PastDue)]
    [InlineData(SubscriptionStatus.Active)]
    public async Task Reopening_the_return_page_for_a_past_due_subscription_says_current_and_changes_nothing(SubscriptionStatus rowStatus)
    {
        // Seen in the 4 Dec staging run: the owner re-opened the return URL after a failed renewal and the page polled
        // "pending" for a minute, then said POK hadn't confirmed the payment.
        SeedCheckout(shape: s => { s.Status = rowStatus; s.TrialExpiresAt = null; });
        PokSays("past_due", 1);

        PokCheckoutStatusResponse result = await Finalize().Handle(new FinalizePokCheckoutCommand(PokId), default);

        result.Status.Should().Be("current");
        result.Subscription.Should().BeNull();
        (await _db.Subscriptions.SingleAsync()).Status.Should().Be(rowStatus);
        (await _db.SubscriptionRevenueEvents.AnyAsync()).Should().BeFalse();
    }

    [Fact]
    public async Task A_trial_whose_checkout_POK_calls_past_due_still_answers_pending()
    {
        SeedCheckout();
        PokSays("past_due", 0);

        PokCheckoutStatusResponse result = await Finalize().Handle(new FinalizePokCheckoutCommand(PokId), default);

        result.Status.Should().Be("pending");
    }

    [Fact]
    public async Task Finalizing_twice_records_one_revenue_event()
    {
        SeedCheckout("EUR");
        PokSays("active");

        await Finalize().Handle(new FinalizePokCheckoutCommand(PokId), default);
        _db.ChangeTracker.Clear();
        PokCheckoutStatusResponse again = await Finalize().Handle(new FinalizePokCheckoutCommand(PokId), default);

        again.Status.Should().Be("active");
        (await _db.SubscriptionRevenueEvents.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task A_cash_studio_whose_period_ended_is_activated_on_the_same_plan_not_skipped()
    {
        SeedCheckout(shape: s =>
        {
            s.Status = SubscriptionStatus.Active; s.PlanId = PokPlanCatalog.SoloPlanId; s.BillingInterval = BillingInterval.Monthly;
            s.BilledUnitAmount = 2000m; s.BilledCurrency = "all"; s.CurrentPeriodEnd = UtcNow.AddDays(-1); s.TrialExpiresAt = null;
        });
        PokSays("active");

        await Finalize().Handle(new FinalizePokCheckoutCommand(PokId), default);

        (await _db.Subscriptions.SingleAsync()).CurrentPeriodEnd.Should().Be(UtcNow.AddMonths(1));
    }

    [Fact]
    public async Task In_None_mode_finalize_is_refused_and_POK_is_never_asked()
    {
        SeedCheckout();
        FinalizePokCheckoutHandler none = new(_db, _tenant, _pok, PokTestSettings.Pok(Merchant, BillingProvider.None), _clock,
            TestPokUpgradeCompletion.Create(_db, _pok, _clock), NullLogger<FinalizePokCheckoutHandler>.Instance);

        Func<Task> act = () => none.Handle(new FinalizePokCheckoutCommand(PokId), default);

        await act.Should().ThrowAsync<PaidPlansUnavailableException>();
        _pok.ReceivedCalls().Should().BeEmpty();
        (await _db.Subscriptions.SingleAsync()).Status.Should().Be(SubscriptionStatus.Trialing);
    }

    // ---- webhook job ------------------------------------------------------------------------------------------------

    [Fact]
    public async Task The_first_charge_event_activates_and_is_marked_processed()
    {
        SeedCheckout();
        PokSays("active", cycles: 1);
        Guid eventId = StoreEvent(ProcessPokSubscriptionEventHandler.ChargedEvent);

        await Process().Handle(new ProcessPokSubscriptionEventCommand(eventId), default);

        (await _db.Subscriptions.SingleAsync()).Status.Should().Be(SubscriptionStatus.Active);
        (await _db.PokSubscriptionEvents.SingleAsync()).ProcessedAt.Should().Be(UtcNow);
    }

    // W1 S3 replaced S2's "a renewal charge is left unprocessed for S3": every event is processed now, and a POK
    // subscription POK reports active on a row that never activated is activated (the apply method, R2).
    [Fact]
    public async Task A_later_charge_on_a_checkout_never_activated_here_activates_it()
    {
        SeedCheckout();
        PokSays("active", cycles: 2);
        Guid eventId = StoreEvent(ProcessPokSubscriptionEventHandler.ChargedEvent);

        await Process().Handle(new ProcessPokSubscriptionEventCommand(eventId), default);

        (await _db.Subscriptions.SingleAsync()).Status.Should().Be(SubscriptionStatus.Active);
        (await _db.PokSubscriptionEvents.SingleAsync()).ProcessedAt.Should().Be(UtcNow);
    }

    [Fact]
    public async Task A_created_event_with_status_active_activates()
    {
        SeedCheckout();
        PokSays("active", cycles: 1);
        Guid eventId = StoreEvent(ProcessPokSubscriptionEventHandler.CreatedEvent);

        await Process().Handle(new ProcessPokSubscriptionEventCommand(eventId), default);

        (await _db.Subscriptions.SingleAsync()).Status.Should().Be(SubscriptionStatus.Active);
        (await _db.PokSubscriptionEvents.SingleAsync()).ProcessedAt.Should().NotBeNull();
    }

    // W1 S3 removed S2's "every other event is left unprocessed without calling POK": those events are S3's now
    // (PokSubscriptionLifecycleTests).

    [Fact]
    public async Task Return_page_then_both_events_record_exactly_one_revenue_event()
    {
        SeedCheckout("EUR");
        PokSays("active", cycles: 1);
        Guid created = StoreEvent(ProcessPokSubscriptionEventHandler.CreatedEvent);
        Guid charged = StoreEvent(ProcessPokSubscriptionEventHandler.ChargedEvent);

        await Finalize().Handle(new FinalizePokCheckoutCommand(PokId), default);
        _db.ChangeTracker.Clear();
        await Process().Handle(new ProcessPokSubscriptionEventCommand(created), default);
        _db.ChangeTracker.Clear();
        await Process().Handle(new ProcessPokSubscriptionEventCommand(charged), default);
        _db.ChangeTracker.Clear();
        await Process().Handle(new ProcessPokSubscriptionEventCommand(charged), default); // a Hangfire retry

        (await _db.SubscriptionRevenueEvents.CountAsync()).Should().Be(1);
        (await _db.PokSubscriptionEvents.CountAsync(e => e.ProcessedAt != null)).Should().Be(2);
        await _pok.Received(3).GetSubscriptionAsync(Merchant, PokId, Arg.Any<CancellationToken>()); // the retry stops early
    }

    [Fact]
    public async Task An_event_for_a_subscription_no_studio_holds_is_marked_processed_and_changes_nothing()
    {
        SeedCheckout(shape: s => s.PokSubscriptionId = "poksub-newer");
        Guid eventId = StoreEvent(ProcessPokSubscriptionEventHandler.ChargedEvent);

        await Process().Handle(new ProcessPokSubscriptionEventCommand(eventId), default);

        (await _db.PokSubscriptionEvents.SingleAsync()).ProcessedAt.Should().NotBeNull();
        (await _db.Subscriptions.SingleAsync()).Status.Should().Be(SubscriptionStatus.Trialing);
    }

    // ---- owner reads in Pok mode -------------------------------------------------------------------------------------

    [Fact]
    public async Task The_subscription_read_says_Pok_the_card_currency_and_the_pending_checkout()
    {
        SeedCheckout();
        GetSubscriptionHandler sut = new(_db, _tenant, PokTestSettings.Pok(Merchant), _clock);

        SubscriptionResponse result = await sut.Handle(new GetSubscriptionQuery(), default);

        result.BillingProvider.Should().Be("Pok");
        result.PokCurrency.Should().Be("ALL");
        result.PokSubscriptionState.Should().Be("pending");
    }

    [Fact]
    public async Task After_activation_the_subscription_read_says_active()
    {
        SeedCheckout("EUR");
        PokSays("active");
        await Finalize().Handle(new FinalizePokCheckoutCommand(PokId), default);
        _db.ChangeTracker.Clear();
        GetSubscriptionHandler sut = new(_db, _tenant, PokTestSettings.Pok(Merchant), _clock);

        SubscriptionResponse result = await sut.Handle(new GetSubscriptionQuery(), default);

        result.PokSubscriptionState.Should().Be("active");
        result.PokCurrency.Should().Be("EUR");
    }

    [Fact]
    public async Task In_None_mode_the_subscription_read_says_None_in_the_same_shape()
    {
        // The frontend reads billingProvider "None" as "paid plans can't be bought here"; the rest of the shape is the
        // POK one (currency, state), so the Billing page renders the same way in both modes.
        SeedCheckout();
        GetSubscriptionHandler sut = new(_db, _tenant, PokTestSettings.Pok(null, BillingProvider.None), _clock);

        SubscriptionResponse result = await sut.Handle(new GetSubscriptionQuery(), default);

        result.BillingProvider.Should().Be("None");
        result.PokCurrency.Should().Be("ALL");
        result.PokSubscriptionState.Should().Be("pending");
    }

    [Fact]
    public async Task The_plans_read_lists_POK_prices_in_the_studios_currency_without_founding()
    {
        (Studio studio, _) = SeedCheckout("EUR");
        _db.Plans.Add(new Plan { Id = PokPlanCatalog.SoloPlanId, Name = "Solo", YearlyDiscountPercent = 0, Prices = { new PlanPrice { Interval = BillingInterval.Monthly, Price = 20m } } });
        await _db.SaveChangesAsync();
        GetOwnerPlansHandler sut = new(_db, _tenant, PokTestSettings.Pok(Merchant), LaunchOfferTestData.Off, _clock,
            NullLogger<GetOwnerPlansHandler>.Instance);

        List<OwnerPlanResponse> plans = await sut.Handle(new GetOwnerPlansQuery(), default);

        studio.Currency.Should().Be("EUR");
        plans.Single().PokPrices.Should().ContainSingle()
            .Which.Should().Be(new OwnerPokPriceResponse("Monthly", 22m, "EUR"));
    }

    // W1 S5a: the owner's read follows the public rule, in the studio's currency: offer only while open and only where an
    // offer row exists; PokPrices stay the standard rows.
    [Fact]
    public async Task While_the_offer_is_open_the_plans_read_carries_the_offer_in_the_studios_currency()
    {
        SeedCheckout("EUR");
        _db.Plans.Add(new Plan { Id = PokPlanCatalog.SoloPlanId, Name = "Solo", YearlyDiscountPercent = 0, Prices = { new PlanPrice { Interval = BillingInterval.Monthly, Price = 20m } } });
        PokSubscriptionPlan eurOffer = PlanRow(PokPlanCatalog.SoloPlanId, BillingInterval.Monthly, "EUR", 4.40m, "pokplan-eur-offer");
        PokSubscriptionPlan allOffer = PlanRow(PokPlanCatalog.SoloPlanId, BillingInterval.Monthly, "ALL", 400m, "pokplan-all-offer");
        eurOffer.IsLaunchOffer = true;
        allOffer.IsLaunchOffer = true;
        _db.PokSubscriptionPlans.AddRange(eurOffer, allOffer);
        await _db.SaveChangesAsync();
        DateTime end = UtcNow.AddDays(3);

        OwnerPlanResponse open = (await new GetOwnerPlansHandler(_db, _tenant, PokTestSettings.Pok(Merchant), LaunchOfferTestData.EndingAt(end),
            _clock, NullLogger<GetOwnerPlansHandler>.Instance).Handle(new GetOwnerPlansQuery(), default)).Single();
        OwnerPlanResponse off = (await new GetOwnerPlansHandler(_db, _tenant, PokTestSettings.Pok(Merchant), LaunchOfferTestData.Off,
            _clock, NullLogger<GetOwnerPlansHandler>.Instance).Handle(new GetOwnerPlansQuery(), default)).Single();

        open.PokPrices.Should().ContainSingle().Which.Should().Be(new OwnerPokPriceResponse("Monthly", 22m, "EUR"));
        open.PokOffer.Should().NotBeNull();
        open.PokOffer!.EndsAtUtc.Should().Be(end);
        open.PokOffer.PercentOff.Should().Be(80);
        open.PokOffer.Prices.Should().ContainSingle().Which.Should().Be(new OwnerPokPriceResponse("Monthly", 4.40m, "EUR"));
        off.PokOffer.Should().BeNull();
        off.PokPrices.Should().ContainSingle().Which.Amount.Should().Be(22m);
    }

    [Fact]
    public async Task In_None_mode_the_plans_read_lists_the_catalogues_list_prices_and_never_an_offer()
    {
        // The stored row for this tier (22 EUR on a merchant) is not read: None has no merchant. An open offer is
        // not shown either: an offer is shown only where checkout charges it.
        SeedCheckout();
        _db.Plans.Add(new Plan { Id = PokPlanCatalog.SoloPlanId, Name = "Solo", YearlyDiscountPercent = 0, Prices = { new PlanPrice { Interval = BillingInterval.Monthly, Price = 20m } } });
        PokSubscriptionPlan allOffer = PlanRow(PokPlanCatalog.SoloPlanId, BillingInterval.Monthly, "ALL", 400m, "pokplan-all-offer-none");
        allOffer.IsLaunchOffer = true;
        _db.PokSubscriptionPlans.Add(allOffer);
        await _db.SaveChangesAsync();
        GetOwnerPlansHandler sut = new(_db, _tenant, PokTestSettings.Pok(null, BillingProvider.None),
            LaunchOfferTestData.EndingAt(UtcNow.AddDays(3)), _clock, NullLogger<GetOwnerPlansHandler>.Instance);

        List<OwnerPlanResponse> plans = await sut.Handle(new GetOwnerPlansQuery(), default);

        plans.Single().PokPrices.Should().Equal(
            new OwnerPokPriceResponse("Monthly", 2000m, "ALL"), new OwnerPokPriceResponse("Yearly", 20000m, "ALL"));
        plans.Single().PokOffer.Should().BeNull();
    }
}
