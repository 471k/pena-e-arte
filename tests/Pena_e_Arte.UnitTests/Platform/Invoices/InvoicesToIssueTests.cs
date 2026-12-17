using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Pena_e_Arte.Application.Billing.Commands;
using Pena_e_Arte.Application.Common;
using Pena_e_Arte.Application.Platform.Commands;
using Pena_e_Arte.Application.Platform.Invoices;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Platform.Invoices;

// RUN17 (D3-D6): the admin's "Invoices to issue". Every charge, paid refund and paid cash activation needs a fiscal
// invoice within 72 hours; the admin issues it on SelfCare and records the NIVF here. Fake ids only.
public class InvoicesToIssueTests
{
    // 10:00 Tirana (CET, UTC+1) on Thu 17 Dec 2026.
    private static readonly DateTime T0 = new(2026, 12, 17, 9, 0, 0, DateTimeKind.Utc);
    private const string Nivf = "0a1b2c3d-1111-2222-3333-444455556666";

    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly IPersonalNumberProtector _protector = BillingDetailsTestData.Protector();
    private readonly ICurrentUser _admin = Substitute.For<ICurrentUser>();
    private readonly Guid _adminId = Guid.NewGuid();
    private readonly Guid _planId = Guid.NewGuid();

    public InvoicesToIssueTests()
    {
        _admin.UserId.Returns(_adminId);
        _db.Plans.Add(new Plan { Id = _planId, Name = "Solo" });
        _db.SaveChanges();
    }

    // ---- seeding ----

    private Guid SeedStudio(string name = "Ink Studio", Guid? id = null, bool personalNumber = false, bool details = true)
    {
        Studio studio = new() { Id = id ?? Guid.NewGuid(), Name = name, Slug = name.ToLowerInvariant().Replace(' ', '-') };
        _db.Studios.Add(studio);
        if (details)
        {
            StudioBillingDetails row = BillingDetailsTestData.Complete(studio.Id);
            if (personalNumber)
            {
                row.BillingName = "Test Owner";
                row.Nipt = null;
                row.EncryptedPersonalNumber = _protector.Protect(BillingDetailsTestData.FakePersonalNumber);
                row.PersonalNumberLast3 = "99Z";
            }

            _db.StudioBillingDetails.Add(row);
        }

        _db.SaveChanges();
        _db.ChangeTracker.Clear();
        return studio.Id;
    }

    private Guid SeedCharge(Guid studioId, DateTime paidAt, decimal amount = 2000m, string currency = "all")
    {
        Subscription subscription = new() { StudioId = studioId, PlanId = _planId, BillingInterval = BillingInterval.Monthly };
        _db.Subscriptions.Add(subscription);
        SubscriptionInvoicePayment charge = new()
        {
            SubscriptionId = subscription.Id,
            StudioId = studioId,
            PokChargeId = $"chg-{Guid.NewGuid():N}",
            AmountPaid = amount,
            Currency = currency,
            PaidAt = paidAt,
            PeriodStart = paidAt,
        };
        _db.SubscriptionInvoicePayments.Add(charge);
        _db.SaveChanges();
        _db.ChangeTracker.Clear();
        return charge.Id;
    }

    private Guid SeedRefund(Guid studioId, Guid chargeId, DateTime paidAt, decimal amount = 500m,
        RefundStatus status = RefundStatus.Succeeded)
    {
        SubscriptionInvoicePayment charge = _db.SubscriptionInvoicePayments.AsNoTracking().Single(p => p.Id == chargeId);
        SubscriptionRefund refund = new()
        {
            SubscriptionId = charge.SubscriptionId,
            StudioId = studioId,
            SubscriptionInvoicePaymentId = chargeId,
            Method = RefundMethod.BankTransfer,
            Amount = amount,
            Currency = charge.Currency,
            Status = status,
            PaidAt = status == RefundStatus.Succeeded ? paidAt : null,
        };
        _db.SubscriptionRefunds.Add(refund);
        _db.SaveChanges();
        _db.ChangeTracker.Clear();
        return refund.Id;
    }

    private void SeedRate(DateOnly day, decimal rate)
    {
        _db.ExchangeRates.Add(ExchangeRate.Create("EUR", "ALL", day, rate, "BoA-Fix", T0, T0));
        _db.SaveChanges();
        _db.ChangeTracker.Clear();
    }

