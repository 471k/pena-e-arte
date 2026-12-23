using FluentValidation;
using FluentValidation.Results;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Billing.BillingDetails;
using Pena_e_Arte.Application.Billing.PokSubscriptions;
using Pena_e_Arte.Application.Billing.Validators;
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

// Plan navigation set explicitly for change-tracker consistency. Note: SubscriptionResponse
// (returned by CreateSubscriptionHandler.Map) does not carry PlanName, so this does not affect
// the immediate return value — the "no plan" display case is a real data state (Subscription.PlanId
// pointing at a deleted/missing Plan) handled by GetPlatformSubscriptionsQuery + the list page fallback.
// RUN17 (D1): BillingDetails is what the admin entered or confirmed for the tax invoice (null: keep what is stored). A paid
// plan needs complete details, stored or given here (BillingDetailsRequiredException otherwise).
// RUN18 add-on (CASH-INVOICE-TIMING, D1): PaymentMethod is how the studio paid ("Cash" or "BankTransfer"), required for a
// paid plan and kept on the activation's ledger row: it sets the invoice deadline (cash at once, transfer 72 hours).
// CASH-PLANS (23 Dec 2026): it also records the next month's payment of a studio already on a cash plan, and puts a studio
// on Free or in its trial on one. ExpectedPeriodEnd is the period end the form showed (null: the studio had no
// subscription). It is what makes a double click, or two tabs, record one month and not two.
public record ActivateSubscriptionManuallyCommand(
    Guid StudioId,
    Guid PlanId,
    string? Note,
    UpdateBillingDetailsRequest? BillingDetails = null,
    string? PaymentMethod = null,
    DateTime? ExpectedPeriodEnd = null)
    : IRequest<SubscriptionResponse>, IAuditableCommand
{
    public string AuditAction => AuditActions.SubscriptionActivatedManually;
    public string AuditTargetType => AuditTargetTypes.Subscription;
    public Guid AuditTargetId => StudioId;
    public Guid? AuditStudioId => StudioId;

    // Set by the handler for the audit entry (see CancelMySubscriptionCommand): was it the next month of the same plan,
    // and through when the studio has paid now.
    public bool? RecordedRenewal { get; set; }
    public DateTime? RecordedPeriodEnd { get; set; }
}

