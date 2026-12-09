using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Billing.Commands;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Domain.Money;

namespace Pena_e_Arte.Application.Billing.PokSubscriptions;

/// <summary>
/// S4-auto: an upgrade of a POK card plan while <see cref="ISavedCardPlanChange"/> is on. When the owner confirmed the
/// saved-card wording, the new POK subscription is started on the card POK saved for the studio's current subscription
/// (<see cref="IPokSubscriptionClient.ConfirmWithSavedCardAsync"/>), with no checkout page; then the existing completion
/// runs (<see cref="PokUpgradeCompletion"/>: the switch, the refund owed, the old subscription cancelled). The old
/// subscription is never cancelled before POK reports the new one active.
/// <para><b>One charge or none.</b> Three steps, the first two under the studio's subscription lock
/// (<see cref="IAppDbContext.ClaimSubscriptionAsync"/>), so two clicks, two tabs and the webhook job take turns:</para>
/// <list type="number">
/// <item><b>Open</b>: the quote is rebuilt inside the lock and must still match (a request that waited for another one
/// decides from what that one left). At most one open upgrade per studio; the <see cref="PokUpgrade"/> row is committed
/// before POK is asked to charge, so if the pod dies during the charge the webhook job still finds it and completes.</item>
/// <item><b>Charge</b>: the row is read again (replaced by another request: 409, POK is not called) and the studio's own
/// current POK subscription is read again as the card's source. The lock is held while POK answers.</item>
/// <item><b>Settle</b>: only "charged" is believed. For every other answer POK's current state decides (ruling R1):
/// active completes; pending is offered as POK's checkout page (the same subscription, so there is never a second
/// payable one); anything else is cancelled and replaced by a fresh checkout.</item>
/// </list>
/// <para>For <see cref="SettleMinutes"/> after an upgrade was opened its pending POK subscription is never cancelled and
/// no other is started: POK may still be working on a confirmation whose answer was lost (docs, 25 Nov 2026: a 409 for
/// five minutes). The same change gets the same checkout page again; another change is refused until then.</para>
/// <para>The payment row is written by the <c>subscription.charged</c> event alone
/// (<see cref="PokChargeRecorder"/>, keyed by POK's charge id), whichever arrives first. Platform scope: no tenant
/// query filter on these tables; every read is by the caller's own studio id. Logs ids only (POK ids by prefix).</para>
/// </summary>
public class PokSavedCardUpgrade(
    IAppDbContext db,
    IPokSubscriptionClient pok,
    IBillingProviderSettings settings,
    ILaunchOffer launchOffer,
    PokUpgradeCompletion upgrades,
    INotificationService notifications,
    TimeProvider clock,
    ILogger<PokSavedCardUpgrade> logger)
{
    /// <summary><c>PokPlanChangeResponse.SavedCard</c>: the saved card paid and the studio is on the new plan.</summary>
    public const string Charged = "charged";

    /// <summary><c>PokPlanChangeResponse.SavedCard</c>: the saved card was not charged; POK's page is offered.</summary>
    public const string Failed = "failed";

    /// <summary>Audit metadata only: a downgrade whose new plan is paid with the saved card at the period end.</summary>
    public const string ScheduledForPeriodEnd = "scheduled";

    /// <summary>How long a freshly opened upgrade's pending POK subscription is left alone (see the class remarks).</summary>
    public const int SettleMinutes = 5;

    public const string StillConfirming =
        "We're still confirming your last payment. Please refresh the Billing page in a minute.";

    public const string StillSettling =
        "Your last plan change is still being confirmed, so nothing was changed. Please try again in a few minutes.";

    public const string Replaced =
        "Another plan change was started for your studio at the same time, so this one was stopped and your card was " +
        "not charged by it. Check the Billing page.";

    public const string CouldNotConfirm =
        "We couldn't confirm the payment with POK. Check the Billing page in a few minutes before you try again.";

    /// <summary>The quote's <c>SavedCardCharge</c>: the switch is on, it is an upgrade, and the new subscription is
    /// created under the merchant that holds the current one (a saved card belongs to its merchant).</summary>
    public static bool Applies(bool enabled, PokPlanChangeKind kind, PokPlanChangeTarget target) =>
        enabled && kind == PokPlanChangeKind.Upgrade
        && string.Equals(target.Merchant, target.Billed.Merchant, StringComparison.Ordinal);

    public async Task<PokPlanChangeResponse> StartAsync(
        Guid studioId, ChangePokPlanRequest request, Guid requestedByUserId, CancellationToken ct)
    {
        Opened opened = await OpenAsync(studioId, request, requestedByUserId, ct);
        if (!opened.UseSavedCard)
            return new PokPlanChangeResponse(nameof(PokPlanChangeKind.Upgrade), opened.ConfirmUrl, null);
        if (opened.Reused)
            return new PokPlanChangeResponse(nameof(PokPlanChangeKind.Upgrade), opened.ConfirmUrl, null, Failed);

        PokSavedCardResult result = await ChargeAsync(studioId, opened);
        return await SettleAsync(studioId, opened, result);
    }

    private sealed record Opened(
        Guid UpgradeId, string Merchant, string PokSubscriptionId, string ConfirmUrl, PokSubscriptionPlan PlanRow,
        bool UseSavedCard, bool Reused);

    // ── 1. open ──────────────────────────────────────────────────────────────────────────────────────────────

    private async Task<Opened> OpenAsync(Guid studioId, ChangePokPlanRequest request, Guid requestedByUserId, CancellationToken ct)
    {
        await using IBookingClaim claim = await db.ClaimSubscriptionAsync(studioId, ct);

        PokPlanChangeTarget target = await PokPlanChangeTarget.LoadAsync(db, settings, studioId, ct);
        DateTime now = clock.GetUtcNow().UtcDateTime;
        BillingInterval interval = Enum.Parse<BillingInterval>(request.BillingInterval, ignoreCase: true);
        PokPlanChangeQuote quote = await PokPlanChanges.BuildAsync(
            db, target.Billed.Subscription, target.Merchant, target.Currency, request.PlanId, interval,
            launchOffer.IsOpen(now), now, ct);
        if (quote.Kind != PokPlanChangeKind.Upgrade || !PokPlanChanges.Matches(quote, request))
            throw new ConflictException(PokPlanChanges.QuoteChanged);

        Subscription subscription = target.Billed.Subscription;
        PokUpgradeRefund refund = quote.Refund!;
        bool useSavedCard = request.SavedCardCharge == true && Applies(true, quote.Kind, target);

        PokUpgrade? open = await db.PokUpgrades
            .FirstOrDefaultAsync(u => u.StudioId == studioId && u.Status == PokUpgradeStatus.Open, ct);
        if (open is not null)
        {
            PokSubscriptionInfo? existing = await pok.GetSubscriptionAsync(open.PokMerchantId, open.PokSubscriptionId, ct);
            if (existing?.Status is PokSubscriptionSync.Active or PokSubscriptionSync.PastDueStatus)
                throw new BusinessRuleViolationException(StillConfirming);

            if (existing?.Status == PokSubscriptionSync.Pending)
            {
                if (open.CreatedAt > now.AddMinutes(-SettleMinutes))
                {
                    bool sameChange = open.PokSubscriptionPlanId == quote.PlanRow.Id
                        && open.RefundChargeId == refund.Charge.Id && open.RefundAmount == refund.Amount;
                    if (!sameChange || string.IsNullOrWhiteSpace(existing.ConfirmUrl))
                        throw new ConflictException(StillSettling);

                    logger.LogInformation("POK upgrade {UpgradeId} of studio {StudioId} is under {SettleMinutes} minutes old: its checkout {PokSubscriptionPrefix} is offered again, no new one and no saved-card charge",
                        open.Id, studioId, SettleMinutes, PokIds.Prefix(open.PokSubscriptionId));
                    return new Opened(open.Id, open.PokMerchantId, open.PokSubscriptionId, existing.ConfirmUrl,
                        quote.PlanRow, useSavedCard, Reused: true);
                }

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
            db.PokUpgrades.Entry(open).State = EntityState.Detached;
        }

        PokSubscriptionInfo created = await pok.CreateSubscriptionAsync(
            target.Merchant, quote.PlanRow.PokPlanId, studioId.ToString(),
            CreatePokSubscriptionCheckoutHandler.CheckoutExpiresAfterMinutes, ct);
        if (string.IsNullOrWhiteSpace(created.ConfirmUrl))
            throw new ServiceUnavailableException("POK didn't return a checkout page.");

        PokUpgrade upgrade = new()
        {
            SubscriptionId = subscription.Id,
            StudioId = studioId,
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
            RequestedByUserId = requestedByUserId,
            CreatedAt = now,
        };
        EntityEntry<PokUpgrade> added = db.PokUpgrades.Add(upgrade);
        await db.SaveChangesAsync(ct);
        await claim.CommitAsync(ct);
        // Not kept tracked: the completion (here or in the webhook job) must read this row from the database, not this copy.
        added.State = EntityState.Detached;

        logger.LogInformation("POK upgrade {UpgradeId} started for studio {StudioId}: new subscription {PokSubscriptionPrefix}, plan kind {PlanKind}, saved card {UseSavedCard}",
            upgrade.Id, studioId, PokIds.Prefix(created.Id),
            quote.PlanRow.IsLaunchOffer ? CreatePokSubscriptionCheckoutHandler.PlanKindLaunchOffer : CreatePokSubscriptionCheckoutHandler.PlanKindStandard,
            useSavedCard);
        return new Opened(upgrade.Id, target.Merchant, created.Id, created.ConfirmUrl, quote.PlanRow, useSavedCard, Reused: false);
    }

    // ── 2. charge ────────────────────────────────────────────────────────────────────────────────────────────

    private async Task<PokSavedCardResult> ChargeAsync(Guid studioId, Opened opened)
    {
        // The request's token is not used from here on: an owner closing the tab must not stop a charge half-way.
        CancellationToken none = CancellationToken.None;
        await using IBookingClaim claim = await db.ClaimSubscriptionAsync(studioId, none);

        PokUpgrade? mine = await db.PokUpgrades.AsNoTracking().FirstOrDefaultAsync(u => u.Id == opened.UpgradeId, none);
        if (mine is not { Status: PokUpgradeStatus.Open })
        {
            logger.LogWarning("POK saved-card upgrade {UpgradeId} of studio {StudioId} is no longer open; POK was not asked to charge",
                opened.UpgradeId, studioId);
            throw new ConflictException(Replaced);
        }

        // The card's source is read now, from this studio's own row: the subscription it pays on at this moment, under
        // the merchant the new one was created under. Never a value from the request, another studio or an earlier read.
        Subscription? row = await db.Subscriptions.AsNoTracking().FirstOrDefaultAsync(s => s.StudioId == studioId, none);
        bool ownCurrent = row is { Status: SubscriptionStatus.Active, PokSubscriptionId: not null }
            && row.PokSubscriptionId == mine.ReplacedPokSubscriptionId
            && row.PokMerchantId == mine.ReplacedPokMerchantId
            && mine.PokMerchantId == mine.ReplacedPokMerchantId;
        if (!ownCurrent)
        {
            logger.LogWarning("POK saved-card upgrade {UpgradeId} of studio {StudioId}: the studio's current POK subscription changed; POK was not asked to charge",
                opened.UpgradeId, studioId);
            return new PokSavedCardResult(PokSavedCardOutcome.CardUnavailable, null);
        }

        PokSavedCardResult result = await pok.ConfirmWithSavedCardAsync(
            mine.PokMerchantId, mine.PokSubscriptionId, row!.PokSubscriptionId!, studioId.ToString(), none);
        await claim.CommitAsync(none);
        return result;
    }

    // ── 3. settle ────────────────────────────────────────────────────────────────────────────────────────────

    private async Task<PokPlanChangeResponse> SettleAsync(Guid studioId, Opened opened, PokSavedCardResult result)
    {
        CancellationToken none = CancellationToken.None;
        string prefix = PokIds.Prefix(opened.PokSubscriptionId);
        logger.LogInformation("POK saved-card upgrade {UpgradeId} of studio {StudioId}, new subscription {PokSubscriptionPrefix}: {Outcome} (HTTP {HttpStatus}, POK status {ServerStatusCode})",
            opened.UpgradeId, studioId, prefix, result.Outcome, result.HttpStatus, result.ServerStatusCode);

        PokSubscriptionInfo? state = result.Outcome == PokSavedCardOutcome.Charged ? result.Subscription : null;
        if (state is null)
        {
            try
            {
                state = await pok.GetSubscriptionAsync(opened.Merchant, opened.PokSubscriptionId, none);
            }
            catch (ServiceUnavailableException)
            {
                state = null;
            }

            if (state is null)
            {
                // Left open on purpose: if the card was charged, the webhook job or the hourly catch-up completes it.
                logger.LogError("POK saved-card upgrade {UpgradeId} of studio {StudioId}: POK's state of {PokSubscriptionPrefix} could not be read after {Outcome}; left open",
                    opened.UpgradeId, studioId, prefix, result.Outcome);
                throw new ServiceUnavailableException(CouldNotConfirm);
            }
        }

        if (state.Status == PokSubscriptionSync.Active)
            return await CompleteAsync(studioId, opened, state);

        if (state.Status == PokSubscriptionSync.Pending)
        {
            // Not charged, and still payable: the same subscription is the checkout, so there is never a second one.
            string confirmUrl = string.IsNullOrWhiteSpace(state.ConfirmUrl) ? opened.ConfirmUrl : state.ConfirmUrl;
            return new PokPlanChangeResponse(nameof(PokPlanChangeKind.Upgrade), confirmUrl, null, Failed);
        }

        return await ReplaceCheckoutAsync(studioId, opened, state);
    }

    private async Task<PokPlanChangeResponse> CompleteAsync(Guid studioId, Opened opened, PokSubscriptionInfo active)
    {
        CancellationToken none = CancellationToken.None;
        PokUpgradeOutcome outcome = await upgrades.CompleteAsync(active, nameof(PokSavedCardUpgrade), none);
        if (outcome is not (PokUpgradeOutcome.Completed or PokUpgradeOutcome.AlreadyCompleted))
        {
            logger.LogError("POK saved-card upgrade {UpgradeId} of studio {StudioId}: POK reports {PokSubscriptionPrefix} active but the completion answered {Outcome}",
                opened.UpgradeId, studioId, PokIds.Prefix(opened.PokSubscriptionId), outcome);
            throw new ServiceUnavailableException(CouldNotConfirm);
        }

        Subscription after = await db.Subscriptions.AsNoTracking().Include(s => s.Studio)
            .FirstAsync(s => s.StudioId == studioId, none);
        await SendChargedEmailAsync(after.Studio, opened.PlanRow);
        return new PokPlanChangeResponse(nameof(PokPlanChangeKind.Upgrade), null, CreateSubscriptionHandler.Map(after), Charged);
    }

    /// <summary>The new subscription is neither active nor payable (its checkout expired, or POK left it in a state the
    /// docs don't name): it is ended on POK if it isn't already, marked abandoned, and a fresh checkout takes its place,
    /// so nothing can be paid later by accident. If POK won't end it, nothing new is started.</summary>
    private async Task<PokPlanChangeResponse> ReplaceCheckoutAsync(Guid studioId, Opened opened, PokSubscriptionInfo state)
    {
        CancellationToken none = CancellationToken.None;
        string prefix = PokIds.Prefix(opened.PokSubscriptionId);
        await using IBookingClaim claim = await db.ClaimSubscriptionAsync(studioId, none);

        PokUpgrade? mine = await db.PokUpgrades.FirstOrDefaultAsync(u => u.Id == opened.UpgradeId, none);
        if (mine is not { Status: PokUpgradeStatus.Open })
            throw new ConflictException(Replaced);

        bool ended = state.Status is PokSubscriptionSync.Canceled or PokSubscriptionSync.Expired or PokSubscriptionSync.Unpaid;
        if (!ended)
        {
            try
            {
                await pok.CancelSubscriptionAsync(opened.Merchant, opened.PokSubscriptionId, atPeriodEnd: false, none);
            }
            catch (ServiceUnavailableException) // a refusal included
            {
                logger.LogError("POK saved-card upgrade {UpgradeId} of studio {StudioId}: {PokSubscriptionPrefix} is {PokStatus} and POK didn't cancel it; left open, no new checkout",
                    opened.UpgradeId, studioId, prefix, state.Status);
                throw new ServiceUnavailableException(CouldNotConfirm);
            }
        }

        PokSubscriptionInfo fresh = await pok.CreateSubscriptionAsync(
            opened.Merchant, opened.PlanRow.PokPlanId, studioId.ToString(),
            CreatePokSubscriptionCheckoutHandler.CheckoutExpiresAfterMinutes, none);
        if (string.IsNullOrWhiteSpace(fresh.ConfirmUrl))
            throw new ServiceUnavailableException("POK didn't return a checkout page.");

        mine.Status = PokUpgradeStatus.Abandoned;
        PokUpgrade replacement = new()
        {
            SubscriptionId = mine.SubscriptionId,
            StudioId = mine.StudioId,
            PokMerchantId = mine.PokMerchantId,
            PokSubscriptionId = fresh.Id,
            PokSubscriptionPlanId = mine.PokSubscriptionPlanId,
            ReplacedPokMerchantId = mine.ReplacedPokMerchantId,
            ReplacedPokSubscriptionId = mine.ReplacedPokSubscriptionId,
            RefundChargeId = mine.RefundChargeId,
            RefundAmount = mine.RefundAmount,
            RefundCurrency = mine.RefundCurrency,
            RefundRule = mine.RefundRule,
            MonthsUsed = mine.MonthsUsed,
            MonthlyReferencePrice = mine.MonthlyReferencePrice,
            RequestedByUserId = mine.RequestedByUserId,
            CreatedAt = clock.GetUtcNow().UtcDateTime,
        };
        db.PokUpgrades.Add(replacement);
        await db.SaveChangesAsync(none);
        await claim.CommitAsync(none);

        logger.LogInformation("POK saved-card upgrade {UpgradeId} of studio {StudioId}: {PokSubscriptionPrefix} was {PokStatus}; replaced by upgrade {NewUpgradeId} with a fresh checkout {NewPokSubscriptionPrefix}",
            opened.UpgradeId, studioId, prefix, state.Status, replacement.Id, PokIds.Prefix(fresh.Id));
        return new PokPlanChangeResponse(nameof(PokPlanChangeKind.Upgrade), fresh.ConfirmUrl, null, Failed);
    }

    /// <summary>No POK page was shown, so this email is the owner's record of the charge. Sent by the request that
    /// confirmed the charge, so at most once; a failure never undoes the change.</summary>
    private async Task SendChargedEmailAsync(Studio studio, PokSubscriptionPlan plan)
    {
        try
        {
            DateTime now = clock.GetUtcNow().UtcDateTime;
            string newPlan = PokBillingEmails.PlanLabel(PokPlanCatalog.TierName(plan.PlanId) ?? "new", plan.BillingInterval);
            await PokBillingEmails.SendAsync(db, notifications, studio,
                PokBillingEmails.SavedCardChargedSubject(newPlan),
                PokBillingEmails.SavedCardChargedBody(studio.Name, newPlan, MoneyText.Format(plan.Amount, plan.Currency),
                    PokBillingEmails.FormatDateIn(now, studio.Timezone)),
                now, logger, "saved-card-charged", CancellationToken.None);
            await db.SaveChangesAsync(CancellationToken.None);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning("POK saved-card upgrade of studio {StudioId}: the confirmation email was not recorded ({ErrorType})",
                studio.Id, ex.GetType().Name);
        }
    }
}
