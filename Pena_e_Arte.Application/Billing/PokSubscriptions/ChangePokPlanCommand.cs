using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Billing.BillingDetails;
using Pena_e_Arte.Application.Billing.Commands;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Billing.PokSubscriptions;

/// <summary>
/// POST /api/v1/billing/subscription/pok-change (OwnerOnly, W1 S4c): changes the studio's POK card plan, with the quote the
/// owner confirmed. The quote is rebuilt first and must match (409 otherwise, before POK is called).
/// <list type="bullet">
/// <item><b>Upgrade</b> (D15): a new POK subscription for the new plan is created and its checkout page returned. Nothing
/// else changes now: the switch, the refund owed and the old subscription's cancel happen once the new one is paid
/// (<see cref="PokUpgradeCompletion"/>). An abandoned checkout changes nothing. A previous open upgrade checkout is
/// cancelled on POK first, so only one can ever be paid.</item>
/// <item><b>Downgrade</b> (S4-4): POK cancels the current subscription at the period end, and the new plan is stored as
/// pending in the same change (<see cref="PokCancellation.CancelAsync"/>). At the period end the studio moves to Free,
/// and Billing offers the new plan to confirm with a card (POK can't charge a saved card for a new plan: a benchmark
/// gap, flagged).</item>
/// </list>
/// <para>S4-auto: while <see cref="ISavedCardPlanChange"/> is on, an upgrade goes through
/// <see cref="PokSavedCardUpgrade"/> instead (the saved card is charged when the owner confirmed that wording; POK's
/// checkout page otherwise or on failure). Off, the default: exactly the upgrade described above.</para>
/// Audited (money): the action says which; metadata = kind, new price and refund only (plus the saved-card result).
/// </summary>
public record ChangePokPlanCommand(Guid StudioId, ChangePokPlanRequest Request)
    : IRequest<PokPlanChangeResponse>, IAuditableCommand
{
    public string AuditAction => Request.Kind.Equals(nameof(PokPlanChangeKind.Downgrade), StringComparison.OrdinalIgnoreCase)
        ? AuditActions.SubscriptionDowngradeScheduledOnPok
        : AuditActions.SubscriptionUpgradeStartedOnPok;
    public string AuditTargetType => AuditTargetTypes.Subscription;
    public Guid AuditTargetId => StudioId;
    public Guid? AuditStudioId => StudioId;

    /// <summary>S4-auto: "charged" or "failed" when the saved card was asked for, set by the handler for the audit
    /// metadata (AuditLogBehavior reads it after the handler ran); null otherwise.</summary>
    public string? SavedCardResult { get; set; }
}

public class ChangePokPlanValidator : AbstractValidator<ChangePokPlanCommand>
{
    public ChangePokPlanValidator()
    {
        RuleFor(c => c.Request.PlanId).NotEmpty();
        RuleFor(c => c.Request.BillingInterval)
            .Must(PokPlanChangeTarget.IsInterval).WithMessage("Billing interval must be Monthly or Yearly.");
        RuleFor(c => c.Request.Kind)
            .Must(k => Enum.TryParse(k, ignoreCase: true, out PokPlanChangeKind _) && !int.TryParse(k, out int _))
            .WithMessage("Kind must be Upgrade or Downgrade.");
        RuleFor(c => c.Request.NewPrice).GreaterThan(0m);
        RuleFor(c => c.Request.RefundAmount).GreaterThanOrEqualTo(0m);
    }
}

