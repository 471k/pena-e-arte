using FluentAssertions;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Pena_e_Arte.Application.Billing.Commands;
using Pena_e_Arte.Application.Billing.PokSubscriptions;
using Pena_e_Arte.Application.Billing.Queries;
using Pena_e_Arte.Application.Platform.Commands;
using Pena_e_Arte.Application.Platform.Queries;
using Pena_e_Arte.Application.Studios.Commands;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Xunit;
using Pena_e_Arte.UnitTests.Helpers;
using static Pena_e_Arte.UnitTests.Billing.PokSubscriptions.PokCheckoutTestData;

namespace Pena_e_Arte.UnitTests.Billing.PokSubscriptions;

// W1 S4a: cancelling a POK card plan. POK first, then the row follows POK through PokSubscriptionSync; a POK failure
// changes nothing here; POK's later events are no-ops. Owner monthly = at the period end, admin = now, suspension = now.
public class PokCancelTests
{
    private readonly PokLifecycleTestBed _bed = new();
    private readonly ICurrentUser _user = Substitute.For<ICurrentUser>();

    private CancelMySubscriptionHandler OwnerCancel() => new(
        _bed.Db, _user, Substitute.For<ISender>(), _bed.Cancellation(), _bed.Clock, FirstMonthRefundTestData.Off, NullLogger<CancelMySubscriptionHandler>.Instance);

    private KeepMySubscriptionHandler Keep() => new(_bed.Db, NullLogger<KeepMySubscriptionHandler>.Instance);

    private CancelSubscriptionHandler AdminCancel() => new(
        _bed.Db, _user, _bed.Clock, _bed.Cancellation(), NullLogger<CancelSubscriptionHandler>.Instance);

    private GetAdminCancellationQuoteHandler AdminQuote() => new(_bed.Db, _bed.Clock);

    private SuspendStudioHandler Suspend() => new(
        _bed.Db, _bed.Access, _bed.Cancellation(), _bed.Jobs, NullLogger<SuspendStudioHandler>.Instance);

    private async Task<CancellationQuoteResponse> OwnerQuote()
    {
        ICurrentTenant tenant = Substitute.For<ICurrentTenant>();
        tenant.StudioId.Returns(_bed.Studio.Id);
        CancellationQuoteResponse quote = await new GetCancellationQuoteHandler(_bed.Db, tenant, _bed.Pok, _bed.Clock, FirstMonthRefundTestData.Off, _bed.Settings)
            .Handle(new GetCancellationQuoteQuery(), default);
        _bed.Db.ChangeTracker.Clear();
        return quote;
    }

    private static CancelMySubscriptionRequest Confirm(CancellationQuoteResponse q) =>
        new(q.BillingInterval, q.RefundAmount, q.MonthsUsed, q.AmountPaid, q.InvoiceId);

    private void PokCancels(bool atPeriodEnd, PokSubscriptionInfo answer) =>
        _bed.Pok.CancelSubscriptionAsync(Merchant, PokLifecycleTestBed.PokId, atPeriodEnd, Arg.Any<CancellationToken>())
            .Returns(answer);

    private async Task<Subscription> Row()
    {
        _bed.Db.ChangeTracker.Clear();
        return await _bed.Db.Subscriptions.AsNoTracking().SingleAsync();
    }

    private Task EmailsSent(int count) => _bed.Notifications.Received(count).SendEmailAsync(
        PokLifecycleTestBed.OwnerEmail, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());

    private int ChurnRows() => _bed.Db.SubscriptionRevenueEvents.Count(e => e.Type == RevenueEventType.Churn);

    // ---- Owner, monthly ----

    [Fact]
    public async Task Owner_monthly_cancel_asks_POK_to_end_at_the_period_end_then_flags_the_row_and_emails_once()
    {
        _bed.SeedBilled();
        PokCancels(atPeriodEnd: true, PokLifecycleTestBed.Info("active", cancelAtPeriodEnd: true));
        CancellationQuoteResponse quote = await OwnerQuote();
        CancelMySubscriptionCommand command = new(_bed.Studio.Id, Confirm(quote));

        await OwnerCancel().Handle(command, default);

        quote.Should().BeEquivalentTo(new { BillingInterval = "Monthly", RefundAmount = 0m, MonthsUsed = (int?)null });
        await _bed.Pok.Received(1).CancelSubscriptionAsync(Merchant, PokLifecycleTestBed.PokId, true, Arg.Any<CancellationToken>());
        Subscription row = await Row();
        row.CancelAtPeriodEnd.Should().BeTrue();
        row.Status.Should().Be(SubscriptionStatus.Active);
        row.PokSubscriptionId.Should().Be(PokLifecycleTestBed.PokId);
        ChurnRows().Should().Be(0, "the churn comes with POK's canceled event at the period end");
        await EmailsSent(1);
        command.ScheduledOnPok.Should().BeTrue();
        command.AuditAction.Should().Be(AuditActions.SubscriptionCancellationScheduledOnPok,
            "a period-end cancel must not read as an ended contract in MrrInputLoader");
        command.ComputedRefundAmount.Should().Be(0m);
    }

