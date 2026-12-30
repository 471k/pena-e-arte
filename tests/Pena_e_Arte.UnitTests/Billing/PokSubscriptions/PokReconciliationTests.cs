using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Pena_e_Arte.Application.Billing.PokSubscriptions;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.UnitTests.Helpers;
using Xunit;
using static Pena_e_Arte.UnitTests.Billing.PokSubscriptions.PokCheckoutTestData;
using static Pena_e_Arte.UnitTests.Billing.PokSubscriptions.PokLifecycleTestBed;

namespace Pena_e_Arte.UnitTests.Billing.PokSubscriptions;

// W1 S3 Phase 5: the hourly catch-up and stale check, and the admin re-sync.
public class PokReconciliationTests
{
    private readonly PokLifecycleTestBed _bed = new();

    private ReconcilePokSubscriptionsHandler Reconcile(string? activeMerchant = Merchant) => new(
        _bed.Db, _bed.Pok, PokTestSettings.Pok(activeMerchant), _bed.Jobs, _bed.Sync(), _bed.Clock,
        NullLogger<ReconcilePokSubscriptionsHandler>.Instance);

    private static PokSubscriptionEventRecord Listed(string eventId, string type = "subscription.charged") => new(
        eventId, type, UtcNow.AddHours(-1), PokId, "pokplan-solo-eur-m", "active",
        "{\"subscription\":{\"id\":\"" + PokId + "\",\"status\":\"active\"},\"charge\":{\"id\":\"ch-" + eventId + "\",\"status\":\"succeeded\",\"amount\":22,\"currencyCode\":\"EUR\"}}");

    private void ListReturns(string merchant, params PokSubscriptionEventRecord[] events) =>
        _bed.Pok.ListEventsAsync(merchant, Arg.Any<DateTime>(), 1, ReconcilePokSubscriptionsHandler.PageSize, Arg.Any<CancellationToken>())
            .Returns(new PokSubscriptionEventPage(events, 1));

    [Fact]
    public async Task A_missed_event_is_stored_in_the_webhook_shape_and_enqueued_and_a_known_one_is_skipped()
    {
        _bed.SeedBilled();
        PokSubscriptionEvent known = _bed.StoreEvent("subscription.charged", eventId: "evt-known");
        await _bed.Db.PokSubscriptionEvents.Where(e => e.Id == known.Id).ForEachAsync(e => e.ProcessedAt = UtcNow);
        await _bed.Db.SaveChangesAsync();
        ListReturns(Merchant, Listed("evt-known"), Listed("evt-missed"));

        PokReconciliationSummary summary = await Reconcile().Handle(new ReconcilePokSubscriptionsCommand(), default);

        summary.EventsFetched.Should().Be(2);
        summary.EventsNew.Should().Be(1);
        PokSubscriptionEvent stored = await _bed.Db.PokSubscriptionEvents.SingleAsync(e => e.EventId == "evt-missed");
        stored.EventType.Should().Be("subscription.charged");
        stored.PokSubscriptionId.Should().Be(PokId);
        stored.EventCreatedAt.Should().Be(UtcNow.AddHours(-1));
        PokEventBody body = PokEventBody.Parse(stored.RawBody);
        body.Charge!.Id.Should().Be("ch-evt-missed");
        stored.RawBody.Should().Contain("\"source\":\"event-list\"");
        _bed.Jobs.Received(1).EnqueuePokSubscriptionEvent(stored.Id);
        _bed.Jobs.DidNotReceive().EnqueuePokSubscriptionEvent(known.Id);
    }

