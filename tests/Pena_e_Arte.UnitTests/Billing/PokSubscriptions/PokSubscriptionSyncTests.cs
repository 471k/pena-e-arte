using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Pena_e_Arte.Application.Billing.PokSubscriptions;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Xunit;
using static Pena_e_Arte.UnitTests.Billing.PokSubscriptions.PokCheckoutTestData;
using static Pena_e_Arte.UnitTests.Billing.PokSubscriptions.PokLifecycleTestBed;

namespace Pena_e_Arte.UnitTests.Billing.PokSubscriptions;

// W1 S3 Phase 1: the apply method (R2), one test per row of the prompt's mapping table, plus R6 vs R7.
public class PokSubscriptionSyncTests
{
    private readonly PokLifecycleTestBed _bed = new();

    private async Task<PokSyncResult> Apply(PokSubscriptionInfo info, string? eventId = null, DateTime? failedAt = null)
    {
        PokSyncResult result = await _bed.Sync().ApplyAsync(
            _bed.Studio.Id, info, new PokSyncSource("test", eventId, failedAt), default);
        _bed.Db.ChangeTracker.Clear();
        return result;
    }

    private Task<Subscription> Row() => _bed.Db.Subscriptions.SingleAsync();

    [Fact]
    public async Task Pending_changes_nothing()
    {
        _bed.SeedCheckoutOnly();

        PokSyncResult result = await Apply(Info("pending", cycles: 0));

        result.Outcome.Should().Be(PokSyncOutcome.NoChange);
        (await Row()).Status.Should().Be(SubscriptionStatus.Trialing);
    }

    [Fact]
    public async Task Active_on_a_row_never_activated_activates_through_PokActivation()
    {
        _bed.SeedCheckoutOnly();

        PokSyncResult result = await Apply(Info("active"));

        result.Outcome.Should().Be(PokSyncOutcome.Activated);
        Subscription row = await Row();
        row.Status.Should().Be(SubscriptionStatus.Active);
        row.BilledUnitAmount.Should().Be(22m);
        (await _bed.Db.SubscriptionRevenueEvents.SingleAsync()).Type.Should().Be(RevenueEventType.New);
    }

    [Fact]
    public async Task Active_with_a_later_period_extends_the_paid_period()
    {
        _bed.SeedBilled();

        PokSyncResult result = await Apply(Info("active", cycles: 2, periodEnd: UtcNow.AddDays(40)));

        result.Outcome.Should().Be(PokSyncOutcome.PeriodExtended);
        (await Row()).CurrentPeriodEnd.Should().Be(UtcNow.AddDays(40));
        (await _bed.Db.SubscriptionRevenueEvents.AnyAsync()).Should().BeFalse();
    }

    [Fact]
    public async Task Active_with_an_earlier_period_keeps_the_later_one()
    {
        _bed.SeedBilled(s => s.CurrentPeriodEnd = UtcNow.AddDays(40));

        PokSyncResult result = await Apply(Info("active", periodEnd: UtcNow.AddDays(10)));

        result.Outcome.Should().Be(PokSyncOutcome.AlreadyActive);
        (await Row()).CurrentPeriodEnd.Should().Be(UtcNow.AddDays(40));
    }

