using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Billing.PokSubscriptions;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Application.Platform.Revenue;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Billing.Commands;

/// <summary>Owner-initiated cancellation — replaces Stripe-portal cancellation entirely (A4).
/// Yearly: cancels immediately in Stripe, issues the formula refund against the latest paid
/// invoice. Monthly (card-billed): schedules cancel-at-period-end, no refund (unchanged
/// policy). Cash/transfer paid plan (W5): cancel at period end too, no refund; at the period end
/// SubscriptionLifecycleSweepJob moves the studio to the Free plan and records the churn. Free plan
/// (nothing billed): ends now. POK-billed monthly (W1 S4a): POK cancels at the period end first, then the row follows
/// through PokSubscriptionSync (no refund, no undo); POK-billed yearly (S4b): ends now on POK
/// with the formula refund recorded as owed by bank transfer (PokCancellation.RecordOwedRefundAsync).
///
/// Implements IAuditableCommand even though this is a tenant-scoped self-service action, not
/// an admin action — the audit log doubles as MrrRules' only precise-cancellation-timestamp
/// source pre-ledger (see MrrInputLoader.cs, and §2.1.C's AdminCancelledAt→CancelledAt
/// rename).
///
/// E05b-2 (O07): carries the quote the owner is confirming. The handler rebuilds the quote with
/// CancellationQuotes before doing anything else and refuses (CancellationQuoteChangedException)
/// when it no longer matches, so nothing reaches the billing service on a stale quote and the
/// refund issued is always the refund the owner saw.</summary>
public record CancelMySubscriptionCommand(Guid StudioId, CancelMySubscriptionRequest ConfirmedQuote)
    : IRequest<SubscriptionResponse>, IAuditableCommand
{
    // W1 S4a: a POK monthly cancel only takes effect at the period end, so it is audited as scheduled (the action POK's own
    // cancel link writes), never as SubscriptionCancelledByOwner, which MrrInputLoader reads as the moment a contract ended.
    public string AuditAction => ScheduledOnPok
        ? AuditActions.SubscriptionCancellationScheduledOnPok
        : AuditActions.SubscriptionCancelledByOwner;
    public string AuditTargetType => AuditTargetTypes.Subscription;
    public Guid AuditTargetId => StudioId;
    public Guid? AuditStudioId => StudioId;

    // Set by the handler before it returns — AuditLogBehavior calls AuditMetadataBuilder.Build
    // (request) AFTER next(ct) completes, reading these back off the same command instance.
    public decimal? ComputedRefundAmount { get; set; }
    public int? ComputedMonthsUsed { get; set; }

    /// <summary>Set by the handler when the cancel was a POK period-end cancel (W1 S4a).</summary>
    public bool ScheduledOnPok { get; set; }
}