    [Fact]
    public async Task Shared_merchant_catch_up_stores_only_exact_owned_plans_including_archived_plans()
    {
        _bed.SeedBilled();
        PokSubscriptionPlan archived = await _bed.Db.PokSubscriptionPlans.SingleAsync(p => p.Id == _bed.SoloEurYearly.Id);
        archived.IsActive = false;
        PokSubscriptionPlan otherMerchant = PlanRow(_bed.SoloEurMonthly.PlanId, BillingInterval.Monthly,
            "EUR", 22m, "pokplan-other-merchant");
        otherMerchant.PokMerchantId = "merchant-other";
        _bed.Db.PokSubscriptionPlans.Add(otherMerchant);
        await _bed.Db.SaveChangesAsync();
        ListReturns(Merchant,
            Listed("evt-owned"),
            Listed("evt-archived") with { PokPlanId = _bed.SoloEurYearly.PokPlanId },
            Listed("evt-foreign") with { PokPlanId = "pokplan-vetaura" },
            Listed("evt-missing") with { PokPlanId = null },
            Listed("evt-case") with { PokPlanId = "POKPLAN-SOLO-EUR-M" },
            Listed("evt-other-merchant") with { PokPlanId = otherMerchant.PokPlanId });

        PokReconciliationSummary summary = await Reconcile().Handle(new ReconcilePokSubscriptionsCommand(), default);

        summary.EventsFetched.Should().Be(6);
        summary.EventsUnowned.Should().Be(4);
        summary.EventsNew.Should().Be(2);
        summary.EventsEnqueued.Should().Be(2);
        List<PokSubscriptionEvent> stored = await _bed.Db.PokSubscriptionEvents.ToListAsync();
        stored.Select(e => e.EventId).Should().BeEquivalentTo(new[] { "evt-owned", "evt-archived" });
        foreach (PokSubscriptionEvent row in stored)
            _bed.Jobs.Received(1).EnqueuePokSubscriptionEvent(row.Id);
    }

    [Fact]
    public async Task Another_products_events_are_counted_once_per_run_across_pages_and_leave_no_trace()
    {
        _bed.SeedBilled();
        const string otherPlan = "pokplan-other-product";
        _bed.Pok.ListEventsAsync(Merchant, Arg.Any<DateTime>(), 1, ReconcilePokSubscriptionsHandler.PageSize, Arg.Any<CancellationToken>())
            .Returns(new PokSubscriptionEventPage(
                [Listed("evt-foreign-1") with { PokPlanId = otherPlan }, Listed("evt-foreign-2") with { PokPlanId = otherPlan }], 2));
        _bed.Pok.ListEventsAsync(Merchant, Arg.Any<DateTime>(), 2, ReconcilePokSubscriptionsHandler.PageSize, Arg.Any<CancellationToken>())
            .Returns(new PokSubscriptionEventPage([Listed("evt-foreign-3") with { PokPlanId = otherPlan }, Listed("evt-ours")], 2));

        PokReconciliationSummary summary = await Reconcile().Handle(new ReconcilePokSubscriptionsCommand(), default);

        summary.EventsFetched.Should().Be(4);
        summary.EventsUnowned.Should().Be(3);
        summary.EventsNew.Should().Be(1);
        (await _bed.Db.PokSubscriptionEvents.SingleAsync()).EventId.Should().Be("evt-ours");
        _bed.Jobs.ReceivedWithAnyArgs(1).EnqueuePokSubscriptionEvent(default);
    }