    [Fact]
    public async Task Active_with_cancel_at_period_end_schedules_the_cancel_and_emails_once()
    {
        _bed.SeedBilled();

        PokSyncResult first = await Apply(Info("active", cancelAtPeriodEnd: true));
        PokSyncResult second = await Apply(Info("active", cancelAtPeriodEnd: true));

        first.Outcome.Should().Be(PokSyncOutcome.CancelScheduled);
        second.Outcome.Should().Be(PokSyncOutcome.AlreadyActive);
        Subscription row = await Row();
        row.CancelAtPeriodEnd.Should().BeTrue();
        row.Status.Should().Be(SubscriptionStatus.Active);
        await _bed.Notifications.Received(1).SendEmailAsync(
            OwnerEmail, Arg.Is<string>(s => s.StartsWith("Your Solo plan ends on")), Arg.Any<string>(), Arg.Any<CancellationToken>());
        (await _bed.Db.NotificationLogs.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task Active_while_past_due_recovers()
    {
        _bed.SeedBilled(s => { s.Status = SubscriptionStatus.PastDue; s.PastDueSince = UtcNow.AddDays(-2); });

        PokSyncResult result = await Apply(Info("active", cycles: 2, periodEnd: UtcNow.AddDays(30)), eventId: "evt-recover");

        result.Outcome.Should().Be(PokSyncOutcome.Recovered);
        Subscription row = await Row();
        row.Status.Should().Be(SubscriptionStatus.Active);
        row.PastDueSince.Should().BeNull();
        row.CurrentPeriodEnd.Should().Be(UtcNow.AddDays(30));
        SubscriptionRevenueEvent recovered = await _bed.Db.SubscriptionRevenueEvents.SingleAsync();
        recovered.Type.Should().Be(RevenueEventType.Recovered);
        recovered.StripeEventId.Should().Be("pok:evt-recover");
        await _bed.Access.Received(1).InvalidateCacheAsync(_bed.Studio.Id, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Past_due_on_an_active_row_becomes_PastDue_from_the_failed_event_and_keeps_its_plan()
    {
        _bed.SeedBilled();
        DateTime failedAt = UtcNow.AddHours(-3);

        PokSyncResult result = await Apply(Info("past_due"), eventId: "evt-failed", failedAt: failedAt);

        result.Outcome.Should().Be(PokSyncOutcome.PastDue);
        Subscription row = await Row();
        row.Status.Should().Be(SubscriptionStatus.PastDue);
        row.PastDueSince.Should().Be(failedAt);
        row.PlanId.Should().Be(PokPlanCatalog.SoloPlanId);
        SubscriptionRevenueEvent pastDue = await _bed.Db.SubscriptionRevenueEvents.SingleAsync();
        pastDue.Type.Should().Be(RevenueEventType.PastDue);
        pastDue.StripeEventId.Should().Be("pok:evt-failed"); // R10
        await _bed.Access.Received(1).InvalidateCacheAsync(_bed.Studio.Id, Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(SubscriptionStatus.Active, "past_due", RevenueEventType.PastDue)]
    [InlineData(SubscriptionStatus.PastDue, "active", RevenueEventType.Recovered)]
    public async Task A_lek_plans_failed_and_recovered_payments_are_in_the_revenue_history_in_lek(
        SubscriptionStatus stored, string pokSays, RevenueEventType expected)
    {
        _bed.SeedBilled(s => { s.Status = stored; s.BilledCurrency = "all"; s.BilledUnitAmount = 2000m; });
        PokSubscriptionPlan planRow = await _bed.Db.PokSubscriptionPlans.SingleAsync(p => p.Id == _bed.SoloEurMonthly.Id);
        (planRow.Currency, planRow.Amount) = ("ALL", 2000m);
        await _bed.Db.SaveChangesAsync();
        _bed.Db.ChangeTracker.Clear();

        await Apply(Info(pokSays, cycles: 2), eventId: "evt-lek");

        SubscriptionRevenueEvent row = await _bed.Db.SubscriptionRevenueEvents.SingleAsync();
        row.Type.Should().Be(expected);
        (row.MrrBefore, row.MrrAfter, row.Currency).Should().Be((2000m, 2000m, "all"));
    }

    [Fact]
    public async Task Past_due_without_an_event_time_uses_now()
    {
        _bed.SeedBilled();

        await Apply(Info("past_due"));

        (await Row()).PastDueSince.Should().Be(UtcNow);
    }

    [Fact]
    public async Task Past_due_on_a_PastDue_row_changes_nothing_else()
    {
        DateTime since = UtcNow.AddDays(-2);
        _bed.SeedBilled(s => { s.Status = SubscriptionStatus.PastDue; s.PastDueSince = since; });

        PokSyncResult result = await Apply(Info("past_due"), failedAt: UtcNow);

        result.Outcome.Should().Be(PokSyncOutcome.NoChange);
        (await Row()).PastDueSince.Should().Be(since);
        (await _bed.Db.SubscriptionRevenueEvents.AnyAsync()).Should().BeFalse();
    }

    [Theory]
    [InlineData("canceled", "Your subscription was cancelled")]
    [InlineData("unpaid", "every retry failed")]
    [InlineData("expired", "Your subscription has ended")]
    public async Task A_terminal_state_on_an_activated_subscription_drops_the_studio_to_Free(string status, string why)
    {
        _bed.SeedBilled(s => { s.CancelAtPeriodEnd = true; s.PastDueSince = UtcNow.AddDays(-1); });

        PokSyncResult result = await Apply(Info(status), eventId: "evt-end");

        result.Outcome.Should().Be(PokSyncOutcome.DroppedToFree);
        Subscription row = await Row();
        row.PlanId.Should().Be(_bed.FreePlanId);
        row.Status.Should().Be(SubscriptionStatus.Active);
        row.BilledUnitAmount.Should().Be(0m);
        row.CurrentPeriodEnd.Should().Be(UtcNow.AddYears(50));
        row.CancelAtPeriodEnd.Should().BeFalse();
        row.PastDueSince.Should().BeNull();
        row.PokSubscriptionId.Should().BeNull();
        row.PokSubscriptionPlanId.Should().BeNull();
        row.PokMerchantId.Should().BeNull();

        SubscriptionRevenueEvent churn = await _bed.Db.SubscriptionRevenueEvents.SingleAsync();
        churn.Type.Should().Be(RevenueEventType.Churn);
        churn.MrrBefore.Should().Be(22m);
        churn.MrrAfter.Should().Be(0m);
        churn.PlanId.Should().Be(PokPlanCatalog.SoloPlanId); // the plan it left
        churn.StripeEventId.Should().Be("pok:evt-end");

        await _bed.Notifications.Received(1).SendEmailAsync(
            OwnerEmail, "Your studio is now on the Free plan", Arg.Is<string>(b => b.Contains(why)), Arg.Any<CancellationToken>());
        await _bed.Access.Received(1).InvalidateCacheAsync(_bed.Studio.Id, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task An_ALL_plan_dropping_to_Free_still_writes_its_churn_row()
    {
        // Seen in the 4 Dec staging run: an ALL plan read 0 before and after, so its churn row was dropped. Since MRR2
        // (11 Dec 2026) the row carries what the studio paid, in lek.
        _bed.SeedBilled(s => { s.BilledCurrency = "all"; s.BilledUnitAmount = 2000m; });
        PokSubscriptionPlan planRow = await _bed.Db.PokSubscriptionPlans.SingleAsync(p => p.Id == _bed.SoloEurMonthly.Id);
        planRow.Currency = "ALL";
        planRow.Amount = 2000m;
        await _bed.Db.SaveChangesAsync();
        _bed.Db.ChangeTracker.Clear();

        PokSyncResult result = await Apply(Info("canceled"), eventId: "evt-all-end");

        result.Outcome.Should().Be(PokSyncOutcome.DroppedToFree);
        SubscriptionRevenueEvent churn = await _bed.Db.SubscriptionRevenueEvents.SingleAsync();
        churn.Type.Should().Be(RevenueEventType.Churn);
        churn.MrrBefore.Should().Be(2000m);
        churn.MrrAfter.Should().Be(0m);
        churn.Currency.Should().Be("all", "the plan's currency, though the studio is on Free (in euros) by now");
        churn.PlanId.Should().Be(PokPlanCatalog.SoloPlanId);
        churn.StripeEventId.Should().Be("pok:evt-all-end");
    }

    [Theory]
    [InlineData("canceled")]
    [InlineData("expired")]
    public async Task A_checkout_that_never_activated_ends_by_forgetting_it_and_the_trial_keeps_its_trial(string status)
    {
        _bed.SeedCheckoutOnly();

        PokSyncResult result = await Apply(Info(status, cycles: 0));

        result.Outcome.Should().Be(PokSyncOutcome.PendingCheckoutEnded);
        Subscription row = await Row();
        row.Status.Should().Be(SubscriptionStatus.Trialing);
        row.TrialExpiresAt.Should().Be(UtcNow.AddDays(5));
        row.PokSubscriptionId.Should().BeNull();
        row.PokMerchantId.Should().BeNull();
        (await _bed.Db.SubscriptionRevenueEvents.AnyAsync()).Should().BeFalse();
        await _bed.Notifications.DidNotReceiveWithAnyArgs().SendEmailAsync(default!, default!, default!, default);
    }

    [Fact]
    public async Task A_dead_checkout_never_drops_a_cash_studio_on_the_same_plan_and_amount()
    {
        // Cash-billed Solo EUR 22 (same plan, amount and currency as the POK row), with an abandoned POK checkout. Only
        // POK's charge count tells them apart: zero charges = the checkout never activated anything (R7, not R6).
        _bed.SeedBilled();

        PokSyncResult result = await Apply(Info("canceled", cycles: 0));

        result.Outcome.Should().Be(PokSyncOutcome.PendingCheckoutEnded);
        Subscription row = await Row();
        row.PlanId.Should().Be(PokPlanCatalog.SoloPlanId);
        row.BilledUnitAmount.Should().Be(22m);
        (await _bed.Db.SubscriptionRevenueEvents.AnyAsync()).Should().BeFalse();
    }

    [Fact]
    public async Task Trialing_on_POK_is_logged_and_changes_nothing()
    {
        _bed.SeedBilled();

        PokSyncResult result = await Apply(Info("trialing"));

        result.Outcome.Should().Be(PokSyncOutcome.Unhandled);
        (await Row()).Status.Should().Be(SubscriptionStatus.Active);
    }

    [Fact]
    public async Task A_POK_subscription_that_is_not_the_stored_one_changes_nothing()
    {
        _bed.SeedBilled(s => s.PokSubscriptionId = "poksub-newer");

        PokSyncResult result = await Apply(Info("canceled"));

        result.Outcome.Should().Be(PokSyncOutcome.NotCurrent);
        (await Row()).PlanId.Should().Be(PokPlanCatalog.SoloPlanId);
    }
}