    // ---- calls ----

    private async Task<InvoicesToIssueResponse> ListAsync(DateTime now, string? status = null, string? month = null)
    {
        InvoicesToIssueResponse result = await new GetInvoicesToIssueHandler(
                _db, _protector, new FixedTimeProvider(now), NullLogger<GetInvoicesToIssueHandler>.Instance)
            .Handle(new GetInvoicesToIssueQuery(status, month), default);
        _db.ChangeTracker.Clear();
        return result;
    }

    private async Task RecordAsync(DateTime now, string kind, Guid sourceId, string nivf = Nivf, DateOnly? issuedOn = null)
    {
        await new RecordFiscalInvoiceHandler(_db, _admin, new FixedTimeProvider(now), NullLogger<RecordFiscalInvoiceHandler>.Instance)
            .Handle(new RecordFiscalInvoiceCommand(kind, sourceId, nivf, issuedOn ?? InvoiceDeadlines.TiraneDate(now)), default);
        _db.ChangeTracker.Clear();
    }

    private async Task SetNeededAsync(DateTime now, string kind, Guid sourceId, bool needed, string? reason = null)
    {
        await new SetFiscalInvoiceNeededHandler(_db, _admin, new FixedTimeProvider(now), NullLogger<SetFiscalInvoiceNeededHandler>.Instance)
            .Handle(new SetFiscalInvoiceNeededCommand(kind, sourceId, needed, reason), default);
        _db.ChangeTracker.Clear();
    }

    // ---- status over time ----

    [Fact]
    public async Task A_charge_is_due_for_72_hours_then_overdue_and_issued_once_its_NIVF_is_recorded()
    {
        Guid studio = SeedStudio();
        Guid charge = SeedCharge(studio, T0);

        InvoiceToIssueResponse due = (await ListAsync(T0.AddHours(71))).Items.Should().ContainSingle().Subject;
        due.Kind.Should().Be("Charge");
        due.SourceId.Should().Be(charge);
        due.Status.Should().Be("Due");
        due.ReceivedAt.Should().Be(T0);
        due.DueBy.Should().Be(T0.AddHours(72));
        due.StudioName.Should().Be("Ink Studio");
        due.PlanName.Should().Be("Solo");
        due.Interval.Should().Be("Monthly");
        due.PeriodStart.Should().Be(T0);
        due.PeriodEnd.Should().Be(T0.AddMonths(1));
        due.Amount.Should().Be(2000m);
        due.Currency.Should().Be("ALL");
        due.AmountLek.Should().Be(2000m);
        due.Rate.Should().BeNull("a lek charge needs no rate");
        due.Buyer.Should().BeEquivalentTo(new
        {
            IsComplete = true,
            FromIssuedRecord = false,
            Name = "Test Studio Sh.p.k.",
            Address = "Rruga Test 1, Tirana, AL",
            IdKind = "Nipt",
            Nipt = BillingDetailsTestData.FakeNipt,
            PersonalNumber = (string?)null,
        });

        (await ListAsync(T0.AddHours(72))).Items.Single().Status.Should().Be("Due", "72 hours is still in time");
        (await ListAsync(T0.AddHours(72).AddSeconds(1))).Items.Single().Status.Should().Be("Overdue");

        await RecordAsync(T0.AddHours(73), "Charge", charge);

        InvoicesToIssueResponse after = await ListAsync(T0.AddHours(74));
        InvoiceToIssueResponse issued = after.Items.Single();
        issued.Status.Should().Be("Issued");
        issued.Nivf.Should().Be(Nivf);
        issued.IssuedOn.Should().Be(new DateOnly(2026, 12, 20));
        issued.Buyer.FromIssuedRecord.Should().BeTrue();
        issued.Buyer.Nipt.Should().Be(BillingDetailsTestData.FakeNipt);
        after.Counts.Should().Be(new InvoiceCountsResponse(0, 0, 1, 0));
        (await ListAsync(T0.AddHours(74), status: "Open")).Items.Should().BeEmpty("an issued item leaves the open list");

        FiscalInvoiceRecord record = _db.FiscalInvoiceRecords.Single();
        record.RecordedByUserId.Should().Be(_adminId);
        record.SourceKind.Should().Be(FiscalInvoiceSourceKind.Charge);
    }

