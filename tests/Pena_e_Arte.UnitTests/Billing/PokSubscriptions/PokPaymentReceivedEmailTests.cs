using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Pena_e_Arte.Application.Billing.PokSubscriptions;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.UnitTests.Helpers;
using Xunit;
using static Pena_e_Arte.UnitTests.Billing.PokSubscriptions.PokCheckoutTestData;
using static Pena_e_Arte.UnitTests.Billing.PokSubscriptions.PokLifecycleTestBed;
using H = Pena_e_Arte.Application.Billing.PokSubscriptions.ProcessPokSubscriptionEventHandler;

namespace Pena_e_Arte.UnitTests.Billing.PokSubscriptions;

/// <summary>Phi, 11 Dec 2026: the owner gets one "payment received" email per card charge, and a failing email never
/// costs the payment.</summary>
public class PokPaymentReceivedEmailTests
{
    private readonly PokLifecycleTestBed _bed = new();

    private List<(string To, string Subject, string Body)> Sent() => _bed.Notifications.ReceivedCalls()
        .Where(c => c.GetMethodInfo().Name == nameof(INotificationService.SendEmailAsync))
        .Select(c => ((string)c.GetArguments()[0]!, (string)c.GetArguments()[1]!, (string)c.GetArguments()[2]!))
        .Where(m => m.Item2.StartsWith("Payment received", StringComparison.Ordinal))
        .ToList();

    private Task Charge(string chargeId = "charge-1", decimal amount = 22m, string status = "succeeded", string currency = "EUR",
        string pokPlanId = "pokplan-solo-eur-m", DateTime? createdAt = null, string pokSubscriptionId = PokId) =>
        _bed.RunAsync(_bed.StoreEvent(H.ChargedEvent, "active", ChargedBody(chargeId, amount, status, currency),
            pokPlanId: pokPlanId, createdAt: createdAt, pokSubscriptionId: pokSubscriptionId));