public class ChangePokPlanHandler(
    IAppDbContext db,
    ICurrentUser currentUser,
    IPokSubscriptionClient pok,
    IBillingProviderSettings settings,
    ILaunchOffer launchOffer,
    PokCancellation cancellation,
    TimeProvider clock,
    ILogger<ChangePokPlanHandler> logger,
    ISavedCardPlanChange savedCard,
    PokSavedCardUpgrade savedCardUpgrade)
    : IRequestHandler<ChangePokPlanCommand, PokPlanChangeResponse>
{
    public const string Source = "OwnerPlanChange";

    public async Task<PokPlanChangeResponse> Handle(ChangePokPlanCommand command, CancellationToken ct)
    {
        PokPlanChangeTarget target = await PokPlanChangeTarget.LoadAsync(db, settings, command.StudioId, ct);
        // RUN17 (D1): an upgrade charges now and a downgrade at the period end; both need the invoice details.
        await BillingDetailsGate.EnsureCompleteAsync(db, command.StudioId, ct);
        DateTime now = clock.GetUtcNow().UtcDateTime;
        BillingInterval interval = Enum.Parse<BillingInterval>(command.Request.BillingInterval, ignoreCase: true);
        PokPlanChangeQuote quote = await PokPlanChanges.BuildAsync(
            db, target.Billed.Subscription, target.Merchant, target.Currency, command.Request.PlanId, interval,
            launchOffer.IsOpen(now), now, ct);
        if (!PokPlanChanges.Matches(quote, command.Request))
            throw new ConflictException(PokPlanChanges.QuoteChanged);

        if (quote.Kind == PokPlanChangeKind.Downgrade)
        {
            // S4-auto: only when the switch is on AND the owner confirmed the saved-card wording of the quote.
            bool automatic = command.Request.SavedCardCharge == true
                && PokPeriodEndCharger.Applies(savedCard.Enabled, target.Billed.Merchant, quote.PlanRow);
            PokPlanChangeResponse scheduled = await ScheduleDowngradeAsync(
                target, command.Request.PlanId, interval, ct, automatic ? quote.PlanRow : null);
            if (automatic)
                command.SavedCardResult = PokSavedCardUpgrade.ScheduledForPeriodEnd;
            return scheduled;
        }
        if (!savedCard.Enabled)
            return await StartUpgradeAsync(target, quote, now, ct);

        // S4-auto: the same checks again under the studio's lock, then the saved card or POK's page.
        PokPlanChangeResponse response = await savedCardUpgrade.StartAsync(command.StudioId, command.Request, currentUser.UserId, ct);
        command.SavedCardResult = response.SavedCard;
        return response;
    }

    /// <param name="chargeAtPeriodEnd">S4-auto: the POK plan row the saved card pays at the period end; null (always,
    /// while the switch is off) = the downgrade exactly as before.</param>
    private async Task<PokPlanChangeResponse> ScheduleDowngradeAsync(
        PokPlanChangeTarget target, Guid planId, BillingInterval interval, CancellationToken ct,
        PokSubscriptionPlan? chargeAtPeriodEnd = null)
    {
        PokChargeNotice? notice = chargeAtPeriodEnd is null
            ? null
            : new PokChargeNotice(PokPeriodEndChargeKind.Downgrade, chargeAtPeriodEnd.Amount, chargeAtPeriodEnd.Currency, true);
        await cancellation.CancelAsync(target.Billed, atPeriodEnd: true, Source, ct, new PokScheduledChange(planId, interval, notice));
        Subscription after = await db.Subscriptions.AsNoTracking()
            .FirstAsync(s => s.StudioId == target.Billed.Subscription.StudioId, ct);
        if (chargeAtPeriodEnd is not null && after.CancelAtPeriodEnd && after.PendingPlanId == planId
            && after.PokSubscriptionId == target.Billed.PokSubscriptionId)
        {
            // What the owner confirmed (the plan row and its price) and whose saved card pays: this studio's own
            // current subscription, from its row. One scheduled charge per studio.
            DateTime now = clock.GetUtcNow().UtcDateTime;
            List<PokPeriodEndCharge> earlier = await db.PokPeriodEndCharges
                .Where(c => c.StudioId == after.StudioId && c.Status == PokPeriodEndChargeStatus.Scheduled).ToListAsync(ct);
            foreach (PokPeriodEndCharge old in earlier)
            {
                old.Status = PokPeriodEndChargeStatus.Superseded;
                old.Outcome = "Rescheduled";
                old.ClosedAt = now;
            }

            db.PokPeriodEndCharges.Add(new PokPeriodEndCharge
            {
                SubscriptionId = after.Id,
                StudioId = after.StudioId,
                Kind = PokPeriodEndChargeKind.Downgrade,
                PokMerchantId = target.Billed.Merchant,
                SourcePokSubscriptionId = target.Billed.PokSubscriptionId,
                PokSubscriptionPlanId = chargeAtPeriodEnd.Id,
                Amount = chargeAtPeriodEnd.Amount,
                Currency = chargeAtPeriodEnd.Currency,
                DueAt = after.CurrentPeriodEnd,
                RequestedByUserId = currentUser.UserId,
                CreatedAt = now,
            });
            await db.SaveChangesAsync(ct);
            logger.LogInformation("POK downgrade of studio {StudioId}: the saved card is charged at the period end {DueAt:o}", after.StudioId, after.CurrentPeriodEnd);
        }

        logger.LogInformation("POK downgrade scheduled for studio {StudioId}, subscription {SubscriptionId}: pending plan {PlanId} ({Interval}) from the period end",
            after.StudioId, after.Id, planId, interval);
        return new PokPlanChangeResponse(nameof(PokPlanChangeKind.Downgrade), null, CreateSubscriptionHandler.Map(after));
    }

    private async Task<PokPlanChangeResponse> StartUpgradeAsync(
        PokPlanChangeTarget target, PokPlanChangeQuote quote, DateTime now, CancellationToken ct)
    {
        Subscription subscription = target.Billed.Subscription;
        await CloseOpenUpgradeAsync(subscription.StudioId, ct);

        PokSubscriptionInfo created = await pok.CreateSubscriptionAsync(
            target.Merchant, quote.PlanRow.PokPlanId, subscription.StudioId.ToString(),
            CreatePokSubscriptionCheckoutHandler.CheckoutExpiresAfterMinutes, ct);
        if (string.IsNullOrWhiteSpace(created.ConfirmUrl))
            throw new ServiceUnavailableException("POK didn't return a checkout page.");

        PokUpgradeRefund refund = quote.Refund!;
        PokUpgrade upgrade = new()
        {
            SubscriptionId = subscription.Id,
            StudioId = subscription.StudioId,
            PokMerchantId = target.Merchant,
            PokSubscriptionId = created.Id,
            PokSubscriptionPlanId = quote.PlanRow.Id,
            ReplacedPokMerchantId = target.Billed.Merchant,
            ReplacedPokSubscriptionId = target.Billed.PokSubscriptionId,
            RefundChargeId = refund.Charge.Id,
            RefundAmount = refund.Amount,
            RefundCurrency = refund.Charge.Currency,
            RefundRule = refund.Rule,
            MonthsUsed = refund.MonthsUsed,
            MonthlyReferencePrice = refund.MonthlyReferencePrice,
            RequestedByUserId = currentUser.UserId,
            CreatedAt = now,
        };
        db.PokUpgrades.Add(upgrade);
        await db.SaveChangesAsync(ct);

        logger.LogInformation("POK upgrade {UpgradeId} started for studio {StudioId}: checkout {PokSubscriptionPrefix}, plan kind {PlanKind}",
            upgrade.Id, subscription.StudioId, PokIds.Prefix(created.Id),
            quote.PlanRow.IsLaunchOffer ? CreatePokSubscriptionCheckoutHandler.PlanKindLaunchOffer : CreatePokSubscriptionCheckoutHandler.PlanKindStandard);
        return new PokPlanChangeResponse(nameof(PokPlanChangeKind.Upgrade), created.ConfirmUrl, null);
    }

    /// <summary>At most one open upgrade per studio: a still-pending checkout is cancelled on POK (refused if POK won't);
    /// one POK already reports paid means the switch is in flight, so a second is never started.</summary>
    private async Task CloseOpenUpgradeAsync(Guid studioId, CancellationToken ct)
    {
        PokUpgrade? open = await db.PokUpgrades
            .FirstOrDefaultAsync(u => u.StudioId == studioId && u.Status == PokUpgradeStatus.Open, ct);
        if (open is null)
            return;

        PokSubscriptionInfo? existing = await pok.GetSubscriptionAsync(open.PokMerchantId, open.PokSubscriptionId, ct);
        if (existing?.Status is PokSubscriptionSync.Active or PokSubscriptionSync.PastDueStatus)
            throw new BusinessRuleViolationException("We're still confirming your last payment. Please refresh the Billing page in a minute.");

        if (existing?.Status == PokSubscriptionSync.Pending)
        {
            try
            {
                await pok.CancelSubscriptionAsync(open.PokMerchantId, open.PokSubscriptionId, atPeriodEnd: false, ct);
            }
            catch (PokSubscriptionRequestRejectedException)
            {
                logger.LogWarning("POK refused to cancel the open upgrade checkout {PokSubscriptionPrefix} of studio {StudioId}",
                    PokIds.Prefix(open.PokSubscriptionId), studioId);
                throw new BusinessRuleViolationException(
                    $"You already have an open checkout for another plan. Finish it, or wait {CreatePokSubscriptionCheckoutHandler.CheckoutExpiresAfterMinutes} minutes for it to expire, then try again.");
            }
        }

        open.Status = PokUpgradeStatus.Abandoned;
        await db.SaveChangesAsync(ct);
    }
}