    [Fact]
    public async Task An_issued_row_keeps_the_buyer_it_was_invoiced_to_when_the_studio_later_changes_its_details()
    {
        Guid studio = SeedStudio();
        Guid charge = SeedCharge(studio, T0);
        await RecordAsync(T0.AddHours(1), "Charge", charge);

        StudioBillingDetails details = _db.StudioBillingDetails.IgnoreQueryFilters().Single();
        details.BillingName = "Renamed Studio";
        _db.SaveChanges();
        _db.ChangeTracker.Clear();

        (await ListAsync(T0.AddHours(2))).Items.Single().Buyer.Name.Should().Be("Test Studio Sh.p.k.");
    }

    [Fact]
    public async Task Recording_a_second_NIVF_is_refused_and_editing_changes_it_and_keeps_the_old_one_for_the_audit()
    {
        Guid studio = SeedStudio();
        Guid charge = SeedCharge(studio, T0);
        await RecordAsync(T0.AddHours(1), "Charge", charge);

        Func<Task> again = () => RecordAsync(T0.AddHours(2), "Charge", charge, "ffffffff-0000-0000-0000-000000000000");
        await again.Should().ThrowAsync<ConflictException>().WithMessage("*Edit it instead*");

        EditFiscalInvoiceCommand edit = new("Charge", charge, " ffffffff-0000-0000-0000-000000000000 ", new DateOnly(2026, 12, 18));
        await new EditFiscalInvoiceHandler(_db, _admin, new FixedTimeProvider(T0.AddDays(2)), NullLogger<EditFiscalInvoiceHandler>.Instance)
            .Handle(edit, default);
        _db.ChangeTracker.Clear();

        FiscalInvoiceRecord record = _db.FiscalInvoiceRecords.Single();
        record.Nivf.Should().Be("ffffffff-0000-0000-0000-000000000000");
        record.IssuedOn.Should().Be(new DateOnly(2026, 12, 18));
        edit.AuditedStudioId.Should().Be(studio);

        using JsonDocument audit = JsonDocument.Parse(AuditMetadataBuilder.Build(edit));
        audit.RootElement.GetProperty("oldNivf").GetString().Should().Be(Nivf);
        audit.RootElement.GetProperty("newNivf").GetString().Should().Be("ffffffff-0000-0000-0000-000000000000");
        audit.RootElement.GetProperty("oldIssuedOn").GetString().Should().Be("2026-12-17");
        audit.RootElement.GetProperty("newIssuedOn").GetString().Should().Be("2026-12-18");
    }

    [Fact]
    public async Task Editing_an_item_without_an_NIVF_is_refused()
    {
        Guid charge = SeedCharge(SeedStudio(), T0);

        Func<Task> act = () => new EditFiscalInvoiceHandler(_db, _admin, new FixedTimeProvider(T0), NullLogger<EditFiscalInvoiceHandler>.Instance)
            .Handle(new EditFiscalInvoiceCommand("Charge", charge, Nivf, new DateOnly(2026, 12, 17)), default);

        await act.Should().ThrowAsync<ConflictException>().WithMessage("*Record it first*");
    }

    [Fact]
    public async Task An_issue_date_before_the_payment_or_an_unknown_item_is_refused()
    {
        Guid charge = SeedCharge(SeedStudio(), T0);

        Func<Task> early = () => RecordAsync(T0.AddHours(1), "Charge", charge, issuedOn: new DateOnly(2026, 12, 16));
        await early.Should().ThrowAsync<BusinessRuleViolationException>().WithMessage(FiscalInvoiceRules.BeforeReceiptMessage);

        Func<Task> unknown = () => RecordAsync(T0, "Charge", Guid.NewGuid());
        await unknown.Should().ThrowAsync<NotFoundException>();

        Func<Task> wrongKind = () => RecordAsync(T0, "Refund", charge);
        await wrongKind.Should().ThrowAsync<NotFoundException>("the id must belong to the kind named");
        _db.FiscalInvoiceRecords.Should().BeEmpty();
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("abc", false)]
    [InlineData("0a1b2c3d 1111", false)]
    [InlineData("0a1b2c3d;--", false)]
    [InlineData("0a1b2c3d", true)]
    [InlineData(Nivf, true)]
    public void The_NIVF_must_be_8_to_64_letters_digits_or_hyphens(string nivf, bool valid)
    {
        RecordFiscalInvoiceValidator validator = new(new FixedTimeProvider(T0));

        bool ok = validator.Validate(new RecordFiscalInvoiceCommand("Charge", Guid.NewGuid(), nivf, new DateOnly(2026, 12, 17))).IsValid;

        ok.Should().Be(valid);
    }