    [Fact]
    public async Task The_first_payment_activates_the_plan_and_emails_the_owner_the_amount_plan_and_renewal_date()
    {
        _bed.SeedCheckoutOnly();
        _bed.PokSays(Info("active", periodEnd: new DateTime(2027, 1, 11, 12, 58, 9, DateTimeKind.Utc)));

        await Charge(amount: 400m, currency: "ALL", pokPlanId: "pokplan-solo-all-m");

        (await _bed.Db.Subscriptions.SingleAsync()).Status.Should().Be(SubscriptionStatus.Active);
        (string to, string subject, string body) = Sent().Should().ContainSingle().Subject;
        to.Should().Be(OwnerEmail);
        subject.Should().Be("Payment received: 400.00 ALL for TattooOS Solo (monthly)");
        body.Should().Contain("On 3 December 2026 we received your card payment of 400.00 ALL for TattooOS Solo (monthly).")
            .And.Contain("Your plan renews on 11 January 2027, and the same card is charged then.")
            .And.Contain("TattooOS payments are made to Ali Kreku, so on your bank statement this payment appears as ALI KREKU TIRANA ALB.")
            .And.Contain("It isn't a tax invoice.")
            .And.NotContain("won't renew");
        NotificationLog log = await _bed.Db.NotificationLogs.SingleAsync();
        log.StudioId.Should().Be(_bed.Studio.Id);
        log.Subject.Should().Be(subject);
        log.IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task Every_renewal_is_confirmed_too()
    {
        _bed.SeedBilled();
        _bed.PokSays(Info("active", cycles: 2, periodEnd: UtcNow.AddDays(40)));
        await Charge("charge-jan");
        await Charge("charge-feb");

        Sent().Should().HaveCount(2);
    }

    [Fact]
    public async Task A_charge_reported_twice_is_confirmed_once()
    {
        _bed.SeedBilled();
        _bed.PokSays(Info("active", cycles: 2));
        await Charge("charge-dup");
        await Charge("charge-dup"); // the same charge under a new event id

        Sent().Should().ContainSingle();
    }

    [Fact]
    public async Task A_job_retried_after_a_later_step_failed_confirms_the_payment_once()
    {
        _bed.SeedBilled();
        _bed.PokSays(Info("active", cycles: 2, periodEnd: UtcNow.AddDays(40)));
        PokSubscriptionEvent stored = _bed.StoreEvent(H.ChargedEvent, "active", ChargedBody("charge-retry"));
        // The payment is saved and the email sent; then the save that moves the period end fails, and Hangfire retries.
        _bed.SaveFault.FailWhen = db => db.ChangeTracker.Entries<Subscription>().Any(e => e.State == EntityState.Modified);

        await FluentActions.Awaiting(() => _bed.RunAsync(stored)).Should().ThrowAsync<DbUpdateException>();
        _bed.Db.ChangeTracker.Clear();
        await _bed.RunAsync(stored);

        _bed.SaveFault.Failed.Should().Be(1);
        (await _bed.Db.PokSubscriptionEvents.SingleAsync()).ProcessedAt.Should().NotBeNull();
        Sent().Should().ContainSingle();
    }

    [Fact]
    public async Task A_plan_already_set_to_end_is_not_said_to_renew()
    {
        _bed.SeedBilled();
        _bed.PokSays(Info("active", periodEnd: new DateTime(2027, 1, 11, 9, 0, 0, DateTimeKind.Utc), cancelAtPeriodEnd: true));
        await Charge();

        Sent().Should().ContainSingle().Which.Body.Should()
            .Contain("Your plan ends on 11 January 2027 and won't renew.").And.NotContain("renews on");
    }

    [Fact]
    public async Task A_late_charge_on_a_subscription_the_studio_left_confirms_the_money_and_promises_nothing()
    {
        _bed.SeedBilled(s => s.PokSubscriptionId = "poksub-newer");
        _bed.Pok.GetSubscriptionAsync(Merchant, PokId, Arg.Any<CancellationToken>())
            .Returns(Info("active", externalId: _bed.Studio.Id.ToString()));
        await Charge("charge-late");

        Sent().Should().ContainSingle().Which.Body.Should()
            .Contain("we received your card payment of 22.00 EUR").And.NotContain("renew").And.NotContain("Your plan ends");
    }

    [Theory]
    [InlineData("failed", 22)]
    [InlineData("succeeded", 0)]
    public async Task A_charge_that_took_no_money_is_not_confirmed(string status, int amount)
    {
        _bed.SeedBilled();
        _bed.PokSays(Info("active"));
        await Charge(amount: amount, status: status);

        Sent().Should().BeEmpty();
    }

    [Fact]
    public async Task Dates_are_in_the_studios_time_zone()
    {
        _bed.SeedBilled();
        Studio studio = await _bed.Db.Studios.SingleAsync();
        studio.Timezone = "Europe/Tirane";
        await _bed.Db.SaveChangesAsync();
        _bed.Db.ChangeTracker.Clear();
        _bed.PokSays(Info("active", periodEnd: new DateTime(2027, 1, 10, 23, 30, 0, DateTimeKind.Utc)));

        await Charge(createdAt: new DateTime(2026, 12, 10, 23, 30, 0, DateTimeKind.Utc));

        Sent().Should().ContainSingle().Which.Body.Should().Contain("On 11 December 2026").And.Contain("renews on 11 January 2027");
    }

    [Theory]
    [InlineData("pokplan-vetaura")]
    [InlineData("")]
    [InlineData("POKPLAN-SOLO-EUR-M")]
    public async Task An_event_without_an_owned_plan_is_skipped_even_for_a_current_subscription(string pokPlanId)
    {
        _bed.SeedBilled();
        _bed.PokSays(Info("active", cycles: 2, periodEnd: UtcNow.AddDays(40)));
        await Charge(pokPlanId: pokPlanId);

        Sent().Should().BeEmpty();
        (await _bed.Db.SubscriptionInvoicePayments.CountAsync()).Should().Be(0);
        (await _bed.Db.SubscriptionRevenueEvents.CountAsync()).Should().Be(0);
        (await _bed.Db.Subscriptions.SingleAsync()).CurrentPeriodEnd.Should().Be(UtcNow.AddDays(10));
        PokSubscriptionEvent stored = await _bed.Db.PokSubscriptionEvents.SingleAsync();
        stored.ProcessedAt.Should().Be(UtcNow);
        stored.ProcessingAttempts.Should().Be(0);
        stored.LastError.Should().BeNull();
        await _bed.Pok.DidNotReceiveWithAnyArgs().GetSubscriptionAsync(default!, default!, default);
    }

    [Fact]
    public async Task An_archived_owned_plan_can_still_send_a_renewal_confirmation()
    {
        _bed.SeedBilled();
        PokSubscriptionPlan archived = await _bed.Db.PokSubscriptionPlans.SingleAsync(p => p.Id == _bed.SoloEurMonthly.Id);
        archived.IsActive = false;
        await _bed.Db.SaveChangesAsync();
        _bed.PokSays(Info("active", cycles: 2));
        await Charge();

        Sent().Should().ContainSingle();
        (await _bed.Db.SubscriptionInvoicePayments.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task The_studio_name_is_encoded()
    {
        _bed.SeedBilled();
        Studio studio = await _bed.Db.Studios.SingleAsync();
        studio.Name = "Ink <b>& Co";
        await _bed.Db.SaveChangesAsync();
        _bed.Db.ChangeTracker.Clear();
        _bed.PokSays(Info("active"));
        await Charge();

        Sent().Should().ContainSingle().Which.Body.Should().Contain("Hi Ink &lt;b&gt;&amp; Co team");
    }

    [Fact]
    public async Task An_email_that_fails_leaves_the_payment_recorded_and_the_event_processed()
    {
        _bed.SeedBilled();
        _bed.PokSays(Info("active", cycles: 2, periodEnd: UtcNow.AddDays(40)));
        _bed.Notifications.SendEmailAsync(default!, default!, default!, default).ThrowsAsyncForAnyArgs(new HttpRequestException("down"));

        await Charge();

        (await _bed.Db.SubscriptionInvoicePayments.CountAsync()).Should().Be(1);
        (await _bed.Db.Subscriptions.SingleAsync()).CurrentPeriodEnd.Should().Be(UtcNow.AddDays(40));
        (await _bed.Db.PokSubscriptionEvents.SingleAsync()).ProcessedAt.Should().NotBeNull();
        (await _bed.Db.NotificationLogs.SingleAsync()).IsSuccess.Should().BeFalse();
    }

    [Fact]
    public async Task A_studio_without_an_owner_address_still_has_its_payment_recorded()
    {
        _bed.SeedBilled();
        Studio studio = await _bed.Db.Studios.SingleAsync();
        studio.OwnerEmail = string.Empty;
        await _bed.Db.SaveChangesAsync();
        _bed.Db.ChangeTracker.Clear();
        _bed.PokSays(Info("active"));
        await Charge();

        Sent().Should().BeEmpty();
        (await _bed.Db.SubscriptionInvoicePayments.CountAsync()).Should().Be(1);
    }
}