public class CancelMySubscriptionHandler(
    IAppDbContext db,
    IStripeBillingService billing,
    ICurrentUser currentUser,
    ISender sender,
    PokCancellation pokCancellation,
    TimeProvider clock,
    IFirstMonthRefund firstMonth,
    ILogger<CancelMySubscriptionHandler> logger)
    : IRequestHandler<CancelMySubscriptionCommand, SubscriptionResponse>
{
    public async Task<SubscriptionResponse> Handle(CancelMySubscriptionCommand command, CancellationToken ct)
    {
        // W1 S4a: a studio paying by card through POK is cancelled on POK first. Decided before the tracked read below,
        // because PokSubscriptionSync re-reads the row itself and must not find it tracked.
        PokBilledSubscription billed = await PokBilledSubscription.LoadAsync(db, command.StudioId, ct);
        if (billed.BilledOnPok)
            return await CancelOnPokAsync(command, billed, ct);

        Subscription subscription = await db.Subscriptions
            .FirstOrDefaultAsync(s => s.StudioId == command.StudioId, ct)
            ?? throw new NotFoundException(nameof(Subscription), command.StudioId);

        if (subscription.Status is not (SubscriptionStatus.Active or SubscriptionStatus.PastDue))
            throw new BusinessRuleViolationException(
                $"A subscription with status '{subscription.Status}' cannot be cancelled this way.");

        DateTime now = DateTime.UtcNow;
        decimal mrrBefore = MrrRules.MonthlyEquivalent(subscription);

        // O07: the quote this cancellation would honour, built exactly as the owner's quote was, and
        // compared BEFORE any billing call (the downgrade release below included). A mismatch is a
        // disagreement about money: stop and re-ask, never refund either number silently.
        SubscriptionInvoicePayment? latestInvoice = await CancellationQuotes.LatestInvoiceAsync(db, subscription, ct);
        CancellationQuote current = CancellationQuotes.Build(subscription, latestInvoice, now);
        if (!CancellationQuotes.Matches(current.Response, command.ConfirmedQuote))
        {
            logger.LogInformation(
                "Cancellation refused for studio {StudioId}: the confirmed quote no longer matches.", command.StudioId);
            throw new CancellationQuoteChangedException();
        }

        // A3 row 3 — release any scheduled downgrade first; the quote used the current period's invoice.
        if (subscription.PendingPlanId is not null && subscription.StripeSubscriptionId is not null)
        {
            await billing.CancelScheduledPriceChangeAsync(subscription.StripeSubscriptionId, ct);
            subscription.PendingPlanId = null;
            subscription.PendingBillingInterval = null;
        }

        decimal refundAmount = 0m;
        int? monthsUsed = null;

        if (CancellationQuotes.HasRefundFormula(subscription))
        {
            // The quote just compared, not a second computation.
            if (current is { Yearly: YearlyRefundQuote quote, Invoice: SubscriptionInvoicePayment invoice })
            {
                refundAmount = quote.RefundAmount;
                monthsUsed = quote.MonthsUsed;
                await YearlyRefundIssuer.IssueAsync(
                    db, billing, subscription, invoice, quote, RefundRule.YearlyFormula,
                    currentUser.UserId, adminReason: null, logger, ct);
            }

            await billing.CancelSubscriptionAsync(subscription.StripeSubscriptionId!, ct); // immediate, no proration
            subscription.Status = SubscriptionStatus.Cancelled;
            subscription.CurrentPeriodEnd = now; // §2.1.C — precise access-end for MrrRules' pre-ledger window
            subscription.CancelAtPeriodEnd = false;
            RevenueEventRecorder.Record(db, subscription, mrrBefore, 0m, RevenueEventType.Churn,
                nameof(CancelMySubscriptionHandler), stripeEventId: null);
        }
        else if (subscription.StripeSubscriptionId is not null)
        {
            // Monthly, card-billed — unchanged policy (A3 row 2): cancel at period end, no refund.
            await billing.ScheduleCancellationAsync(subscription.StripeSubscriptionId, ct);
            subscription.CancelAtPeriodEnd = true;
        }
        else if (CancellationQuotes.IsCashBilledPaidPlan(subscription))
        {
            // W5 (rulings 2026-12-02 §2): a plan activated by the TattooOS team (cash or transfer) keeps access to
            // the end of the period that was paid. Nothing to call: there is no provider subscription. Status stays,
            // the period end stays, no refund (there is no cash refund path), and no churn yet:
            // SubscriptionLifecycleSweepJob moves the row to Free at the period end and records the churn then.
            // "Keep my plan" (KeepMySubscriptionHandler) clears the flag, as for Stripe monthly.
            subscription.CancelAtPeriodEnd = true;
        }
        else
        {
            // No provider and nothing billed (the Free plan): ends now, as before W5. There is no paid period to
            // keep; with MRR 0 before and after, the recorder below writes no row (a no-op churn).
            subscription.Status = SubscriptionStatus.Cancelled;
            subscription.CurrentPeriodEnd = now;
            // No Stripe subscription exists, so no customer.subscription.deleted webhook will
            // ever churn this one later — it must be recorded here.
            RevenueEventRecorder.Record(db, subscription, mrrBefore, 0m, RevenueEventType.Churn,
                nameof(CancelMySubscriptionHandler), stripeEventId: null);
        }

        command.ComputedRefundAmount = refundAmount;
        command.ComputedMonthsUsed = monthsUsed;

        await db.SaveChangesAsync(ct);
        // The quote's access end: the same date the owner confirmed (the period end, or now for an immediate end and
        // for a cash plan whose period has already passed, so the email never says "access until" a past date).
        await sender.Send(new SendSubscriptionCancelledNotificationCommand(
            subscription.Id, refundAmount, monthsUsed, subscription.Status, current.Response.AccessEndDate,
            MovesToFreeAfter: subscription.CancelAtPeriodEnd && CancellationQuotes.IsCashBilledPaidPlan(subscription)), ct);

        return CreateSubscriptionHandler.Map(subscription);
    }

    /// <summary>
    /// W1 S4a, monthly POK card plan (S4-1): cancel at the period end, no refund. The quote is checked first (O07), then
    /// POK, then the row follows POK's answer through PokSubscriptionSync, which sets CancelAtPeriodEnd and sends the
    /// "your plan ends on" email once. No churn row yet: POK's canceled event at the period end moves the studio to Free
    /// and records it (S3). There is no undo (POK has none), so "Keep my plan" refuses afterwards.
    /// </summary>
    private async Task<SubscriptionResponse> CancelOnPokAsync(
        CancelMySubscriptionCommand command, PokBilledSubscription billed, CancellationToken ct)
    {
        Subscription row = billed.Subscription;
        // W1 S4d (dormant): the first paid period comes back in full and the plan ends now, monthly or yearly.
        if (firstMonth.Enabled && !row.CancelAtPeriodEnd
            && await CancellationQuotes.FirstMonthChargeAsync(db, row.StudioId, ct) is { } first
            && first.SubscriptionId == row.Id)
        {
            return await CancelFirstMonthOnPokAsync(command, billed, first, ct);
        }

        if (row.BillingInterval == BillingInterval.Yearly)
            return await CancelYearlyOnPokAsync(command, billed, ct);
        if (row.CancelAtPeriodEnd)
            throw new ConflictException(PokBilledSubscription.AlreadyEnding(row.CurrentPeriodEnd));

        CancellationQuote current = CancellationQuotes.BuildPokMonthly(row.CurrentPeriodEnd);
        if (!CancellationQuotes.Matches(current.Response, command.ConfirmedQuote))
        {
            logger.LogInformation(
                "Cancellation refused for studio {StudioId}: the confirmed quote no longer matches.", command.StudioId);
            throw new CancellationQuoteChangedException();
        }

        await pokCancellation.CancelAsync(billed, atPeriodEnd: true, nameof(CancelMySubscriptionHandler), ct);

        command.ScheduledOnPok = true;
        command.ComputedRefundAmount = 0m;
        command.ComputedMonthsUsed = null;

        Subscription after = await db.Subscriptions.AsNoTracking()
            .FirstAsync(s => s.StudioId == command.StudioId, ct);
        return CreateSubscriptionHandler.Map(after);
    }

    /// <summary>
    /// W1 S4d (D21, dormant behind Billing:FirstMonthRefund:Enabled): cancelling during the first paid period. The quote
    /// (the first charge in full) is rebuilt and compared before POK is called; POK cancels at once, the sync moves the
    /// studio to Free, and the refund is recorded as owed by bank transfer with Rule FirstMonth. Once per studio: the
    /// eligibility check is studio wide, and the refund's unique charge index makes a concurrent second cancel find it
    /// already recorded. Audited as SubscriptionCancelledByOwner: the contract ends now.
    /// </summary>
    private async Task<SubscriptionResponse> CancelFirstMonthOnPokAsync(
        CancelMySubscriptionCommand command, PokBilledSubscription billed, SubscriptionInvoicePayment first,
        CancellationToken ct)
    {
        Subscription row = billed.Subscription;
        DateTime now = clock.GetUtcNow().UtcDateTime;
        CancellationQuote current = CancellationQuotes.BuildPokFirstMonth(row.BillingInterval, first, now);
        if (!CancellationQuotes.Matches(current.Response, command.ConfirmedQuote))
        {
            logger.LogInformation(
                "Cancellation refused for studio {StudioId}: the confirmed quote no longer matches.", command.StudioId);
            throw new CancellationQuoteChangedException();
        }

        await pokCancellation.CancelAsync(billed, atPeriodEnd: false, nameof(CancelMySubscriptionHandler), ct);
        await pokCancellation.RecordOwedRefundAsync(
            new OwedRefund(row.Id, row.StudioId, first, first.AmountPaid, 0, first.MonthlyReferencePrice ?? 0m,
                RefundRule.FirstMonth, currentUser.UserId, AdminReason: null),
            now, ct);

        command.ComputedRefundAmount = first.AmountPaid;
        command.ComputedMonthsUsed = null;

        Subscription after = await db.Subscriptions.AsNoTracking()
            .FirstAsync(s => s.StudioId == command.StudioId, ct);
        return CreateSubscriptionHandler.Map(after);
    }

    /// <summary>
    /// W1 S4b (S4-2): a yearly POK card plan ends now. The formula quote is rebuilt and compared before POK is called;
    /// then POK cancels at once (it refunds nothing), the sync moves the studio to Free, and the formula refund is recorded
    /// as owed by bank transfer, with an email repeating the amount (Terms §8(f)-(g)). Audited as
    /// SubscriptionCancelledByOwner: the contract ends now.
    /// </summary>
    private async Task<SubscriptionResponse> CancelYearlyOnPokAsync(
        CancelMySubscriptionCommand command, PokBilledSubscription billed, CancellationToken ct)
    {
        Subscription row = billed.Subscription;
        DateTime now = clock.GetUtcNow().UtcDateTime;
        SubscriptionInvoicePayment? charge = await CancellationQuotes.LatestPokChargeAsync(db, row.Id, ct);
        CancellationQuote current = CancellationQuotes.BuildPokYearly(charge, now)
            ?? throw new ConflictException(PokBilledSubscription.RefundCannotBeWorkedOut);
        if (!CancellationQuotes.Matches(current.Response, command.ConfirmedQuote))
        {
            logger.LogInformation(
                "Cancellation refused for studio {StudioId}: the confirmed quote no longer matches.", command.StudioId);
            throw new CancellationQuoteChangedException();
        }

        await pokCancellation.CancelAsync(billed, atPeriodEnd: false, nameof(CancelMySubscriptionHandler), ct);

        YearlyRefundQuote quote = current.Yearly!;
        await pokCancellation.RecordOwedRefundAsync(
            new OwedRefund(row.Id, row.StudioId, current.Invoice!, quote.RefundAmount, quote.MonthsUsed,
                quote.MonthlyReferencePrice, RefundRule.YearlyFormula, currentUser.UserId, AdminReason: null),
            now, ct);

        command.ComputedRefundAmount = quote.RefundAmount;
        command.ComputedMonthsUsed = quote.MonthsUsed;

        Subscription after = await db.Subscriptions.AsNoTracking()
            .FirstAsync(s => s.StudioId == command.StudioId, ct);
        return CreateSubscriptionHandler.Map(after);
    }
}