    [Fact]
    public async Task POKs_later_cancellation_scheduled_event_is_a_no_op_no_second_email()
    {
        _bed.SeedBilled();
        PokSubscriptionInfo cancelling = PokLifecycleTestBed.Info("active", cancelAtPeriodEnd: true);
        PokCancels(atPeriodEnd: true, cancelling);
        await OwnerCancel().Handle(new CancelMySubscriptionCommand(_bed.Studio.Id, Confirm(await OwnerQuote())), default);

        _bed.PokSays(cancelling);
        await _bed.RunAsync(_bed.StoreEvent(ProcessPokSubscriptionEventHandler.CancellationScheduledEvent));

        await EmailsSent(1);
        (await Row()).CancelAtPeriodEnd.Should().BeTrue();
    }

    [Fact]
    public async Task If_the_local_save_never_happened_POKs_event_brings_the_row_to_the_same_state()
    {
        // POK accepted the cancel, but the row was never updated (the save failed after POK answered).
        _bed.SeedBilled();
        _bed.PokSays(PokLifecycleTestBed.Info("active", cancelAtPeriodEnd: true));

        await _bed.RunAsync(_bed.StoreEvent(ProcessPokSubscriptionEventHandler.CancellationScheduledEvent));

        (await Row()).CancelAtPeriodEnd.Should().BeTrue();
        await EmailsSent(1);
    }

    [Fact]
    public async Task POK_not_answering_is_a_503_and_nothing_changes()
    {
        _bed.SeedBilled();
        _bed.Pok.CancelSubscriptionAsync(default!, default!, default, default)
            .ThrowsAsyncForAnyArgs(new ServiceUnavailableException("POK down"));

        Func<Task> act = async () =>
            await OwnerCancel().Handle(new CancelMySubscriptionCommand(_bed.Studio.Id, Confirm(await OwnerQuote())), default);

        await act.Should().ThrowAsync<ServiceUnavailableException>();
        (await Row()).CancelAtPeriodEnd.Should().BeFalse();
        await EmailsSent(0);
    }

    [Fact]
    public async Task POK_refusing_is_a_409_with_a_plain_message_and_nothing_changes()
    {
        _bed.SeedBilled();
        _bed.Pok.CancelSubscriptionAsync(default!, default!, default, default)
            .ThrowsAsyncForAnyArgs(new PokSubscriptionRequestRejectedException(400, 12345));

        Func<Task> act = async () =>
            await OwnerCancel().Handle(new CancelMySubscriptionCommand(_bed.Studio.Id, Confirm(await OwnerQuote())), default);

        (await act.Should().ThrowAsync<ConflictException>()).WithMessage(PokCancellation.RejectedByPok);
        (await Row()).CancelAtPeriodEnd.Should().BeFalse();
    }

    [Fact]
    public async Task A_quote_that_no_longer_matches_is_refused_before_POK_is_called()
    {
        _bed.SeedBilled();
        CancelMySubscriptionRequest stale = new("Monthly", 5m, null, null, null);

        Func<Task> act = () => OwnerCancel().Handle(new CancelMySubscriptionCommand(_bed.Studio.Id, stale), default);

        await act.Should().ThrowAsync<CancellationQuoteChangedException>();
        await _bed.Pok.DidNotReceiveWithAnyArgs().CancelSubscriptionAsync(default!, default!, default, default);
    }

    [Fact]
    public async Task Owner_yearly_POK_cancel_ends_it_now_and_records_the_formula_refund_owed_by_bank_transfer()
    {
        _bed.SeedBilled(yearly: true);
        // Paid EUR 220 for the year, monthly price at purchase EUR 22; 2 months and a bit used = 3 started months.
        SubscriptionInvoicePayment charge = _bed.SeedCharge(220m, UtcNow.AddMonths(-2).AddDays(-5), 22m);
        PokCancels(atPeriodEnd: false, PokLifecycleTestBed.Info("canceled"));
        CancellationQuoteResponse quote = await OwnerQuote();

        CancelMySubscriptionCommand command = new(_bed.Studio.Id, Confirm(quote));
        await OwnerCancel().Handle(command, default);

        quote.RefundAmount.Should().Be(154m);
        quote.MonthsUsed.Should().Be(3);
        quote.InvoiceId.Should().Be(charge.Id);
        await _bed.Pok.Received(1).CancelSubscriptionAsync(Merchant, PokLifecycleTestBed.PokId, false, Arg.Any<CancellationToken>());
        (await Row()).PlanId.Should().Be(_bed.FreePlanId);
        SubscriptionRefund refund = await _bed.Db.SubscriptionRefunds.AsNoTracking().SingleAsync();
        refund.Method.Should().Be(RefundMethod.BankTransfer);
        refund.Status.Should().Be(RefundStatus.Pending, "Pending means owed for a bank transfer");
        refund.Amount.Should().Be(154m);
        refund.Rule.Should().Be(RefundRule.YearlyFormula);
        refund.SubscriptionInvoicePaymentId.Should().Be(charge.Id);
        refund.MonthsUsed.Should().Be(3);
        refund.MonthlyReferencePrice.Should().Be(22m);
        await _bed.Notifications.Received(1).SendEmailAsync(PokLifecycleTestBed.OwnerEmail, "Your refund of 154.00 EUR",
            Arg.Is<string>(b => b.Contains("bank transfer") && b.Contains("within 14 days")), Arg.Any<CancellationToken>());
        command.AuditAction.Should().Be(AuditActions.SubscriptionCancelledByOwner, "the contract ends now");
        command.ComputedRefundAmount.Should().Be(154m);
    }

