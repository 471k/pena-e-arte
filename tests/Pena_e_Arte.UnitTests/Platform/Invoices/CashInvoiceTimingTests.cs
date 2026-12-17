using FluentAssertions;
using FluentValidation;
using FluentValidation.Results;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Pena_e_Arte.Application.Billing.Commands;
using Pena_e_Arte.Application.Billing.Validators;
using Pena_e_Arte.Application.Platform.Invoices;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Platform.Invoices;

// RUN18 add-on (CASH-INVOICE-TIMING): a cash payment gets a cash invoice fiscalised at the moment of payment, a bank
// transfer an e-invoice within 72 hours of receipt. The manual activation records which it was. Fake ids only.
public class CashInvoiceTimingTests
{
    // 10:00 Tirana (CET, UTC+1) on Thu 17 Dec 2026.
    private static readonly DateTime T0 = new(2026, 12, 17, 9, 0, 0, DateTimeKind.Utc);

    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly IPersonalNumberProtector _protector = BillingDetailsTestData.Protector();

    // ---- the deadline ----

    [Fact]
    public void Cash_is_due_at_the_moment_of_payment_and_everything_else_within_72_hours()
    {
        InvoiceDeadlines.DueByOf(T0, ManualPaymentMethod.Cash).Should().Be(T0);
        InvoiceDeadlines.DueByOf(T0, ManualPaymentMethod.BankTransfer).Should().Be(T0.AddHours(72));
        InvoiceDeadlines.DueByOf(T0, null).Should().Be(T0.AddHours(72), "not recorded keeps the deadline it had");
    }

    [Fact]
    public void A_cash_item_without_an_NIVF_is_overdue_right_after_the_payment_and_issued_once_it_has_one()
    {
        DateTime cashDue = InvoiceDeadlines.DueByOf(T0, ManualPaymentMethod.Cash);

        InvoiceDeadlines.StatusOf(cashDue, null, isTestStudio: false, now: T0).Should().Be(InvoiceItemStatus.Due);
        InvoiceDeadlines.StatusOf(cashDue, null, isTestStudio: false, now: T0.AddSeconds(1)).Should().Be(InvoiceItemStatus.Overdue);
        InvoiceDeadlines.StatusOf(cashDue, new FiscalInvoiceRecord { Nivf = "0a1b2c3d-1111", CreatedAt = T0 }, false, T0.AddDays(1))
            .Should().Be(InvoiceItemStatus.Issued);
        InvoiceDeadlines.StatusOf(cashDue, null, isTestStudio: true, now: T0.AddDays(1)).Should().Be(InvoiceItemStatus.NotNeeded);

        DateTime transferDue = InvoiceDeadlines.DueByOf(T0, ManualPaymentMethod.BankTransfer);
        InvoiceDeadlines.StatusOf(transferDue, null, false, T0.AddHours(71)).Should().Be(InvoiceItemStatus.Due);
        InvoiceDeadlines.StatusOf(transferDue, null, false, T0.AddHours(73)).Should().Be(InvoiceItemStatus.Overdue);
    }

    // ---- the list ----

    private Guid SeedManualActivation(ManualPaymentMethod? method)
    {
        Studio studio = new() { Name = "Ink Studio", Slug = $"ink-{Guid.NewGuid():N}" };
        _db.Studios.Add(studio);
        _db.StudioBillingDetails.Add(BillingDetailsTestData.Complete(studio.Id));
        SubscriptionRevenueEvent row = new()
        {
            SubscriptionId = Guid.NewGuid(),
            StudioId = studio.Id,
            OccurredAt = T0,
            Type = RevenueEventType.New,
            MrrBefore = 0m,
            MrrAfter = 29m,
            Currency = "eur",
            Source = nameof(ActivateSubscriptionManuallyHandler),
            PaymentMethod = method,
        };
        _db.SubscriptionRevenueEvents.Add(row);
        _db.SaveChanges();
        _db.ChangeTracker.Clear();
        return row.Id;
    }

    private async Task<InvoicesToIssueResponse> ListAsync(DateTime now)
    {
        InvoicesToIssueResponse result = await new GetInvoicesToIssueHandler(
                _db, _protector, new FixedTimeProvider(now), NullLogger<GetInvoicesToIssueHandler>.Instance)
            .Handle(new GetInvoicesToIssueQuery(null, null), default);
        _db.ChangeTracker.Clear();
        return result;
    }

