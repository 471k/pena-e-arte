using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Pena_e_Arte.Application.Billing.PokSubscriptions;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.UnitTests.Helpers;
using Xunit;
using static Pena_e_Arte.UnitTests.Billing.PokSubscriptions.PokCheckoutTestData;
using static Pena_e_Arte.UnitTests.Billing.PokSubscriptions.PokLifecycleTestBed;
using H = Pena_e_Arte.Application.Billing.PokSubscriptions.ProcessPokSubscriptionEventHandler;

namespace Pena_e_Arte.UnitTests.Billing.PokSubscriptions;

// W1 S3 Phases 1, 3 and 4: the event job processes every event (GET as truth), records charges, emails, audits, and
// counts attempts. Duplicate and out-of-order deliveries change nothing twice.
public class PokSubscriptionLifecycleTests
{
    private readonly PokLifecycleTestBed _bed = new();

    private Task<Subscription> Row() => _bed.Db.Subscriptions.SingleAsync();

    // ---- every event is processed --------------------------------------------------------------------------------------

    [Theory]
    [InlineData(H.PaymentFailedEvent, "past_due")]
    [InlineData(H.PastDueEvent, "past_due")]
    public async Task A_failed_renewal_event_makes_the_studio_past_due_with_the_event_time(string type, string status)
    {
        _bed.SeedBilled();
        _bed.PokSays(Info("past_due"));
        PokSubscriptionEvent stored = _bed.StoreEvent(type, status, createdAt: UtcNow.AddHours(-2));

        await _bed.RunAsync(stored);

        Subscription row = await Row();
        row.Status.Should().Be(SubscriptionStatus.PastDue);
        row.PastDueSince.Should().Be(UtcNow.AddHours(-2));
        PokSubscriptionEvent after = await _bed.Db.PokSubscriptionEvents.SingleAsync();
        after.ProcessedAt.Should().Be(UtcNow);
        after.ProcessingAttempts.Should().Be(1);
        after.LastError.Should().BeNull();
    }

    [Fact]
    public async Task Terminated_on_an_active_studio_drops_it_to_Free_with_churn()
    {
        _bed.SeedBilled();
        _bed.PokSays(Info("canceled"));
        PokSubscriptionEvent stored = _bed.StoreEvent(H.TerminatedEvent, "canceled");

        await _bed.RunAsync(stored);

        (await Row()).PlanId.Should().Be(_bed.FreePlanId);
        SubscriptionRevenueEvent churn = await _bed.Db.SubscriptionRevenueEvents.SingleAsync();
        churn.Type.Should().Be(RevenueEventType.Churn);
        churn.StripeEventId.Should().Be("pok:" + stored.EventId);
    }

    [Theory]
    [InlineData(H.CardUpdatedEvent)]
    [InlineData(H.RetryScheduledEvent)]
    [InlineData(H.TrialStartedEvent)]
    [InlineData(H.TrialEndingEvent)]
    [InlineData("subscription.something_new")]
    public async Task Log_only_events_are_marked_processed_without_asking_POK(string type)
    {
        _bed.SeedBilled();
        PokSubscriptionEvent stored = _bed.StoreEvent(type);

        await _bed.RunAsync(stored);

        (await _bed.Db.PokSubscriptionEvents.SingleAsync()).ProcessedAt.Should().Be(UtcNow);
        await _bed.Pok.DidNotReceiveWithAnyArgs().GetSubscriptionAsync(default!, default!, default);
        (await Row()).Status.Should().Be(SubscriptionStatus.Active);
    }

    [Fact]
    public async Task A_created_event_for_a_trialing_POK_subscription_is_processed_and_changes_nothing()
    {
        _bed.SeedCheckoutOnly();
        _bed.PokSays(Info("trialing", cycles: 0));
        PokSubscriptionEvent stored = _bed.StoreEvent(H.CreatedEvent, "trialing");

        await _bed.RunAsync(stored);

        (await _bed.Db.PokSubscriptionEvents.SingleAsync()).ProcessedAt.Should().NotBeNull();
        (await Row()).Status.Should().Be(SubscriptionStatus.Trialing);
    }

    // ---- duplicates and order -------------------------------------------------------------------------------------------

    [Fact]
    public async Task The_same_event_twice_records_one_churn_one_payment_and_one_email()
    {
        _bed.SeedBilled();
        _bed.PokSays(Info("canceled"));
        PokSubscriptionEvent stored = _bed.StoreEvent(H.CanceledEvent, "canceled");

        await _bed.RunAsync(stored);
        await _bed.RunAsync(stored); // a Hangfire retry or a duplicate enqueue

        (await _bed.Db.SubscriptionRevenueEvents.CountAsync()).Should().Be(1);
        await _bed.Notifications.Received(1).SendEmailAsync(
            OwnerEmail, "Your studio is now on the Free plan", Arg.Any<string>(), Arg.Any<CancellationToken>());
        (await _bed.Db.PokSubscriptionEvents.SingleAsync()).ProcessingAttempts.Should().Be(1);
    }