    [Fact]
    public void An_issue_date_in_the_future_in_Tirana_or_an_unknown_kind_is_refused()
    {
        // 23:30 UTC on 17 Dec is already 18 Dec in Tirana.
        RecordFiscalInvoiceValidator validator = new(new FixedTimeProvider(new DateTime(2026, 12, 17, 23, 30, 0, DateTimeKind.Utc)));

        validator.Validate(new RecordFiscalInvoiceCommand("Charge", Guid.NewGuid(), Nivf, new DateOnly(2026, 12, 18))).IsValid.Should().BeTrue();
        validator.Validate(new RecordFiscalInvoiceCommand("Charge", Guid.NewGuid(), Nivf, new DateOnly(2026, 12, 19)))
            .Errors.Should().ContainSingle(e => e.ErrorMessage == FiscalInvoiceRules.FutureDateMessage);
        validator.Validate(new RecordFiscalInvoiceCommand("Deposit", Guid.NewGuid(), Nivf, new DateOnly(2026, 12, 17))).IsValid.Should().BeFalse();
        validator.Validate(new RecordFiscalInvoiceCommand("1", Guid.NewGuid(), Nivf, new DateOnly(2026, 12, 17))).IsValid.Should().BeFalse();
    }

    // ---- refunds, cash, euro ----

    [Fact]
    public async Task A_paid_refund_is_a_corrective_item_that_names_its_charge_and_the_charges_NIVF()
    {
        Guid studio = SeedStudio();
        Guid charge = SeedCharge(studio, T0);
        await RecordAsync(T0.AddHours(1), "Charge", charge);
        Guid refund = SeedRefund(studio, charge, T0.AddDays(3));
        SeedRefund(studio, charge, T0.AddDays(3), status: RefundStatus.Pending); // not paid yet: no item

        InvoiceToIssueResponse corrective = (await ListAsync(T0.AddDays(3).AddHours(1), status: "Open")).Items.Should().ContainSingle().Subject;

        corrective.Kind.Should().Be("Refund");
        corrective.SourceId.Should().Be(refund);
        corrective.CorrectsSourceId.Should().Be(charge);
        corrective.CorrectsNivf.Should().Be(Nivf);
        corrective.Amount.Should().Be(500m);
        corrective.PlanName.Should().Be("Solo", "the refund names its subscription's plan");
        corrective.DueBy.Should().Be(T0.AddDays(3).AddHours(72));
    }

    [Fact]
    public async Task A_paid_cash_activation_is_an_item_in_euro_with_the_lek_amount_and_the_rate_of_its_day()
    {
        Guid studio = SeedStudio();
        _db.SubscriptionRevenueEvents.Add(new SubscriptionRevenueEvent
        {
            SubscriptionId = Guid.NewGuid(),
            StudioId = studio,
            OccurredAt = T0,
            Type = RevenueEventType.New,
            PlanId = _planId,
            Interval = BillingInterval.Monthly,
            MrrBefore = 0m,
            MrrAfter = 29m,
            Currency = "eur",
            Source = nameof(ActivateSubscriptionManuallyHandler),
        });
        // A free activation and another source's ledger rows are not items.
        _db.SubscriptionRevenueEvents.Add(new SubscriptionRevenueEvent
        {
            SubscriptionId = Guid.NewGuid(),
            StudioId = studio,
            OccurredAt = T0,
            MrrAfter = 0m,
            Source = nameof(ActivateSubscriptionManuallyHandler),
        });
        _db.SubscriptionRevenueEvents.Add(new SubscriptionRevenueEvent
        {
            SubscriptionId = Guid.NewGuid(),
            StudioId = studio,
            OccurredAt = T0,
            MrrAfter = 29m,
            Source = "PokSubscriptionEventProcessor",
        });
        _db.SaveChanges();
        SeedRate(new DateOnly(2026, 12, 16), 97.50m);
        SeedRate(new DateOnly(2026, 12, 17), 98.12m);
        SeedRate(new DateOnly(2026, 12, 18), 99.00m);

        InvoiceToIssueResponse cash = (await ListAsync(T0.AddHours(1))).Items.Should().ContainSingle().Subject;

        cash.Kind.Should().Be("ManualActivation");
        cash.Amount.Should().Be(29m);
        cash.Currency.Should().Be("EUR");
        cash.Rate.Should().Be(98.12m, "the Bank of Albania rate of the day received, in Tirana");
        cash.RateDate.Should().Be(new DateOnly(2026, 12, 17));
        cash.AmountLek.Should().Be(2845.48m);
        cash.PlanName.Should().Be("Solo");
    }