public class CancelMySubscriptionValidator : AbstractValidator<CancelMySubscriptionCommand>
{
    public CancelMySubscriptionValidator()
    {
        RuleFor(x => x.StudioId).NotEmpty();
        RuleFor(x => x.ConfirmedQuote).NotNull()
            .WithMessage("Confirm the cancellation quote you were shown.");
        When(x => x.ConfirmedQuote is not null, () =>
        {
            RuleFor(x => x.ConfirmedQuote.BillingInterval).Must(i => i is "Monthly" or "Yearly")
                .WithMessage("The confirmed quote's billing interval must be Monthly or Yearly.");
            RuleFor(x => x.ConfirmedQuote.RefundAmount).GreaterThanOrEqualTo(0m);
            RuleFor(x => x.ConfirmedQuote.MonthsUsed).GreaterThan(0).When(x => x.ConfirmedQuote.MonthsUsed is not null);
            RuleFor(x => x.ConfirmedQuote.AmountPaid).GreaterThanOrEqualTo(0m).When(x => x.ConfirmedQuote.AmountPaid is not null);
        });
    }
}

public record KeepMySubscriptionCommand(Guid StudioId) : IRequest<SubscriptionResponse>;

/// <summary>Reverses a not-yet-effective scheduled cancellation ("Keep my plan" on a Monthly
/// subscription that's set to cancel at period end). Not IAuditableCommand — reversing a
/// not-yet-effective cancellation isn't the trust-sensitive event; CancelPlanChangeCommand
/// (the existing "undo a scheduled downgrade" command) isn't audited either, matching
/// precedent.</summary>
public class KeepMySubscriptionHandler(
    IAppDbContext db,
    IStripeBillingService billing,
    ILogger<KeepMySubscriptionHandler> logger)
    : IRequestHandler<KeepMySubscriptionCommand, SubscriptionResponse>
{
    public async Task<SubscriptionResponse> Handle(KeepMySubscriptionCommand command, CancellationToken ct)
    {
        Subscription subscription = await db.Subscriptions
            .FirstOrDefaultAsync(s => s.StudioId == command.StudioId, ct)
            ?? throw new NotFoundException(nameof(Subscription), command.StudioId);

        if (!subscription.CancelAtPeriodEnd)
            throw new BusinessRuleViolationException("This subscription is not scheduled to cancel.");

        // W1 S4a: POK has no undo for a scheduled cancel, so a POK card plan set to end can't be kept; clearing the flag
        // here would leave POK ending it anyway. A deliberate divergence from Stripe-era "Keep my plan" (provider limit).
        if ((await PokBilledSubscription.LoadAsync(db, command.StudioId, ct)).BilledOnPok)
            throw new ConflictException(PokBilledSubscription.CannotRestartEnding(subscription.CurrentPeriodEnd));

        if (subscription.StripeSubscriptionId is not null)
            await billing.UndoScheduledCancellationAsync(subscription.StripeSubscriptionId, ct);

        subscription.CancelAtPeriodEnd = false;
        await db.SaveChangesAsync(ct);

        logger.LogInformation(
            "Scheduled cancellation reversed for studio {@StudioId}", subscription.StudioId);

        return CreateSubscriptionHandler.Map(subscription);
    }
}

public class KeepMySubscriptionValidator : AbstractValidator<KeepMySubscriptionCommand>
{
    public KeepMySubscriptionValidator()
    {
        RuleFor(x => x.StudioId).NotEmpty();
    }
}