    [Fact]
    public async Task Two_events_for_one_cancellation_drop_once()
    {
        _bed.SeedBilled();
        _bed.PokSays(Info("canceled"));
        PokSubscriptionEvent canceled = _bed.StoreEvent(H.CanceledEvent, "canceled");
        PokSubscriptionEvent terminated = _bed.StoreEvent(H.TerminatedEvent, "canceled");

        await _bed.RunAsync(canceled);
        await _bed.RunAsync(terminated); // matches no studio now: the row forgot the POK subscription

        (await _bed.Db.SubscriptionRevenueEvents.CountAsync()).Should().Be(1);
        await _bed.Notifications.ReceivedWithAnyArgs(1).SendEmailAsync(default!, default!, default!, default);
        (await _bed.Db.PokSubscriptionEvents.CountAsync(e => e.ProcessedAt != null)).Should().Be(2);
    }

    [Fact]
    public async Task A_late_charge_after_the_cancellation_keeps_Free_records_the_payment_and_no_second_churn()
    {
        _bed.SeedBilled();
        _bed.PokSays(Info("canceled", externalId: null));
        await _bed.RunAsync(_bed.StoreEvent(H.CanceledEvent, "canceled"));

        // The charge that renewed the period arrives last. POK knows the studio by its id (externalCustomerId).
        _bed.PokSays(Info("canceled", externalId: _bed.Studio.Id.ToString()));
        await _bed.RunAsync(_bed.StoreEvent(H.ChargedEvent, "active", ChargedBody("charge-late-1")));

        Subscription row = await Row();
        row.PlanId.Should().Be(_bed.FreePlanId);
        (await _bed.Db.SubscriptionRevenueEvents.CountAsync(e => e.Type == RevenueEventType.Churn)).Should().Be(1);
        SubscriptionInvoicePayment payment = await _bed.Db.SubscriptionInvoicePayments.SingleAsync();
        payment.PokChargeId.Should().Be("charge-late-1");
        payment.StudioId.Should().Be(_bed.Studio.Id);
    }

    [Fact]
    public async Task A_late_past_due_event_after_a_renewal_leaves_the_studio_active()
    {
        _bed.SeedBilled();
        _bed.PokSays(Info("active", cycles: 3, periodEnd: UtcNow.AddDays(40))); // POK now: renewed
        PokSubscriptionEvent stored = _bed.StoreEvent(H.PastDueEvent, "past_due");

        await _bed.RunAsync(stored);

        Subscription row = await Row();
        row.Status.Should().Be(SubscriptionStatus.Active);
        row.CurrentPeriodEnd.Should().Be(UtcNow.AddDays(40));
        row.PastDueSince.Should().BeNull();
    }

    // ---- charges (R11) ---------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_renewal_charge_extends_the_period_and_records_one_payment_row()
    {
        _bed.SeedBilled();
        _bed.PokSays(Info("active", cycles: 2, periodEnd: UtcNow.AddDays(40)));
        PokSubscriptionEvent stored = _bed.StoreEvent(H.ChargedEvent, "active", ChargedBody("charge-0002"));

        await _bed.RunAsync(stored);

        (await Row()).CurrentPeriodEnd.Should().Be(UtcNow.AddDays(40));
        SubscriptionInvoicePayment payment = await _bed.Db.SubscriptionInvoicePayments.SingleAsync();
        payment.PokChargeId.Should().Be("charge-0002");
        payment.StripeInvoiceId.Should().BeNull();
        payment.IsWellFormed.Should().BeTrue();
        payment.AmountPaid.Should().Be(22m);
        payment.DiscountAmount.Should().Be(0m);
        payment.Currency.Should().Be("eur");
        payment.PaidAt.Should().Be(stored.EventCreatedAt);
        payment.PeriodStart.Should().Be(new DateTime(2026, 12, 3, 11, 0, 0, DateTimeKind.Utc));
        payment.MonthlyReferencePrice.Should().BeNull(); // monthly
    }