public class ActivateSubscriptionManuallyHandler(
    IAppDbContext db,
    IPersonalNumberProtector protector,
    TimeProvider clock,
    ILogger<ActivateSubscriptionManuallyHandler> logger)
    : IRequestHandler<ActivateSubscriptionManuallyCommand, SubscriptionResponse>
{
    public const string PlanChangedMessage = "This studio's plan changed while the form was open. Check it, then try again.";
    public const string PaysByCardMessage =
        "This studio pays by card through POK. Cancel that plan first, then record the payment.";
    public const string CardChargeOpenMessage =
        "This studio's saved card is being charged for its next plan. Record the payment once that has ended.";

    public async Task<SubscriptionResponse> Handle(
        ActivateSubscriptionManuallyCommand command, CancellationToken ct)
    {
        // Everything below runs under the studio's subscription lock, and the row is read after it is taken: a second
        // request waits here and then sees the period end the first one wrote.
        await using IBookingClaim claim = await db.ClaimSubscriptionAsync(command.StudioId, ct);

        Studio studio = await db.Studios
            .IgnoreQueryFilters()
            .Include(s => s.Subscription)
            .FirstOrDefaultAsync(s => s.Id == command.StudioId, ct)
            ?? throw new NotFoundException(nameof(Studio), command.StudioId);

        if (studio.Subscription?.CurrentPeriodEnd != command.ExpectedPeriodEnd)
            throw new ConflictException(PlanChangedMessage);
        string? billedBy = await RequireNoCardPlanAsync(studio.Subscription, ct);

        Plan plan = await db.Plans
            .Include(p => p.Prices)
            .FirstOrDefaultAsync(p => p.Id == command.PlanId, ct)
            ?? throw new NotFoundException(nameof(Plan), command.PlanId);

        PlanPrice? monthlyPrice = plan.Prices.FirstOrDefault(pp => pp.Interval == BillingInterval.Monthly);

        DateTime now = clock.GetUtcNow().UtcDateTime;

        // RUN17 (D1): the details the admin entered replace the stored ones; a paid plan needs complete details either way.
        // IgnoreQueryFilters approved: usage #64, the admin has no tenant; this one studio's row, by its id. See architecture.md.
        StudioBillingDetails? billingDetails = await db.StudioBillingDetails.IgnoreQueryFilters()
            .FirstOrDefaultAsync(d => d.StudioId == studio.Id && d.DeletedAt == null, ct);
        if (command.BillingDetails is not null)
        {
            if (billingDetails is null)
            {
                billingDetails = new StudioBillingDetails { StudioId = studio.Id };
                db.StudioBillingDetails.Add(billingDetails);
            }

            BillingDetailsRules.Apply(billingDetails, command.BillingDetails, protector, now);
        }

        bool isPaidPlan = (monthlyPrice?.Price ?? 0m) > 0m;
        if (isPaidPlan && billingDetails is not { IsComplete: true })
            throw new BillingDetailsRequiredException(BillingDetailsRequiredException.AdminMessage);

        // The validator checks the value's shape; whether one is needed depends on the plan's price, known only here.
        ManualPaymentMethod? paymentMethod = ActivateSubscriptionManuallyValidator.ParsePaymentMethod(command.PaymentMethod);
        if (isPaidPlan && paymentMethod is null)
            throw new ValidationException([new ValidationFailure(
                nameof(ActivateSubscriptionManuallyCommand.PaymentMethod), ActivateSubscriptionManuallyValidator.PaymentMethodRequired)]);

        ManualPaymentPeriod.Month month = ManualPaymentPeriod.For(studio.Subscription, billedBy, plan.Id, isPaidPlan, now);
        bool isNewSubscriptionRow = studio.Subscription is null;
        MrrAmount mrrBefore = studio.Subscription is null
            ? MrrAmount.None
            : RevenueEventRecorder.MrrBeforeActivation(studio.Subscription);

        if (studio.Subscription is null)
        {
            studio.Subscription = new Subscription
            {
                StudioId = studio.Id,
                PlanId = plan.Id,
                Plan = plan,
                Status = SubscriptionStatus.Active,
                BillingInterval = BillingInterval.Monthly, // cash-billed studios are always Monthly-equivalent
                CurrentPeriodEnd = month.End,
                BilledUnitAmount = monthlyPrice?.Price ?? 0m,
                BilledQuantity = 1,
                BilledCurrency = MrrRules.PlatformCurrency,
            };
            db.Subscriptions.Add(studio.Subscription);
        }
        else
        {
            studio.Subscription.PlanId = plan.Id;
            studio.Subscription.Plan = plan;
            studio.Subscription.Status = SubscriptionStatus.Active;
            studio.Subscription.BillingInterval = BillingInterval.Monthly;
            studio.Subscription.CurrentPeriodEnd = month.End;
            studio.Subscription.TrialExpiresAt = null;
            studio.Subscription.BilledUnitAmount = monthlyPrice?.Price ?? 0m;
            studio.Subscription.BilledQuantity = 1;
            studio.Subscription.BilledCurrency = MrrRules.PlatformCurrency;
            // W5: a recorded payment starts a paid month, so an owner's earlier period-end cancel (now kept
            // on cash rows) no longer applies: left set, SubscriptionLifecycleSweepJob would move the studio to Free
            // at the end of the period it just paid for. A pending plan change doesn't apply to a cash row.
            studio.Subscription.CancelAtPeriodEnd = false;
            studio.Subscription.PendingPlanId = null;
            studio.Subscription.PendingBillingInterval = null;
        }

        // A Subscription row that didn't exist a moment ago cannot have prior ledger rows. A payment always has its row,
        // also when the price stays the same: the tax invoice under "Invoices to issue" is made from it. The two amounts
        // are equal then, so no MRR figure moves.
        await RevenueEventRecorder.RecordActivationAsync(
            db, studio.Subscription, mrrBefore, MrrRules.Billed(studio.Subscription),
            nameof(ActivateSubscriptionManuallyHandler), now, ct, knownNew: isNewSubscriptionRow,
            paymentMethod: isPaidPlan ? paymentMethod : null, recordWhenUnchanged: isPaidPlan);

        // Note is deliberately not logged — free text could contain PII (Rule #3).
        logger.LogInformation(
            "Subscription manually activated for studio {@StudioId} on plan {@PlanId}, paid by {PaymentMethod}, next month of the same plan {Renewal}, paid through {PeriodEnd}",
            studio.Id, plan.Id, paymentMethod?.ToString() ?? "none (free plan)", month.IsRenewal, month.End);

        await db.SaveChangesAsync(ct);
        await claim.CommitAsync(ct);

        command.RecordedRenewal = month.IsRenewal;
        command.RecordedPeriodEnd = month.End;
        return CreateSubscriptionHandler.Map(studio.Subscription) with { Renewal = month.IsRenewal };
    }

    /// <summary>
    /// Refuses a studio that pays by card, and returns who bills it otherwise. A payment recorded beside a running POK
    /// plan would set a cash month while POK goes on charging the card. An open checkout that nobody paid is no card plan.
    /// <para>The second refusal is the days around a period end when the saved card pays for the next plan: the POK plan
    /// is over by then, so the row reads as paid by hand, but closing that charge moves the studio to Free
    /// (<see cref="PokPeriodEndCharger"/>), the month just paid for included.</para>
    /// </summary>
    private async Task<string?> RequireNoCardPlanAsync(Subscription? current, CancellationToken ct)
    {
        if (current is null)
            return null;

        PokSubscriptionPlan? pokPlan = current.PokSubscriptionPlanId is { } pokPlanId
            ? await db.PokSubscriptionPlans.AsNoTracking().FirstOrDefaultAsync(p => p.Id == pokPlanId, ct)
            : null;
        string? billedBy = PokSubscriptionStates.BilledBy(current, pokPlan);
        if (billedBy == nameof(BillingProvider.Pok))
            throw new BusinessRuleViolationException(PaysByCardMessage);

        bool cardChargeOpen = await db.PokPeriodEndCharges.AsNoTracking()
            .AnyAsync(c => c.StudioId == current.StudioId
                && (c.Status == PokPeriodEndChargeStatus.Scheduled || c.Status == PokPeriodEndChargeStatus.Retrying), ct);
        return cardChargeOpen ? throw new BusinessRuleViolationException(CardChargeOpenMessage) : billedBy;
    }
}