    [Fact]
    public async Task A_euro_charge_on_a_day_without_a_rate_uses_the_last_rate_before_it()
    {
        Guid studio = SeedStudio();
        DateTime sunday = new(2026, 12, 20, 11, 0, 0, DateTimeKind.Utc);
        SeedCharge(studio, sunday, amount: 20m, currency: "eur");
        SeedRate(new DateOnly(2026, 12, 18), 98.40m); // Friday

        InvoiceToIssueResponse row = (await ListAsync(sunday.AddHours(1))).Items.Single();

        row.RateDate.Should().Be(new DateOnly(2026, 12, 18));
        row.AmountLek.Should().Be(1968.00m);
    }

    [Fact]
    public async Task A_euro_charge_with_no_stored_rate_shows_no_lek_amount_rather_than_a_guess()
    {
        SeedCharge(SeedStudio(), T0, amount: 20m, currency: "eur");

        InvoiceToIssueResponse row = (await ListAsync(T0)).Items.Single();

        row.AmountLek.Should().BeNull();
        row.Rate.Should().BeNull();
    }

    // ---- test studios ----

    [Fact]
    public async Task Test_studios_items_are_not_needed_by_default_and_the_admin_can_switch_one_to_due_and_back()
    {
        Guid phi = SeedStudio("Test One", PlatformTestStudios.PhisTestStudioId);
        Guid meta = SeedStudio("Meta Review", PlatformTestStudios.MetaReviewerStudioId);
        Guid charge = SeedCharge(phi, T0);
        SeedCharge(meta, T0);

        InvoicesToIssueResponse all = await ListAsync(T0.AddHours(1));
        all.Items.Should().HaveCount(2).And.OnlyContain(i => i.Status == "NotNeeded" && i.IsTestStudio && i.NotNeededReason == "Test studio");
        (await ListAsync(T0.AddHours(1), status: "Open")).Items.Should().BeEmpty();

        await SetNeededAsync(T0.AddHours(2), "Charge", charge, needed: true);
        InvoiceToIssueResponse switched = (await ListAsync(T0.AddHours(3), status: "Open")).Items.Should().ContainSingle().Subject;
        switched.SourceId.Should().Be(charge);
        switched.Status.Should().Be("Due");

        await SetNeededAsync(T0.AddHours(4), "Charge", charge, needed: false, reason: "  Phi's own payment  ");
        InvoiceToIssueResponse back = (await ListAsync(T0.AddHours(5))).Items.Single(i => i.SourceId == charge);
        back.Status.Should().Be("NotNeeded");
        back.NotNeededReason.Should().Be("Phi's own payment");
    }

    [Fact]
    public async Task An_issued_item_cannot_be_marked_not_needed()
    {
        Guid charge = SeedCharge(SeedStudio(), T0);
        await RecordAsync(T0.AddHours(1), "Charge", charge);

        Func<Task> act = () => SetNeededAsync(T0.AddHours(2), "Charge", charge, needed: false);

        await act.Should().ThrowAsync<ConflictException>();
    }

    // ---- the buyer ----

    [Fact]
    public async Task The_full_personal_number_is_returned_only_on_an_open_row_and_the_issued_row_keeps_its_last_three()
    {
        Guid studio = SeedStudio("Solo Artist", personalNumber: true);
        Guid charge = SeedCharge(studio, T0);

        InvoiceBuyerResponse open = (await ListAsync(T0.AddHours(1))).Items.Single().Buyer;
        open.IdKind.Should().Be("PersonalNumber");
        open.PersonalNumber.Should().Be(BillingDetailsTestData.FakePersonalNumber);
        open.Nipt.Should().BeNull();

        await RecordAsync(T0.AddHours(2), "Charge", charge);

        InvoiceBuyerResponse issued = (await ListAsync(T0.AddHours(3))).Items.Single().Buyer;
        issued.IdKind.Should().Be("PersonalNumber");
        issued.PersonalNumber.Should().BeNull("an issued row needs it no more");
        issued.PersonalNumberLast3.Should().Be("99Z");
        _db.FiscalInvoiceRecords.Single().BuyerPersonalNumberLast3.Should().Be("99Z");
    }

