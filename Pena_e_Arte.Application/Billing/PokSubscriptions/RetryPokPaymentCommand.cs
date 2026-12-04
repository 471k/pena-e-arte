using FluentValidation;
using MediatR;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Billing.PokSubscriptions;

/// <summary>
/// POST /api/v1/billing/subscription/pok-retry (OwnerOnly, W1 S3 R13; 404 unless <c>Billing:Provider = Pok</c>). Charges
/// the caller's past-due POK subscription now. POK uses up one of its scheduled retries for it (docs, Failed renewals),
/// which the Billing page says before the owner confirms. Allowed only while PastDue on POK; otherwise 409.
/// <para>POK answers 200 whether or not the bank accepted. Its state is then applied at once through
/// <see cref="PokSubscriptionSync"/>, so a paid retry makes the studio Active (Recovered) in this request. The state
/// applied is a fresh GET, not the retry answer: that answer carries only a few fields (no period-end cancel flag),
/// and applying it could clear a scheduled cancellation. The bank's reason is logged as a code, never shown: the owner
/// sees one fixed sentence.</para>
/// </summary>
public record RetryPokPaymentCommand : IRequest<PokRetryPaymentResponse>;

public class RetryPokPaymentValidator : AbstractValidator<RetryPokPaymentCommand>
{
    // No input: the subscription is always the caller's own (ICurrentTenant).
}

public class RetryPokPaymentHandler(
    IAppDbContext db,
    ICurrentTenant tenant,
    IPokSubscriptionClient pok,
    IBillingProviderSettings settings,
    PokSubscriptionSync sync,
    ILogger<RetryPokPaymentHandler> logger)
    : IRequestHandler<RetryPokPaymentCommand, PokRetryPaymentResponse>
{
    public const string DeclinedMessage = "The bank declined the payment.";

    public async Task<PokRetryPaymentResponse> Handle(RetryPokPaymentCommand command, CancellationToken ct)
    {
        if (settings.Provider != BillingProvider.Pok)
            throw new NotFoundException("POK payment retry", "disabled");

        PokBilledSubscription billed = await PokBilledSubscription.LoadAsync(db, tenant.StudioId, ct);
        if (!billed.BilledOnPok || billed.Subscription.Status != SubscriptionStatus.PastDue)
            throw new ConflictException("Your subscription payment isn't overdue, so there's nothing to retry.");

        PokRetryChargeResult retry;
        try
        {
            retry = await pok.RetryChargeAsync(billed.Merchant, billed.PokSubscriptionId, ct);
        }
        catch (PokSubscriptionRequestRejectedException rejected) when (rejected.HttpStatus == 409)
        {
            logger.LogWarning("POK refused the retry for studio {StudioId} (409, {ServerStatusCode})",
                tenant.StudioId, rejected.ServerStatusCode);
            throw new ConflictException(rejected.ServerStatusCode == PokSubscriptionRequestRejectedException.ChargeInProgress
                ? "A payment attempt is already running. Please try again in a few minutes."
                : "POK says this payment can't be retried right now. Refresh the page to see the latest status.");
        }

        if (!retry.Charged)
            logger.LogInformation("POK retry for studio {StudioId} declined: {FailureCode}",
                tenant.StudioId, FailureCode(retry.FailureReason));

        PokSubscriptionInfo current = await pok.GetSubscriptionAsync(billed.Merchant, billed.PokSubscriptionId, ct)
            ?? retry.Subscription;
        PokSyncResult applied = await sync.ApplyAsync(
            tenant.StudioId, current, new PokSyncSource(nameof(RetryPokPaymentHandler)), ct);

        SubscriptionStatus status = applied.Outcome == PokSyncOutcome.Recovered
            ? SubscriptionStatus.Active
            : (await PokBilledSubscription.LoadAsync(db, tenant.StudioId, ct)).Subscription.Status;
        return new PokRetryPaymentResponse(retry.Charged, status.ToString(), retry.Charged ? null : DeclinedMessage);
    }

    /// <summary>POK's reason codes look like "INSUFFICIENT_FUND"; anything else (free text) is not logged.</summary>
    public static string FailureCode(string? reason) =>
        reason is { Length: > 0 and <= 64 } && reason.All(c => char.IsAsciiLetterUpper(c) || char.IsAsciiDigit(c) || c == '_')
            ? reason
            : "unrecognised";
}
