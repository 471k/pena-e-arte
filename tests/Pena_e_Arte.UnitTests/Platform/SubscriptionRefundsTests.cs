using FluentAssertions;
using FluentValidation.Results;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Pena_e_Arte.Application.Billing.Queries;
using Pena_e_Arte.Application.Platform.Commands;
using Pena_e_Arte.Application.Platform.Queries;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.UnitTests.ConsentForms;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Platform;

// W1 S4b: refunds owed by bank transfer: the admin list, "Mark as paid", the dashboard figures and the owner's Billing.
public class SubscriptionRefundsTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);
    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly FixedTimeProvider _clock = new(Now);
    private readonly ICurrentUser _admin = Substitute.For<ICurrentUser>();
    private readonly Guid _adminId = Guid.NewGuid();

    public SubscriptionRefundsTests() => _admin.UserId.Returns(_adminId);

    private (Studio Studio, Subscription Subscription) SeedStudio(string name = "Ink Soul")
    {
        Studio studio = new() { Name = name, Slug = $"s-{Guid.NewGuid():N}"[..20], City = "Tirana", IsActive = true, Currency = "EUR" };
        _db.Studios.Add(studio);
        Subscription subscription = new()
        {
            StudioId = studio.Id,
            Status = SubscriptionStatus.Active,
            CurrentPeriodEnd = Now.UtcDateTime.AddDays(10),
        };
        _db.Subscriptions.Add(subscription);
        _db.SaveChanges();
        return (studio, subscription);
    }

    private SubscriptionRefund Refund(
        Subscription subscription, decimal amount, RefundMethod method, RefundStatus status, DateTime createdAt,
        string currency = "eur", DateTime? paidAt = null)
    {
        SubscriptionRefund refund = new()
        {
            SubscriptionId = subscription.Id,
            StudioId = subscription.StudioId,
            SubscriptionInvoicePaymentId = Guid.NewGuid(),
            StripeInvoiceId = method == RefundMethod.Stripe ? "in_1" : string.Empty,
            Method = method,
            Amount = amount,
            Currency = currency,
            Rule = RefundRule.YearlyFormula,
            InitiatedByUserId = Guid.NewGuid(),
            Status = status,
            CreatedAt = createdAt,
            PaidAt = paidAt,
        };
        _db.SubscriptionRefunds.Add(refund);
        _db.SaveChanges();
        return refund;
    }

    private MarkRefundPaidHandler MarkPaid() => new(_db, _admin, _clock, NullLogger<MarkRefundPaidHandler>.Instance);

    private Task<SubscriptionRefundsResponse> List(string tab) =>
        new GetSubscriptionRefundsHandler(_db, _clock).Handle(new GetSubscriptionRefundsQuery(tab), default);

    // ---- the list ----

    [Fact]
    public async Task To_pay_lists_owed_bank_transfers_oldest_first_with_their_due_date_and_studio()
    {
        (Studio studio, Subscription sub) = SeedStudio();
        SubscriptionRefund older = Refund(sub, 154m, RefundMethod.BankTransfer, RefundStatus.Pending, Now.UtcDateTime.AddDays(-10));
        SubscriptionRefund newer = Refund(sub, 22m, RefundMethod.BankTransfer, RefundStatus.Pending, Now.UtcDateTime.AddDays(-1));
        Refund(sub, 0m, RefundMethod.BankTransfer, RefundStatus.Succeeded, Now.UtcDateTime.AddDays(-2)); // recorded "no refund"
        Refund(sub, 50m, RefundMethod.Stripe, RefundStatus.Pending, Now.UtcDateTime.AddDays(-3)); // Stripe: not ours to pay

        SubscriptionRefundsResponse result = await List(GetSubscriptionRefundsQuery.ToPay);

        result.TotalCount.Should().Be(2);
        result.Items.Select(i => i.Id).Should().Equal(older.Id, newer.Id);
        result.Items[0].StudioName.Should().Be(studio.Name);
        result.Items[0].DueBy.Should().Be(older.CreatedAt.AddDays(14), "Terms 8(f): within 14 days");
        result.Items[0].Method.Should().Be("BankTransfer");
    }

    [Fact]
    public async Task Paid_lists_bank_transfers_marked_paid_in_the_last_90_days_newest_first()
    {
        (_, Subscription sub) = SeedStudio();
        SubscriptionRefund recent = Refund(sub, 22m, RefundMethod.BankTransfer, RefundStatus.Succeeded, Now.UtcDateTime.AddDays(-20), paidAt: Now.UtcDateTime.AddDays(-2));
        SubscriptionRefund earlier = Refund(sub, 30m, RefundMethod.BankTransfer, RefundStatus.Succeeded, Now.UtcDateTime.AddDays(-40), paidAt: Now.UtcDateTime.AddDays(-30));
        Refund(sub, 40m, RefundMethod.BankTransfer, RefundStatus.Succeeded, Now.UtcDateTime.AddDays(-200), paidAt: Now.UtcDateTime.AddDays(-100));

        SubscriptionRefundsResponse result = await List(GetSubscriptionRefundsQuery.Paid);

        result.Items.Select(i => i.Id).Should().Equal(recent.Id, earlier.Id);
    }

    [Theory]
    [InlineData("ToPay", true)]
    [InlineData("Paid", true)]
    [InlineData("Failed", false)]
    [InlineData("", false)]
    public void The_tab_must_be_ToPay_or_Paid(string tab, bool valid) =>
        new GetSubscriptionRefundsValidator().Validate(new GetSubscriptionRefundsQuery(tab)).IsValid.Should().Be(valid);

    // ---- Mark as paid ----

    [Theory]
    [InlineData("TRF-2026-0042", true)]
    [InlineData("Transfer 6 Dec, Ink Soul", true)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData("AL47 2121 1009 0000 0002 3569 8741", false)]
    [InlineData("al47212110090000000235698741", false)]
    [InlineData("DE89370400440532013000", false)]
    public void The_reference_is_required_and_never_an_account_number(string reference, bool valid)
    {
        ValidationResult result = new MarkRefundPaidValidator().Validate(new MarkRefundPaidCommand(Guid.NewGuid(), reference));

        result.IsValid.Should().Be(valid);
        if (!valid && reference.Trim().Length > 0)
            result.Errors.Should().Contain(e => e.ErrorMessage == MarkRefundPaidValidator.NotAnAccountNumber);
    }

    [Fact]
    public void A_reference_longer_than_64_characters_is_refused() =>
        new MarkRefundPaidValidator().Validate(new MarkRefundPaidCommand(Guid.NewGuid(), new string('x', 65))).IsValid.Should().BeFalse();

    [Fact]
    public async Task Marking_paid_records_when_who_and_the_reference_and_audits_amount_and_currency_only()
    {
        (Studio studio, Subscription sub) = SeedStudio();
        SubscriptionRefund owed = Refund(sub, 154m, RefundMethod.BankTransfer, RefundStatus.Pending, Now.UtcDateTime.AddDays(-3));
        MarkRefundPaidCommand command = new(owed.Id, "  TRF-2026-0042 ");

        await MarkPaid().Handle(command, default);

        SubscriptionRefund row = await _db.SubscriptionRefunds.AsNoTracking().SingleAsync(r => r.Id == owed.Id);
        row.Status.Should().Be(RefundStatus.Succeeded);
        row.PaidAt.Should().Be(Now.UtcDateTime);
        row.PaidByUserId.Should().Be(_adminId);
        row.TransferReference.Should().Be("TRF-2026-0042");
        command.AuditAction.Should().Be(AuditActions.SubscriptionRefundMarkedPaid);
        command.AuditStudioId.Should().Be(studio.Id);
        command.PaidAmount.Should().Be(154m);
        command.PaidCurrency.Should().Be("eur");
        Pena_e_Arte.Application.Common.AuditMetadataBuilder.Build(command).Should().NotContain("TRF-2026-0042");
    }

    [Fact]
    public async Task A_refund_already_marked_paid_cannot_be_marked_again()
    {
        (_, Subscription sub) = SeedStudio();
        SubscriptionRefund owed = Refund(sub, 154m, RefundMethod.BankTransfer, RefundStatus.Pending, Now.UtcDateTime.AddDays(-3));
        await MarkPaid().Handle(new MarkRefundPaidCommand(owed.Id, "TRF-1"), default);
        _db.ChangeTracker.Clear();

        Func<Task> again = () => MarkPaid().Handle(new MarkRefundPaidCommand(owed.Id, "TRF-2"), default);

        await again.Should().ThrowAsync<ConflictException>();
        (await _db.SubscriptionRefunds.AsNoTracking().SingleAsync(r => r.Id == owed.Id)).TransferReference.Should().Be("TRF-1");
    }

    [Fact]
    public async Task A_Stripe_refund_or_a_recorded_no_refund_cannot_be_marked_paid()
    {
        (_, Subscription sub) = SeedStudio();
        SubscriptionRefund stripe = Refund(sub, 50m, RefundMethod.Stripe, RefundStatus.Pending, Now.UtcDateTime);
        SubscriptionRefund none = Refund(sub, 0m, RefundMethod.BankTransfer, RefundStatus.Succeeded, Now.UtcDateTime);

        Func<Task> markStripe = () => MarkPaid().Handle(new MarkRefundPaidCommand(stripe.Id, "TRF-1"), default);
        Func<Task> markNone = () => MarkPaid().Handle(new MarkRefundPaidCommand(none.Id, "TRF-1"), default);
        Func<Task> markMissing = () => MarkPaid().Handle(new MarkRefundPaidCommand(Guid.NewGuid(), "TRF-1"), default);

        await markStripe.Should().ThrowAsync<BusinessRuleViolationException>();
        await markNone.Should().ThrowAsync<BusinessRuleViolationException>();
        await markMissing.Should().ThrowAsync<NotFoundException>();
    }

    // ---- dashboard figures ----

    [Fact]
    public async Task Owed_refunds_are_counted_apart_and_never_as_refunded_and_an_ALL_refund_is_not_added_to_euros()
    {
        (_, Subscription sub) = SeedStudio();
        DateTime utcNow = DateTime.UtcNow;
        Refund(sub, 154m, RefundMethod.BankTransfer, RefundStatus.Pending, utcNow.AddDays(-5));
        Refund(sub, 2000m, RefundMethod.BankTransfer, RefundStatus.Pending, utcNow.AddHours(-1), currency: "all");
        Refund(sub, 22m, RefundMethod.BankTransfer, RefundStatus.Succeeded, utcNow.AddMinutes(-5), paidAt: utcNow);
        Refund(sub, 1800m, RefundMethod.BankTransfer, RefundStatus.Succeeded, utcNow.AddMinutes(-5), currency: "all", paidAt: utcNow);
        _db.ChangeTracker.Clear();

        PlatformStatsResponse stats = await new GetPlatformStatsHandler(
                _db, Substitute.For<IExchangeRateProvider>(), new CapturingLogger<GetPlatformStatsHandler>())
            .Handle(new GetPlatformStatsQuery(), default);

        stats.RefundsOwedCount.Should().Be(2);
        stats.RefundsOwedOldestDays.Should().Be(5);
        stats.RefundsThisMonth.Should().Be(22m, "owed money isn't refunded yet, and lek aren't euros");
    }

    // ---- the owner's Billing ----

    [Fact]
    public async Task The_owner_sees_the_refund_owed_until_it_is_paid()
    {
        (Studio studio, Subscription sub) = SeedStudio();
        SubscriptionRefund owed = Refund(sub, 154m, RefundMethod.BankTransfer, RefundStatus.Pending, Now.UtcDateTime.AddDays(-1));
        ICurrentTenant tenant = Substitute.For<ICurrentTenant>();
        tenant.StudioId.Returns(studio.Id);
        IBillingProviderSettings billing = Substitute.For<IBillingProviderSettings>();
        billing.Provider.Returns(BillingProvider.Pok);
        GetSubscriptionHandler read = new(_db, tenant, billing, _clock);

        SubscriptionResponse before = await read.Handle(new GetSubscriptionQuery(), default);
        await MarkPaid().Handle(new MarkRefundPaidCommand(owed.Id, "TRF-1"), default);
        _db.ChangeTracker.Clear();
        SubscriptionResponse after = await read.Handle(new GetSubscriptionQuery(), default);

        before.RefundOwedAmount.Should().Be(154m);
        before.RefundOwedCurrency.Should().Be("EUR");
        after.RefundOwedAmount.Should().BeNull();
    }
}