    [Fact]
    public async Task A_charge_id_already_recorded_is_skipped()
    {
        _bed.SeedBilled();
        _bed.PokSays(Info("active", cycles: 2));
        await _bed.RunAsync(_bed.StoreEvent(H.ChargedEvent, "active", ChargedBody("charge-dup")));
        await _bed.RunAsync(_bed.StoreEvent(H.ChargedEvent, "active", ChargedBody("charge-dup"))); // same charge, new event id

        (await _bed.Db.SubscriptionInvoicePayments.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task A_yearly_charge_carries_the_monthly_reference_price()
    {
        _bed.SeedBilled(yearly: true);
        _bed.PokSays(Info("active", cycles: 2));
        PokSubscriptionEvent stored = _bed.StoreEvent(H.ChargedEvent, "active", ChargedBody("charge-y", 220m), pokPlanId: "pokplan-solo-eur-y");

        await _bed.RunAsync(stored);

        (await _bed.Db.SubscriptionInvoicePayments.SingleAsync()).MonthlyReferencePrice.Should().Be(22m);
    }

    // W1 S5a R2 (Phi 6 Dec): a yearly charge is measured against the monthly price of the same kind, so an offer yearly
    // refund uses the offer monthly price and a standard one never picks up the offer's.
    [Theory]
    [InlineData(true, 4.40)]
    [InlineData(false, 22)]
    public async Task A_yearly_charge_takes_the_monthly_reference_of_its_own_kind(bool offerCharge, double expectedReference)
    {
        _bed.SeedBilled(yearly: true);
        PokSubscriptionPlan offerMonthly = PlanRow(PokPlanCatalog.SoloPlanId, BillingInterval.Monthly, "EUR", 4.40m, "pokplan-solo-eur-m-offer");
        PokSubscriptionPlan offerYearly = PlanRow(PokPlanCatalog.SoloPlanId, BillingInterval.Yearly, "EUR", 44m, "pokplan-solo-eur-y-offer");
        offerMonthly.IsLaunchOffer = true;
        offerYearly.IsLaunchOffer = true;
        _bed.Db.PokSubscriptionPlans.AddRange(offerMonthly, offerYearly);
        if (offerCharge)
        {
            Subscription sub = await _bed.Db.Subscriptions.SingleAsync();
            sub.PokSubscriptionPlanId = offerYearly.Id;
            sub.BilledUnitAmount = 44m;
        }
        await _bed.Db.SaveChangesAsync();
        _bed.Db.ChangeTracker.Clear();
        _bed.PokSays(Info("active", cycles: 2));
        PokSubscriptionEvent stored = _bed.StoreEvent(H.ChargedEvent, "active",
            ChargedBody("charge-y-kind", offerCharge ? 44m : 220m),
            pokPlanId: offerCharge ? "pokplan-solo-eur-y-offer" : "pokplan-solo-eur-y");

        await _bed.RunAsync(stored);

        (await _bed.Db.SubscriptionInvoicePayments.SingleAsync()).MonthlyReferencePrice.Should().Be((decimal)expectedReference);
    }

    [Fact]
    public async Task A_simulated_charge_without_an_id_is_keyed_by_the_event()
    {
        _bed.SeedBilled();
        _bed.PokSays(Info("active", cycles: 1));
        PokSubscriptionEvent stored = _bed.StoreEvent(H.ChargedEvent, "active", ChargedBody(chargeId: null));

        await _bed.RunAsync(stored);

        (await _bed.Db.SubscriptionInvoicePayments.SingleAsync()).PokChargeId.Should().Be("evt:" + stored.EventId);
    }

    [Theory]
    [InlineData("production", true)]
    [InlineData("staging", false)]
    public async Task A_charge_without_an_id_on_production_POK_is_recorded_with_a_warning(string environment, bool warns)
    {
        _bed.SeedBilled();
        _bed.PokSays(Info("active", cycles: 1));
        _bed.Pok.Environment.Returns(environment);
        PokSubscriptionEvent stored = _bed.StoreEvent(H.ChargedEvent, "active", ChargedBody(chargeId: null));
        ListLogger<H> logger = new();

        await new H(_bed.Db, _bed.Pok, _bed.Sync(), _bed.Notifications, _bed.Clock, _bed.Upgrades(), logger)
            .Handle(new ProcessPokSubscriptionEventCommand(stored.Id), default);

        (await _bed.Db.SubscriptionInvoicePayments.SingleAsync()).PokChargeId.Should().Be("evt:" + stored.EventId);
        logger.Messages(Microsoft.Extensions.Logging.LogLevel.Warning).Any(m => m.Contains("no charge id on production POK"))
            .Should().Be(warns);
    }

    [Fact]
    public async Task A_charge_that_did_not_succeed_records_no_payment()
    {
        _bed.SeedBilled();
        _bed.PokSays(Info("active", cycles: 2));

        await _bed.RunAsync(_bed.StoreEvent(H.ChargedEvent, "active", ChargedBody("charge-f", status: "failed")));

        (await _bed.Db.SubscriptionInvoicePayments.AnyAsync()).Should().BeFalse();
    }

    // ---- card expiring, audit ------------------------------------------------------------------------------------------

    [Fact]
    public async Task Card_expiring_emails_the_owner_of_a_live_subscription()
    {
        _bed.SeedBilled();

        await _bed.RunAsync(_bed.StoreEvent(H.CardExpiringEvent));

        await _bed.Notifications.Received(1).SendEmailAsync(
            OwnerEmail, "Your card for TattooOS expires soon", Arg.Any<string>(), Arg.Any<CancellationToken>());
        (await _bed.Db.NotificationLogs.SingleAsync()).IsSuccess.Should().BeTrue();
        await _bed.Pok.DidNotReceiveWithAnyArgs().GetSubscriptionAsync(default!, default!, default);
    }

    [Fact]
    public async Task Card_expiring_for_a_subscription_the_studio_no_longer_holds_sends_nothing()
    {
        _bed.SeedBilled(s => s.PokSubscriptionId = "poksub-newer");

        await _bed.RunAsync(_bed.StoreEvent(H.CardExpiringEvent));

        await _bed.Notifications.DidNotReceiveWithAnyArgs().SendEmailAsync(default!, default!, default!, default);
        (await _bed.Db.PokSubscriptionEvents.SingleAsync()).ProcessedAt.Should().NotBeNull();
    }

    [Theory]
    [InlineData("customer", 1)]
    [InlineData("merchant", 0)]
    public async Task A_cancellation_from_POKs_portal_is_audited_for_the_admin(string initiatedBy, int audits)
    {
        _bed.SeedBilled();
        _bed.PokSays(Info("active", cancelAtPeriodEnd: true));
        string body = "{\"data\":{\"subscription\":{\"id\":\"" + PokId + "\"},\"atPeriodEnd\":true,\"initiatedBy\":\"" + initiatedBy + "\"}}";

        await _bed.RunAsync(_bed.StoreEvent(H.CancellationScheduledEvent, "active", body));

        (await Row()).CancelAtPeriodEnd.Should().BeTrue();
        List<AuditLogEntry> entries = await _bed.Db.AuditLogEntries.ToListAsync();
        entries.Should().HaveCount(audits);
        if (audits == 1)
        {
            entries[0].Action.Should().Be(AuditActions.SubscriptionCancellationScheduledOnPok);
            entries[0].StudioId.Should().Be(_bed.Studio.Id);
            entries[0].Metadata.Should().NotContain(PokId); // prefix only
        }
    }

    // ---- attempts --------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_failed_run_counts_the_attempt_keeps_only_the_type_and_POKs_codes_and_rethrows()
    {
        _bed.SeedBilled();
        _bed.Pok.GetSubscriptionAsync(Merchant, PokId, Arg.Any<CancellationToken>())
            .ThrowsAsync(new PokSubscriptionRequestRejectedException(500, 12345));
        PokSubscriptionEvent stored = _bed.StoreEvent(H.PastDueEvent, "past_due");

        Func<Task> act = () => _bed.Process().Handle(new ProcessPokSubscriptionEventCommand(stored.Id), default);

        await act.Should().ThrowAsync<PokSubscriptionRequestRejectedException>();
        _bed.Db.ChangeTracker.Clear();
        PokSubscriptionEvent after = await _bed.Db.PokSubscriptionEvents.SingleAsync();
        after.ProcessingAttempts.Should().Be(1);
        after.LastError.Should().Be("PokSubscriptionRequestRejectedException 500 12345");
        after.ProcessedAt.Should().BeNull();
    }

    [Fact]
    public async Task A_second_failure_counts_a_second_attempt_and_a_plain_error_keeps_its_type_only()
    {
        _bed.SeedBilled();
        _bed.Pok.GetSubscriptionAsync(Merchant, PokId, Arg.Any<CancellationToken>())
            .ThrowsAsync(new ServiceUnavailableException("Vault is sealed: details that must not be stored"));
        PokSubscriptionEvent stored = _bed.StoreEvent(H.PastDueEvent, "past_due");

        for (int i = 0; i < 2; i++)
        {
            Func<Task> act = () => _bed.Process().Handle(new ProcessPokSubscriptionEventCommand(stored.Id), default);
            await act.Should().ThrowAsync<ServiceUnavailableException>();
            _bed.Db.ChangeTracker.Clear();
        }

        PokSubscriptionEvent after = await _bed.Db.PokSubscriptionEvents.SingleAsync();
        after.ProcessingAttempts.Should().Be(2);
        after.LastError.Should().Be(nameof(ServiceUnavailableException));
    }
}
