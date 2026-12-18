using FluentValidation;
using FluentValidation.Results;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Billing.BillingDetails;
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
public record ActivateSubscriptionManuallyCommand(
    Guid StudioId,
    Guid PlanId,
    string? Note,
    UpdateBillingDetailsRequest? BillingDetails = null,
    string? PaymentMethod = null)
    : IRequest<SubscriptionResponse>, IAuditableCommand
{
    public string AuditAction => AuditActions.SubscriptionActivatedManually;
    public string AuditTargetType => AuditTargetTypes.Subscription;
    public Guid AuditTargetId => StudioId;
    public Guid? AuditStudioId => StudioId;
}

public class ActivateSubscriptionManuallyHandler(
    IAppDbContext db,
    IPersonalNumberProtector protector,
    TimeProvider clock,
    ILogger<ActivateSubscriptionManuallyHandler> logger)
    : IRequestHandler<ActivateSubscriptionManuallyCommand, SubscriptionResponse>
{
    public async Task<SubscriptionResponse> Handle(
        ActivateSubscriptionManuallyCommand command, CancellationToken ct)
    {
        Studio studio = await db.Studios
            .IgnoreQueryFilters()
            .Include(s => s.Subscription)
            .FirstOrDefaultAsync(s => s.Id == command.StudioId, ct)
            ?? throw new NotFoundException(nameof(Studio), command.StudioId);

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
                CurrentPeriodEnd = now.AddMonths(1),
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
            studio.Subscription.CurrentPeriodEnd = now.AddMonths(1);
            studio.Subscription.TrialExpiresAt = null;
            studio.Subscription.BilledUnitAmount = monthlyPrice?.Price ?? 0m;
            studio.Subscription.BilledQuantity = 1;
            studio.Subscription.BilledCurrency = MrrRules.PlatformCurrency;
            // W5: a manual activation starts a fresh paid period, so an owner's earlier period-end cancel (now kept
            // on cash rows) no longer applies: left set, SubscriptionLifecycleSweepJob would move the studio to Free
            // at the end of the period it just paid for. A pending plan change doesn't apply to a cash row.
            studio.Subscription.CancelAtPeriodEnd = false;
            studio.Subscription.PendingPlanId = null;
            studio.Subscription.PendingBillingInterval = null;
        }

        // A Subscription row that didn't exist a moment ago cannot have prior ledger rows.
        await RevenueEventRecorder.RecordActivationAsync(
            db, studio.Subscription, mrrBefore, MrrRules.Billed(studio.Subscription),
            nameof(ActivateSubscriptionManuallyHandler), now, ct, knownNew: isNewSubscriptionRow,
            paymentMethod: isPaidPlan ? paymentMethod : null);

        // Note is deliberately not logged — free text could contain PII (Rule #3).
        logger.LogInformation(
            "Subscription manually activated for studio {@StudioId} on plan {@PlanId}, paid by {PaymentMethod}",
            studio.Id, plan.Id, paymentMethod?.ToString() ?? "none (free plan)");

        await db.SaveChangesAsync(ct);
        return CreateSubscriptionHandler.Map(studio.Subscription);
    }
}