    [Fact]
    public async Task The_catch_up_reads_at_most_twenty_pages_and_says_so()
    {
        _bed.SeedBilled();
        _bed.Pok.ListEventsAsync(Merchant, Arg.Any<DateTime>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new PokSubscriptionEventPage([], 25));

        PokReconciliationSummary summary = await Reconcile().Handle(new ReconcilePokSubscriptionsCommand(), default);

        summary.PageCapsHit.Should().Be(1);
        await _bed.Pok.Received(ReconcilePokSubscriptionsHandler.MaxPages).ListEventsAsync(
            Merchant, Arg.Any<DateTime>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
        await _bed.Pok.DidNotReceive().ListEventsAsync(Merchant, Arg.Any<DateTime>(), 21, Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Every_merchant_with_a_subscription_is_read_plus_the_active_one_from_72_hours_back()
    {
        _bed.SeedBilled(); // on Merchant
        ListReturns(Merchant);
        ListReturns("merchant-new");

        PokReconciliationSummary summary = await Reconcile(activeMerchant: "merchant-new").Handle(new ReconcilePokSubscriptionsCommand(), default);

        summary.Merchants.Should().Be(2);
        await _bed.Pok.Received(1).ListEventsAsync(Merchant, UtcNow.AddHours(-72), 1, 100, Arg.Any<CancellationToken>());
        await _bed.Pok.Received(1).ListEventsAsync("merchant-new", UtcNow.AddHours(-72), 1, 100, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task With_no_merchant_anywhere_there_is_nothing_to_do()
    {
        PokReconciliationSummary summary = await Reconcile(activeMerchant: null).Handle(new ReconcilePokSubscriptionsCommand(), default);

        summary.Should().Be(PokReconciliationSummary.NothingToDo);
        await _bed.Pok.DidNotReceiveWithAnyArgs().ListEventsAsync(default!, default, default, default, default);
    }

    [Fact]
    public async Task A_stored_event_still_unprocessed_after_ten_minutes_is_enqueued_again()
    {
        _bed.SeedBilled();
        ListReturns(Merchant);
        PokSubscriptionEvent stuck = _bed.StoreEvent("subscription.past_due");
        await _bed.Db.PokSubscriptionEvents.Where(e => e.Id == stuck.Id).ExecuteUpdateCompatAsync(_bed.Db, e => e.ReceivedAt, UtcNow.AddMinutes(-11));

        await Reconcile().Handle(new ReconcilePokSubscriptionsCommand(), default);

        _bed.Jobs.Received(1).EnqueuePokSubscriptionEvent(stuck.Id);
    }

    [Fact]
    public async Task An_event_past_the_retry_cap_is_not_enqueued_and_is_logged_as_an_error()
    {
        _bed.SeedBilled();
        ListReturns(Merchant);
        PokSubscriptionEvent givenUp = _bed.StoreEvent("subscription.past_due");
        await _bed.Db.PokSubscriptionEvents.Where(e => e.Id == givenUp.Id).ExecuteUpdateCompatAsync(_bed.Db, e => e.ReceivedAt, UtcNow.AddMinutes(-11));
        await _bed.Db.PokSubscriptionEvents.Where(e => e.Id == givenUp.Id)
            .ExecuteUpdateCompatAsync(_bed.Db, e => e.ProcessingAttempts, ReconcilePokSubscriptionsHandler.MaxReenqueueAttempts);
        ListLogger<ReconcilePokSubscriptionsHandler> logger = new();

        await new ReconcilePokSubscriptionsHandler(_bed.Db, _bed.Pok, PokTestSettings.Pok(Merchant), _bed.Jobs, _bed.Sync(), _bed.Clock, logger)
            .Handle(new ReconcilePokSubscriptionsCommand(), default);

        _bed.Jobs.DidNotReceive().EnqueuePokSubscriptionEvent(givenUp.Id);
        logger.Messages(Microsoft.Extensions.Logging.LogLevel.Error).Should().ContainSingle(m => m.Contains("no longer retried"));
    }

    [Fact]
    public async Task A_stale_paid_period_is_checked_against_POK_and_applied()
    {
        _bed.SeedBilled(s => s.CurrentPeriodEnd = UtcNow.AddHours(-37));
        ListReturns(Merchant);
        _bed.PokSays(Info("unpaid"));

        PokReconciliationSummary summary = await Reconcile().Handle(new ReconcilePokSubscriptionsCommand(), default);

        summary.StaleChecked.Should().Be(1);
        summary.StaleChanged.Should().Be(1);
        _bed.Db.ChangeTracker.Clear();
        (await _bed.Db.Subscriptions.SingleAsync()).PlanId.Should().Be(_bed.FreePlanId);
    }

    [Fact]
    public async Task A_period_that_ended_less_than_36_hours_ago_is_left_to_POKs_billing_run()
    {
        _bed.SeedBilled(s => s.CurrentPeriodEnd = UtcNow.AddHours(-30));
        ListReturns(Merchant);

        PokReconciliationSummary summary = await Reconcile().Handle(new ReconcilePokSubscriptionsCommand(), default);

        summary.StaleChecked.Should().Be(0);
        await _bed.Pok.DidNotReceiveWithAnyArgs().GetSubscriptionAsync(default!, default!, default);
    }

    [Fact]
    public async Task A_stale_subscription_POK_does_not_know_is_reported_and_nothing_changes()
    {
        _bed.SeedBilled(s => s.CurrentPeriodEnd = UtcNow.AddHours(-40));
        ListReturns(Merchant);
        _bed.Pok.GetSubscriptionAsync(Merchant, PokId, Arg.Any<CancellationToken>()).Returns((PokSubscriptionInfo?)null);

        PokReconciliationSummary summary = await Reconcile().Handle(new ReconcilePokSubscriptionsCommand(), default);

        summary.StaleUnknownToPok.Should().Be(1);
        Subscription row = await _bed.Db.Subscriptions.SingleAsync();
        row.Status.Should().Be(SubscriptionStatus.Active);
        row.PlanId.Should().Be(PokPlanCatalog.SoloPlanId);
    }

    [Fact]
    public async Task One_merchant_unavailable_does_not_stop_the_stale_check()
    {
        _bed.SeedBilled(s => s.CurrentPeriodEnd = UtcNow.AddHours(-40));
        _bed.Pok.ListEventsAsync(Merchant, Arg.Any<DateTime>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns<PokSubscriptionEventPage>(_ => throw new ServiceUnavailableException("down"));
        _bed.PokSays(Info("active", periodEnd: UtcNow.AddDays(29)));

        PokReconciliationSummary summary = await Reconcile().Handle(new ReconcilePokSubscriptionsCommand(), default);

        summary.StaleChanged.Should().Be(1);
    }

    // ---- admin re-sync -------------------------------------------------------------------------------------------------

    private ResyncPokSubscriptionHandler Resync() => new(_bed.Db, _bed.Pok, _bed.Sync(), _bed.Settings, NullLogger<ResyncPokSubscriptionHandler>.Instance);

    [Fact]
    public async Task The_admin_resync_applies_POKs_state_and_reports_the_outcome_for_the_audit()
    {
        _bed.SeedBilled();
        _bed.PokSays(Info("past_due"));
        ResyncPokSubscriptionCommand command = new(_bed.Studio.Id);

        PokResyncResponse result = await Resync().Handle(command, default);

        result.Outcome.Should().Be(nameof(PokSyncOutcome.PastDue));
        result.PokStatus.Should().Be("past_due");
        result.SubscriptionStatus.Should().Be("PastDue");
        result.PokSubscriptionPrefix.Should().Be(PokIds.Prefix(PokId));
        command.Outcome.Should().Be(nameof(PokSyncOutcome.PastDue));
    }

    // W9: Billing:Provider = None. The re-sync would read POK, so it is refused before anything is read.
    [Fact]
    public async Task In_None_mode_the_admin_resync_is_refused_and_POK_is_never_asked()
    {
        _bed.SeedBilled();
        _bed.Settings.Provider.Returns(BillingProvider.None);

        Func<Task> act = () => Resync().Handle(new ResyncPokSubscriptionCommand(_bed.Studio.Id), default);

        await act.Should().ThrowAsync<PaidPlansUnavailableException>();
        _bed.Pok.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task The_admin_resync_of_a_studio_without_POK_is_a_conflict()
    {
        _bed.SeedBilled(s => { s.PokSubscriptionId = null; s.PokMerchantId = null; });

        Func<Task> act = () => Resync().Handle(new ResyncPokSubscriptionCommand(_bed.Studio.Id), default);

        await act.Should().ThrowAsync<ConflictException>();
    }

    // ---- reading the stored body --------------------------------------------------------------------------------------

    [Fact]
    public void The_event_body_reads_the_webhook_envelope_and_a_bare_payload_alike()
    {
        PokEventBody envelope = PokEventBody.Parse(ChargedBody("ch-1"));
        PokEventBody bare = PokEventBody.Parse("{\"subscription\":{\"currentPeriodStart\":\"2026-12-03T11:00:00Z\"},\"charge\":{\"id\":\"ch-2\",\"status\":\"succeeded\",\"amount\":1500,\"currencyCode\":\"ALL\"},\"initiatedBy\":\"customer\"}");

        envelope.Charge.Should().Be(new PokEventCharge("ch-1", "succeeded", 22m, "EUR", null));
        envelope.CurrentPeriodStart.Should().Be(new DateTime(2026, 12, 3, 11, 0, 0, DateTimeKind.Utc));
        bare.Charge!.Amount.Should().Be(1500m);
        bare.InitiatedBy.Should().Be("customer");
        PokEventBody.Parse("not json").Charge.Should().BeNull();
    }
}

internal static class FakeDbUpdateExtensions
{
    /// <summary>Sets one property on the matching rows through the change tracker (the in-memory provider has no
    /// ExecuteUpdate), then saves and clears.</summary>
    public static async Task ExecuteUpdateCompatAsync<T, TValue>(
        this IQueryable<T> rows, Helpers.FakeDbContext db, System.Linq.Expressions.Expression<Func<T, TValue>> property, TValue value)
        where T : class
    {
        foreach (T row in await rows.ToListAsync())
            db.Entry(row).Property(property).CurrentValue = value;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
    }
}