    [Fact]
    public async Task An_offer_yearly_charge_is_measured_against_the_offers_monthly_price()
    {
        _bed.SeedBilled(yearly: true);
        _bed.SeedCharge(44m, UtcNow.AddDays(-3), 4.40m); // R2: offer yearly 44, offer monthly 4.40; month 1 started

        CancellationQuoteResponse quote = await OwnerQuote();

        quote.RefundAmount.Should().Be(39.60m);
        quote.MonthlyReferencePrice.Should().Be(4.40m);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task A_yearly_charge_missing_a_formula_input_is_refused_never_refunded_in_full(bool hasPeriodStart, bool hasReference)
    {
        _bed.SeedBilled(yearly: true);
        _bed.SeedCharge(220m, hasPeriodStart ? UtcNow.AddDays(-3) : null, hasReference ? 22m : null);

        Func<Task> quote = OwnerQuote;
        Func<Task> cancel = () => OwnerCancel().Handle(
            new CancelMySubscriptionCommand(_bed.Studio.Id, new CancelMySubscriptionRequest("Yearly", 220m, 1, 220m, null)), default);

        (await quote.Should().ThrowAsync<ConflictException>()).WithMessage(PokBilledSubscription.RefundCannotBeWorkedOut);
        (await cancel.Should().ThrowAsync<ConflictException>()).WithMessage(PokBilledSubscription.RefundCannotBeWorkedOut);
        await _bed.Pok.DidNotReceiveWithAnyArgs().CancelSubscriptionAsync(default!, default!, default, default);
    }

    [Fact]
    public async Task An_owed_refund_is_recorded_once_per_charge()
    {
        Subscription row = _bed.SeedBilled(yearly: true);
        SubscriptionInvoicePayment charge = _bed.SeedCharge(220m, UtcNow.AddDays(-3), 22m);
        OwedRefund owed = new(row.Id, row.StudioId, charge, 198m, 1, 22m, RefundRule.YearlyFormula, Guid.NewGuid(), null);

        SubscriptionRefund? first = await _bed.Cancellation().RecordOwedRefundAsync(owed, UtcNow, default);
        SubscriptionRefund? second = await _bed.Cancellation().RecordOwedRefundAsync(owed, UtcNow, default);

        first.Should().NotBeNull();
        second.Should().BeNull("a retried request records nothing more");
        (await _bed.Db.SubscriptionRefunds.CountAsync()).Should().Be(1);
        await EmailsSent(1);
    }

    [Fact]
    public async Task An_owner_quote_whose_stored_period_end_passed_reads_POKs_period_end()
    {
        _bed.SeedBilled(s => { s.Status = SubscriptionStatus.PastDue; s.CurrentPeriodEnd = UtcNow.AddDays(-2); });
        DateTime pokEnd = UtcNow.AddDays(28);
        _bed.PokSays(PokLifecycleTestBed.Info("past_due", periodEnd: pokEnd));

        CancellationQuoteResponse quote = await OwnerQuote();

        quote.AccessEndDate.Should().Be(pokEnd);
    }

    [Fact]
    public async Task Keep_my_plan_refuses_a_POK_plan_set_to_end_because_POK_has_no_undo()
    {
        _bed.SeedBilled(s => s.CancelAtPeriodEnd = true);

        Func<Task> act = () => Keep().Handle(new KeepMySubscriptionCommand(_bed.Studio.Id), default);

        (await act.Should().ThrowAsync<ConflictException>()).WithMessage("A card plan that's set to end can't be restarted*");
        (await Row()).CancelAtPeriodEnd.Should().BeTrue();
    }

    // ---- Admin ----

    [Fact]
    public async Task Admin_monthly_cancel_ends_it_now_on_POK_then_Free_with_one_churn_row_even_after_POKs_canceled_event()
    {
        _bed.SeedBilled();
        PokSubscriptionInfo canceled = PokLifecycleTestBed.Info("canceled");
        PokCancels(atPeriodEnd: false, canceled);
        AdminCancellationQuoteResponse review = await AdminQuote().Handle(new GetAdminCancellationQuoteQuery(_bed.Studio.Id), default);
        _bed.Db.ChangeTracker.Clear();

        CancelSubscriptionCommand command = new(_bed.Studio.Id,
            Confirmed: new AdminCancellationConfirmation(review.Status, review.InvoiceId, review.FormulaRefund));
        await AdminCancel().Handle(command, default);

        review.Provider.Should().Be("Pok");
        review.RefundApplies.Should().BeFalse();
        await _bed.Pok.Received(1).CancelSubscriptionAsync(Merchant, PokLifecycleTestBed.PokId, false, Arg.Any<CancellationToken>());
        Subscription row = await Row();
        row.PlanId.Should().Be(_bed.FreePlanId);
        row.PokSubscriptionId.Should().BeNull();
        ChurnRows().Should().Be(1);

        _bed.PokSays(canceled);
        await _bed.RunAsync(_bed.StoreEvent(ProcessPokSubscriptionEventHandler.CanceledEvent, status: "canceled"));

        ChurnRows().Should().Be(1, "POK's canceled event finds the studio already moved");
        await EmailsSent(1);
        command.ComputedRefundAmount.Should().Be(0m);
    }

    [Fact]
    public async Task Admin_full_refund_on_a_monthly_POK_plan_is_the_last_charge_owed_by_bank_transfer()
    {
        _bed.SeedBilled();
        SubscriptionInvoicePayment charge = _bed.SeedCharge(22m, UtcNow.AddDays(-5), null);
        PokCancels(atPeriodEnd: false, PokLifecycleTestBed.Info("canceled"));
        AdminCancellationQuoteResponse review = await AdminQuote().Handle(new GetAdminCancellationQuoteQuery(_bed.Studio.Id), default);
        _bed.Db.ChangeTracker.Clear();

        CancelSubscriptionCommand command = new(_bed.Studio.Id, "AdminFull", "goodwill",
            new AdminCancellationConfirmation(review.Status, review.InvoiceId, review.FullRefund));
        await AdminCancel().Handle(command, default);

        review.RefundApplies.Should().BeTrue();
        review.FormulaRefund.Should().Be(0m, "a monthly card plan has no refund by default");
        review.FullRefund.Should().Be(22m);
        review.InvoiceId.Should().Be(charge.Id);
        SubscriptionRefund refund = await _bed.Db.SubscriptionRefunds.AsNoTracking().SingleAsync();
        refund.Rule.Should().Be(RefundRule.AdminFull);
        refund.Amount.Should().Be(22m);
        refund.Status.Should().Be(RefundStatus.Pending);
        refund.Method.Should().Be(RefundMethod.BankTransfer);
        refund.AdminReason.Should().Be("goodwill");
        command.ComputedRule.Should().Be("AdminFull");
        command.ComputedRefundAmount.Should().Be(22m);
    }

    [Fact]
    public async Task Admin_no_refund_on_a_monthly_POK_plan_is_recorded_and_the_default_records_nothing()
    {
        _bed.SeedBilled();
        SubscriptionInvoicePayment charge = _bed.SeedCharge(22m, UtcNow.AddDays(-5), null);
        PokCancels(atPeriodEnd: false, PokLifecycleTestBed.Info("canceled"));

        await AdminCancel().Handle(new CancelSubscriptionCommand(_bed.Studio.Id, "AdminNone", "agreed with the owner",
            new AdminCancellationConfirmation("Active", charge.Id, 0m)), default);

        SubscriptionRefund refund = await _bed.Db.SubscriptionRefunds.AsNoTracking().SingleAsync();
        refund.Rule.Should().Be(RefundRule.AdminNone);
        refund.Amount.Should().Be(0m);
        refund.Status.Should().Be(RefundStatus.Succeeded, "nothing is owed");
        await _bed.Notifications.DidNotReceive().SendEmailAsync(Arg.Any<string>(), Arg.Is<string>(s => s.StartsWith("Your refund")),
            Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Admin_default_cancel_of_a_monthly_POK_plan_with_a_charge_writes_no_refund_row()
    {
        _bed.SeedBilled();
        SubscriptionInvoicePayment charge = _bed.SeedCharge(22m, UtcNow.AddDays(-5), null);
        PokCancels(atPeriodEnd: false, PokLifecycleTestBed.Info("canceled"));

        await AdminCancel().Handle(new CancelSubscriptionCommand(_bed.Studio.Id,
            Confirmed: new AdminCancellationConfirmation("Active", charge.Id, 0m)), default);

        (await _bed.Db.SubscriptionRefunds.CountAsync()).Should().Be(0);
        (await Row()).PlanId.Should().Be(_bed.FreePlanId);
    }

    [Fact]
    public async Task Admin_yearly_POK_cancel_uses_the_formula_and_a_stale_review_changes_nothing()
    {
        _bed.SeedBilled(yearly: true);
        SubscriptionInvoicePayment charge = _bed.SeedCharge(220m, UtcNow.AddMonths(-2).AddDays(-5), 22m);
        PokCancels(atPeriodEnd: false, PokLifecycleTestBed.Info("canceled"));
        AdminCancellationQuoteResponse review = await AdminQuote().Handle(new GetAdminCancellationQuoteQuery(_bed.Studio.Id), default);
        _bed.Db.ChangeTracker.Clear();

        Func<Task> stale = () => AdminCancel().Handle(new CancelSubscriptionCommand(_bed.Studio.Id,
            Confirmed: new AdminCancellationConfirmation(review.Status, review.InvoiceId, review.FormulaRefund + 1m)), default);
        await stale.Should().ThrowAsync<CancellationQuoteChangedException>();
        await _bed.Pok.DidNotReceiveWithAnyArgs().CancelSubscriptionAsync(default!, default!, default, default);

        await AdminCancel().Handle(new CancelSubscriptionCommand(_bed.Studio.Id,
            Confirmed: new AdminCancellationConfirmation(review.Status, review.InvoiceId, review.FormulaRefund)), default);

        review.FormulaRefund.Should().Be(154m);
        review.MonthsUsed.Should().Be(3);
        review.Provider.Should().Be("Pok");
        SubscriptionRefund refund = await _bed.Db.SubscriptionRefunds.AsNoTracking().SingleAsync();
        refund.Rule.Should().Be(RefundRule.YearlyFormula);
        refund.Amount.Should().Be(154m);
        refund.SubscriptionInvoicePaymentId.Should().Be(charge.Id);
    }

    [Fact]
    public async Task Admin_cancel_with_POK_down_changes_nothing()
    {
        _bed.SeedBilled();
        _bed.Pok.CancelSubscriptionAsync(default!, default!, default, default)
            .ThrowsAsyncForAnyArgs(new ServiceUnavailableException("POK down"));

        Func<Task> act = () => AdminCancel().Handle(new CancelSubscriptionCommand(_bed.Studio.Id,
            Confirmed: new AdminCancellationConfirmation("Active", null, 0m)), default);

        await act.Should().ThrowAsync<ServiceUnavailableException>();
        Subscription row = await Row();
        row.PokSubscriptionId.Should().Be(PokLifecycleTestBed.PokId);
        row.Status.Should().Be(SubscriptionStatus.Active);
        ChurnRows().Should().Be(0);
    }

    [Fact]
    public async Task A_cash_studio_with_an_open_POK_checkout_still_gets_the_ordinary_review()
    {
        _bed.SeedBilled(s => s.BilledUnitAmount = 25m); // not billed on the POK row (22): cash

        AdminCancellationQuoteResponse review = await AdminQuote().Handle(new GetAdminCancellationQuoteQuery(_bed.Studio.Id), default);

        review.Provider.Should().Be("None");
    }

    // ---- Suspension ----

    [Fact]
    public async Task Suspending_a_POK_billed_studio_cancels_on_POK_at_once_and_moves_it_to_Free()
    {
        _bed.SeedBilled();
        PokCancels(atPeriodEnd: false, PokLifecycleTestBed.Info("canceled"));

        SuspendStudioResponse response = await Suspend().Handle(new SuspendStudioCommand(_bed.Studio.Id), default);

        response.PokCancelPending.Should().BeFalse();
        await _bed.Pok.Received(1).CancelSubscriptionAsync(Merchant, PokLifecycleTestBed.PokId, false, Arg.Any<CancellationToken>());
        (await Row()).PlanId.Should().Be(_bed.FreePlanId);
        (await _bed.Db.Studios.AsNoTracking().SingleAsync()).IsActive.Should().BeFalse();
        _bed.Jobs.DidNotReceiveWithAnyArgs().EnqueuePokCancelOnSuspension(default);
    }

    // W9: Billing:Provider = None (a database copied from an environment that had POK). The suspension stands, POK is
    // never called, and no retry job is enqueued: there is nothing a retry could reach.
    [Fact]
    public async Task Suspending_a_POK_billed_studio_in_None_mode_keeps_the_suspension_and_never_calls_POK_or_enqueues_a_job()
    {
        _bed.SeedBilled();
        _bed.Settings.Provider.Returns(BillingProvider.None);

        SuspendStudioResponse response = await Suspend().Handle(new SuspendStudioCommand(_bed.Studio.Id), default);

        response.PokCancelPending.Should().BeFalse();
        (await _bed.Db.Studios.AsNoTracking().SingleAsync()).IsActive.Should().BeFalse();
        (await Row()).PokSubscriptionId.Should().Be(PokLifecycleTestBed.PokId);
        _bed.Pok.ReceivedCalls().Should().BeEmpty();
        _bed.Jobs.DidNotReceiveWithAnyArgs().EnqueuePokCancelOnSuspension(default);
    }

    // W9: in None mode a cancel that would call POK is refused with the one typed refusal, and nothing changes.
    [Fact]
    public async Task In_None_mode_the_owner_cancel_of_a_POK_plan_is_refused_and_nothing_changes()
    {
        _bed.SeedBilled();
        CancellationQuoteResponse quote = await OwnerQuote();
        _bed.Settings.Provider.Returns(BillingProvider.None);

        Func<Task> act = () => OwnerCancel().Handle(new CancelMySubscriptionCommand(_bed.Studio.Id, Confirm(quote)), default);

        (await act.Should().ThrowAsync<PaidPlansUnavailableException>())
            .Which.Message.Should().Be("Paid plans can't be bought in this environment.");
        _bed.Pok.ReceivedCalls().Should().BeEmpty();
        Subscription row = await Row();
        row.CancelAtPeriodEnd.Should().BeFalse();
        row.Status.Should().Be(SubscriptionStatus.Active);
        ChurnRows().Should().Be(0);
    }

    [Fact]
    public async Task Suspending_with_POK_down_keeps_the_suspension_and_enqueues_the_retry_job()
    {
        _bed.SeedBilled();
        _bed.Pok.CancelSubscriptionAsync(default!, default!, default, default)
            .ThrowsAsyncForAnyArgs(new ServiceUnavailableException("POK down"));

        SuspendStudioResponse response = await Suspend().Handle(new SuspendStudioCommand(_bed.Studio.Id), default);

        response.PokCancelPending.Should().BeTrue();
        (await _bed.Db.Studios.AsNoTracking().SingleAsync()).IsActive.Should().BeFalse();
        (await Row()).PokSubscriptionId.Should().Be(PokLifecycleTestBed.PokId);
        _bed.Jobs.Received(1).EnqueuePokCancelOnSuspension(_bed.Studio.Id);
    }

    [Fact]
    public async Task The_retry_job_cancels_a_still_suspended_studio_and_audits_it()
    {
        _bed.SeedBilled();
        Studio studio = await _bed.Db.Studios.SingleAsync();
        studio.IsActive = false;
        await _bed.Db.SaveChangesAsync();
        _bed.Db.ChangeTracker.Clear();
        PokCancels(atPeriodEnd: false, PokLifecycleTestBed.Info("canceled"));

        string outcome = await new CancelPokAfterSuspensionHandler(_bed.Db, _bed.Cancellation(),
            NullLogger<CancelPokAfterSuspensionHandler>.Instance).Handle(new CancelPokAfterSuspensionCommand(_bed.Studio.Id), default);

        outcome.Should().Be(nameof(PokSyncOutcome.DroppedToFree));
        (await Row()).PlanId.Should().Be(_bed.FreePlanId);
        _bed.Db.AuditLogEntries.Should().ContainSingle(a => a.Action == AuditActions.SubscriptionCancelledOnPokAfterSuspension
            && a.ActorRole == CancelPokAfterSuspensionHandler.ActorRole);
    }

    [Fact]
    public async Task The_retry_job_leaves_a_studio_that_was_unsuspended_meanwhile_alone()
    {
        _bed.SeedBilled();

        string outcome = await new CancelPokAfterSuspensionHandler(_bed.Db, _bed.Cancellation(),
            NullLogger<CancelPokAfterSuspensionHandler>.Instance).Handle(new CancelPokAfterSuspensionCommand(_bed.Studio.Id), default);

        outcome.Should().Be("studio active again");
        await _bed.Pok.DidNotReceiveWithAnyArgs().CancelSubscriptionAsync(default!, default!, default, default);
    }

    // ---- Next retry date (S4-8) ----

    private static string RetryBody(DateTime at) =>
        "{\"type\":\"subscription.dunning.retry_scheduled\",\"data\":{\"nextRetryAt\":\""
        + at.ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture) + "\"}}";

    [Fact]
    public async Task Retry_scheduled_stores_the_next_try_on_a_past_due_row_and_the_recovery_clears_it()
    {
        _bed.SeedBilled(s => { s.Status = SubscriptionStatus.PastDue; s.PastDueSince = UtcNow.AddDays(-1); });
        DateTime nextTry = UtcNow.AddDays(3);

        await _bed.RunAsync(_bed.StoreEvent(ProcessPokSubscriptionEventHandler.RetryScheduledEvent, "past_due", RetryBody(nextTry)));
        (await Row()).PokNextRetryAt.Should().Be(nextTry);

        _bed.PokSays(PokLifecycleTestBed.Info("active", periodEnd: UtcNow.AddDays(30)));
        await _bed.RunAsync(_bed.StoreEvent(ProcessPokSubscriptionEventHandler.ChargedEvent, rawBody: PokLifecycleTestBed.ChargedBody("chg-1")));

        Subscription row = await Row();
        row.Status.Should().Be(SubscriptionStatus.Active);
        row.PokNextRetryAt.Should().BeNull();
    }

    [Theory]
    [InlineData(SubscriptionStatus.Active, 3)]   // arrived after the recovery
    [InlineData(SubscriptionStatus.PastDue, -1)] // a date already gone
    public async Task Retry_scheduled_is_ignored_on_an_active_row_or_with_a_past_date(SubscriptionStatus status, int days)
    {
        _bed.SeedBilled(s => s.Status = status);

        await _bed.RunAsync(_bed.StoreEvent(ProcessPokSubscriptionEventHandler.RetryScheduledEvent, "past_due",
            RetryBody(UtcNow.AddDays(days))));

        (await Row()).PokNextRetryAt.Should().BeNull();
    }

    [Fact]
    public async Task Dropping_to_Free_clears_the_next_try()
    {
        _bed.SeedBilled(s => { s.Status = SubscriptionStatus.PastDue; s.PokNextRetryAt = UtcNow.AddDays(2); });
        _bed.PokSays(PokLifecycleTestBed.Info("unpaid"));

        await _bed.RunAsync(_bed.StoreEvent(ProcessPokSubscriptionEventHandler.UnpaidEvent, "unpaid"));

        (await Row()).PokNextRetryAt.Should().BeNull();
    }

    // ---- RUN8 YRCX1: a yearly plan cancelled on POK's page, then cancelled in TattooOS ----

    private static bool IsCancellationScheduled(string subject) => subject.Contains(" plan ends on ");

    /// <summary>The owner cancels on POK's page: POK says the subscription ends at the period end.</summary>
    private async Task CancelledOnPoksPage()
    {
        _bed.PokSays(PokLifecycleTestBed.Info("active", cancelAtPeriodEnd: true));
        await _bed.RunAsync(_bed.StoreEvent(ProcessPokSubscriptionEventHandler.CancellationScheduledEvent));
        (await Row()).CancelAtPeriodEnd.Should().BeTrue();
    }

    [Fact]
    public async Task YRCX1_a_yearly_plan_ending_after_POKs_page_is_ended_in_TattooOS_without_calling_POK_with_the_formula_refund()
    {
        _bed.SeedBilled(yearly: true);
        SubscriptionInvoicePayment charge = _bed.SeedCharge(220m, UtcNow.AddMonths(-2).AddDays(-5), 22m);
        await CancelledOnPoksPage();
        CancellationQuoteResponse quote = await OwnerQuote();

        CancelMySubscriptionCommand command = new(_bed.Studio.Id, Confirm(quote));
        await OwnerCancel().Handle(command, default);

        quote.RefundAmount.Should().Be(154m, "where the owner cancelled doesn't change the refund (Terms §8(b))");
        await _bed.Pok.DidNotReceiveWithAnyArgs().CancelSubscriptionAsync(default!, default!, default, default);
        Subscription row = await Row();
        row.PlanId.Should().Be(_bed.FreePlanId, "the plan ends now, not at the year's end");
        row.PokSubscriptionId.Should().BeNull();
        ChurnRows().Should().Be(1);
        SubscriptionRefund refund = await _bed.Db.SubscriptionRefunds.AsNoTracking().SingleAsync();
        refund.Amount.Should().Be(154m);
        refund.Rule.Should().Be(RefundRule.YearlyFormula);
        refund.Method.Should().Be(RefundMethod.BankTransfer);
        refund.Status.Should().Be(RefundStatus.Pending);
        refund.SubscriptionInvoicePaymentId.Should().Be(charge.Id);
        await _bed.Notifications.Received(1).SendEmailAsync(PokLifecycleTestBed.OwnerEmail, "Your refund of 154.00 EUR",
            Arg.Any<string>(), Arg.Any<CancellationToken>());
        await _bed.Notifications.Received(1).SendEmailAsync(PokLifecycleTestBed.OwnerEmail,
            PokBillingEmails.NowOnFreeSubject, Arg.Any<string>(), Arg.Any<CancellationToken>());
        command.AuditAction.Should().Be(AuditActions.SubscriptionCancelledByOwner, "the contract ends now");
        command.ComputedRefundAmount.Should().Be(154m);
        command.ComputedMonthsUsed.Should().Be(3);
    }

    [Fact]
    public async Task YRCX1_a_scheduled_period_end_charge_is_closed_as_cancelled_when_TattooOS_ends_the_plan()
    {
        Subscription billed = _bed.SeedBilled(yearly: true);
        _bed.SeedCharge(220m, UtcNow.AddMonths(-2).AddDays(-5), 22m);
        PokPeriodEndCharge scheduled = new()
        {
            SubscriptionId = billed.Id,
            StudioId = _bed.Studio.Id,
            Kind = PokPeriodEndChargeKind.Downgrade,
            PokMerchantId = billed.PokMerchantId!,
            SourcePokSubscriptionId = billed.PokSubscriptionId!,
            PokSubscriptionPlanId = _bed.SoloEurMonthly.Id,
            Amount = 22m,
            Currency = "eur",
            DueAt = billed.CurrentPeriodEnd,
        };
        _bed.Db.PokPeriodEndCharges.Add(scheduled);
        await _bed.Db.SaveChangesAsync();
        await CancelledOnPoksPage();
        CancellationQuoteResponse quote = await OwnerQuote();

        await OwnerCancel().Handle(new CancelMySubscriptionCommand(_bed.Studio.Id, Confirm(quote)), default);

        PokPeriodEndCharge closed = await _bed.Db.PokPeriodEndCharges.AsNoTracking().SingleAsync(c => c.Id == scheduled.Id);
        closed.Status.Should().Be(PokPeriodEndChargeStatus.Superseded, "no charge follows a plan TattooOS ended");
        closed.Outcome.Should().Be(PokPeriodEndCharger.SkippedCancelled, "TattooOS ended it now (S5B-A), not POK early");
    }

    [Fact]
    public async Task YRCX1_POKs_canceled_event_at_the_years_end_then_changes_nothing()
    {
        _bed.SeedBilled(yearly: true);
        _bed.SeedCharge(220m, UtcNow.AddMonths(-2).AddDays(-5), 22m);
        await CancelledOnPoksPage();
        await OwnerCancel().Handle(new CancelMySubscriptionCommand(_bed.Studio.Id, Confirm(await OwnerQuote())), default);
        _bed.Notifications.ClearReceivedCalls();

        PokSubscriptionInfo canceled = PokLifecycleTestBed.Info("canceled", cancelAtPeriodEnd: true);
        _bed.PokSays(canceled);
        await _bed.RunAsync(_bed.StoreEvent(ProcessPokSubscriptionEventHandler.CanceledEvent, status: "canceled"));

        ChurnRows().Should().Be(1, "POK's canceled event finds the studio already moved");
        (await _bed.Db.SubscriptionRefunds.CountAsync()).Should().Be(1);
        (await Row()).PlanId.Should().Be(_bed.FreePlanId);
        await _bed.Notifications.DidNotReceiveWithAnyArgs().SendEmailAsync(default!, default!, default!, default);
    }

    [Fact]
    public async Task YRCX1_a_monthly_plan_already_ending_is_still_refused_as_already_ending()
    {
        _bed.SeedBilled();
        await CancelledOnPoksPage();

        Func<Task> act = () => OwnerCancel().Handle(new CancelMySubscriptionCommand(_bed.Studio.Id,
            new CancelMySubscriptionRequest("Monthly", 0m, null, null, null)), default);

        await act.Should().ThrowAsync<ConflictException>().WithMessage("This plan is already set to end on *");
        await _bed.Pok.DidNotReceiveWithAnyArgs().CancelSubscriptionAsync(default!, default!, default, default);
        (await Row()).PlanId.Should().Be(PokPlanCatalog.SoloPlanId);
        (await _bed.Db.SubscriptionRefunds.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task YRCX1_a_row_that_moved_on_meanwhile_is_not_ended_again_and_records_no_refund()
    {
        _bed.SeedBilled(yearly: true);
        _bed.SeedCharge(220m, UtcNow.AddMonths(-2).AddDays(-5), 22m);
        await CancelledOnPoksPage();
        _bed.Db.ChangeTracker.Clear();
        PokBilledSubscription billed = await PokBilledSubscription.LoadAsync(_bed.Db, _bed.Studio.Id, default);
        // POK's own canceled event wins the race: the row is on Free before this request ends it.
        _bed.PokSays(PokLifecycleTestBed.Info("canceled", cancelAtPeriodEnd: true));
        await _bed.RunAsync(_bed.StoreEvent(ProcessPokSubscriptionEventHandler.CanceledEvent, status: "canceled"));

        bool ended = await _bed.Cancellation().EndAlreadyEndingAsync(billed, "test", UtcNow, default);

        ended.Should().BeFalse();
        ChurnRows().Should().Be(1);
    }

    [Fact]
    public async Task YRCX1_only_a_subscription_already_set_to_end_is_ended_without_POK()
    {
        _bed.SeedBilled(yearly: true);
        PokBilledSubscription billed = await PokBilledSubscription.LoadAsync(_bed.Db, _bed.Studio.Id, default);

        Func<Task> act = () => _bed.Cancellation().EndAlreadyEndingAsync(billed, "test", UtcNow, default);

        await act.Should().ThrowAsync<InvalidOperationException>();
        (await Row()).PlanId.Should().Be(PokPlanCatalog.SoloPlanId);
    }

    [Fact]
    public async Task YRCX1_the_ends_on_email_of_a_yearly_plan_offers_cancelling_now_with_todays_refund()
    {
        _bed.SeedBilled(yearly: true);
        _bed.SeedCharge(220m, UtcNow.AddMonths(-2).AddDays(-5), 22m);

        await CancelledOnPoksPage();

        await _bed.Notifications.Received(1).SendEmailAsync(PokLifecycleTestBed.OwnerEmail,
            Arg.Is<string>(s => IsCancellationScheduled(s)),
            Arg.Is<string>(b => b.Contains(
                "Changed your mind about waiting? Cancel in TattooOS instead: your plan ends today and we refund " +
                "154.00 EUR by bank transfer (Settings → Billing).")),
            Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(true)]   // yearly from month 10: the refund is 0
    [InlineData(false)]  // monthly: no refund to offer
    public async Task YRCX1_the_ends_on_email_leaves_the_sentence_out_with_nothing_to_refund(bool yearly)
    {
        _bed.SeedBilled(yearly: yearly);
        _bed.SeedCharge(yearly ? 220m : 22m, UtcNow.AddMonths(-9).AddDays(-5), 22m);

        await CancelledOnPoksPage();

        await _bed.Notifications.Received(1).SendEmailAsync(PokLifecycleTestBed.OwnerEmail,
            Arg.Is<string>(s => IsCancellationScheduled(s)),
            Arg.Is<string>(b => !b.Contains("Changed your mind")), Arg.Any<CancellationToken>());
    }

    [Fact]
    public void YRCX1_the_ends_on_date_is_the_studios_day_like_the_payment_received_email()
    {
        DateTime lateEvening = new(2026, 12, 31, 23, 30, 0, DateTimeKind.Utc);

        PokBillingEmails.CancellationScheduledSubject("Solo", lateEvening, "Europe/Tirane")
            .Should().Be("Your Solo plan ends on 1 January 2027");
        PokBillingEmails.CancellationScheduledBody("Studio", "Solo", lateEvening, "Europe/Tirane")
            .Should().Contain("Your plan ends on 1 January 2027.");
        PokBillingEmails.PaymentReceivedBody("Studio", "1.00 EUR", null, "1 December 2026", null,
                PokBillingEmails.FormatDateIn(lateEvening, "Europe/Tirane"))
            .Should().Contain("Your plan ends on 1 January 2027");
    }
}