    [Fact]
    public async Task The_list_shows_how_each_manual_activation_was_paid_with_its_own_deadline()
    {
        Guid cash = SeedManualActivation(ManualPaymentMethod.Cash);
        Guid transfer = SeedManualActivation(ManualPaymentMethod.BankTransfer);
        Guid unknown = SeedManualActivation(null);

        InvoicesToIssueResponse list = await ListAsync(T0.AddMinutes(5));

        InvoiceToIssueResponse cashRow = list.Items.Single(i => i.SourceId == cash);
        cashRow.PaymentMethod.Should().Be("Cash");
        cashRow.DueBy.Should().Be(T0);
        cashRow.Status.Should().Be("Overdue", "a cash invoice is due at the moment of payment (D4)");

        InvoiceToIssueResponse transferRow = list.Items.Single(i => i.SourceId == transfer);
        transferRow.PaymentMethod.Should().Be("BankTransfer");
        transferRow.DueBy.Should().Be(T0.AddHours(72));
        transferRow.Status.Should().Be("Due");

        InvoiceToIssueResponse unknownRow = list.Items.Single(i => i.SourceId == unknown);
        unknownRow.PaymentMethod.Should().BeNull();
        unknownRow.DueBy.Should().Be(T0.AddHours(72));
        unknownRow.Status.Should().Be("Due");

        list.Counts.Overdue.Should().Be(1);
        list.Counts.Due.Should().Be(2);
    }

    // ---- the activation ----

    private static readonly DateTimeOffset Now = new(2031, 3, 5, 10, 0, 0, TimeSpan.Zero);
    private readonly Guid _studioId = Guid.NewGuid();

    private async Task<Guid> SeedStudioAndPlan(decimal monthlyPrice)
    {
        Plan plan = new() { Name = "Pro" };
        plan.Prices.Add(new PlanPrice { Interval = BillingInterval.Monthly, Price = monthlyPrice });
        _db.Plans.Add(plan);
        _db.Studios.Add(new Studio { Id = _studioId, Name = "Studio", Slug = "studio", OwnerEmail = "owner@test.com" });
        _db.StudioBillingDetails.Add(BillingDetailsTestData.Complete(_studioId));
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
        return plan.Id;
    }

    private Task<SubscriptionResponse> ActivateAsync(Guid planId, string? method) =>
        new ActivateSubscriptionManuallyHandler(
                _db, _protector, new FixedTimeProvider(Now), NullLogger<ActivateSubscriptionManuallyHandler>.Instance)
            .Handle(new ActivateSubscriptionManuallyCommand(_studioId, planId, null, null, method), default);

    [Theory]
    [InlineData("Cash", ManualPaymentMethod.Cash)]
    [InlineData("BankTransfer", ManualPaymentMethod.BankTransfer)]
    [InlineData("banktransfer", ManualPaymentMethod.BankTransfer)]
    public async Task A_paid_activation_keeps_how_the_studio_paid_on_its_ledger_row(string sent, ManualPaymentMethod stored)
    {
        Guid planId = await SeedStudioAndPlan(49m);

        await ActivateAsync(planId, sent);

        SubscriptionRevenueEvent row = await _db.SubscriptionRevenueEvents.AsNoTracking().SingleAsync();
        row.PaymentMethod.Should().Be(stored);
        row.Source.Should().Be(nameof(ActivateSubscriptionManuallyHandler));
    }

    [Fact]
    public async Task A_paid_activation_without_the_method_is_refused_and_changes_nothing()
    {
        Guid planId = await SeedStudioAndPlan(49m);

        Func<Task> act = () => ActivateAsync(planId, null);

        (await act.Should().ThrowAsync<ValidationException>())
            .Which.Errors.Should().ContainSingle(e => e.PropertyName == "PaymentMethod"
                && e.ErrorMessage == "Choose how the studio paid: cash or bank transfer.");
        (await _db.Subscriptions.AnyAsync()).Should().BeFalse();
        (await _db.SubscriptionRevenueEvents.AnyAsync()).Should().BeFalse();
    }

    [Fact]
    public async Task A_free_plan_needs_no_method_and_records_none()
    {
        Guid planId = await SeedStudioAndPlan(0m);

        await ActivateAsync(planId, "Cash");

        (await _db.Subscriptions.AsNoTracking().SingleAsync()).Status.Should().Be(SubscriptionStatus.Active);
        (await _db.SubscriptionRevenueEvents.AsNoTracking().Select(e => e.PaymentMethod).ToListAsync())
            .Should().OnlyContain(m => m == null, "a free plan has no payment to invoice");
    }

    // ---- the validator ----

    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("Cash", true)]
    [InlineData("BankTransfer", true)]
    [InlineData("card", false)]
    [InlineData("1", false)]
    [InlineData("Bank transfer", false)]
    public void The_validator_accepts_only_the_two_methods_or_none(string? method, bool valid)
    {
        ValidationResult result = new ActivateSubscriptionManuallyValidator()
            .Validate(new ActivateSubscriptionManuallyCommand(Guid.NewGuid(), Guid.NewGuid(), null, null, method));

        result.IsValid.Should().Be(valid);
        if (!valid)
            result.Errors.Should().ContainSingle(e => e.PropertyName == "PaymentMethod");
    }
}