    [Fact]
    public async Task A_studio_without_details_shows_an_incomplete_buyer()
    {
        SeedCharge(SeedStudio(details: false), T0);

        InvoiceBuyerResponse buyer = (await ListAsync(T0)).Items.Single().Buyer;

        buyer.IsComplete.Should().BeFalse();
        buyer.IdKind.Should().Be("None");
    }

    // ---- filters ----

    [Fact]
    public async Task The_month_is_a_Tirana_month_and_the_status_filter_keeps_the_counts_of_the_period()
    {
        Guid studio = SeedStudio();
        // 23:30 UTC on 30 Nov is 00:30 on 1 Dec in Tirana: a December item.
        Guid december = SeedCharge(studio, new DateTime(2026, 11, 30, 23, 30, 0, DateTimeKind.Utc));
        SeedCharge(studio, new DateTime(2026, 11, 30, 22, 30, 0, DateTimeKind.Utc)); // 23:30 on 30 Nov in Tirana
        Guid issued = SeedCharge(studio, new DateTime(2026, 12, 5, 9, 0, 0, DateTimeKind.Utc));
        await RecordAsync(new DateTime(2026, 12, 5, 10, 0, 0, DateTimeKind.Utc), "Charge", issued);

        InvoicesToIssueResponse dec = await ListAsync(T0, month: "2026-12");
        dec.Items.Select(i => i.SourceId).Should().BeEquivalentTo([december, issued]);
        dec.Counts.Should().Be(new InvoiceCountsResponse(0, 1, 1, 0));

        InvoicesToIssueResponse issuedOnly = await ListAsync(T0, status: "Issued", month: "2026-12");
        issuedOnly.Items.Should().ContainSingle(i => i.SourceId == issued);
        issuedOnly.Counts.Should().Be(new InvoiceCountsResponse(0, 1, 1, 0));
    }

    [Theory]
    [InlineData("Open", null, true)]
    [InlineData("Issued", "2026-12", true)]
    [InlineData("open", null, false)]
    [InlineData("Paid", null, false)]
    [InlineData(null, "2026-13", false)]
    [InlineData(null, "12-2026", false)]
    public void The_list_accepts_only_known_statuses_and_months(string? status, string? month, bool valid)
    {
        new GetInvoicesToIssueValidator().Validate(new GetInvoicesToIssueQuery(status, month)).IsValid.Should().Be(valid);
    }

    [Fact]
    public async Task The_badge_counts_open_items_and_overdue_ones()
    {
        Guid studio = SeedStudio();
        SeedCharge(studio, T0.AddDays(-4));
        SeedCharge(studio, T0.AddHours(-1));
        SeedCharge(SeedStudio("Test", PlatformTestStudios.PhisTestStudioId), T0.AddDays(-4));

        InvoicesToIssueCountResponse count = await new GetInvoicesToIssueCountHandler(_db, new FixedTimeProvider(T0))
            .Handle(new GetInvoicesToIssueCountQuery(), default);

        count.Should().Be(new InvoicesToIssueCountResponse(2, 1));
    }

    // ---- logs ----

    [Fact]
    public async Task Recording_logs_ids_only()
    {
        Guid studio = SeedStudio("Solo Artist", personalNumber: true);
        Guid charge = SeedCharge(studio, T0);
        ListLogger<RecordFiscalInvoiceHandler> logger = new();

        await new RecordFiscalInvoiceHandler(_db, _admin, new FixedTimeProvider(T0), logger)
            .Handle(new RecordFiscalInvoiceCommand("Charge", charge, Nivf, new DateOnly(2026, 12, 17)), default);

        string logged = string.Join("\n", logger.Entries.Select(e => e.Message));
        logged.Should().Contain(studio.ToString());
        logged.Should().NotContain("Test Owner").And.NotContain(BillingDetailsTestData.FakePersonalNumber).And.NotContain("Rruga");
    }
}
