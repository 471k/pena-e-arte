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
/// POST /api/v1/billing/subscription/pok-card (OwnerOnly, W1 S3 R12; 404 unless <c>Billing:Provider = Pok</c>). Starts a
/// card change on the caller's POK subscription and returns POK's page for the new card. Allowed while the studio pays
/// by card through POK (Active or PastDue); otherwise 409. POK sends <c>subscription.card_updated</c> afterwards, which
/// is logged only: the billing schedule doesn't change.
/// </summary>
public record StartPokCardUpdateCommand : IRequest<PokCardUpdateResponse>;

public class StartPokCardUpdateValidator : AbstractValidator<StartPokCardUpdateCommand>
{
    // No input: the subscription is always the caller's own (ICurrentTenant).
}

public class StartPokCardUpdateHandler(
    IAppDbContext db,
    ICurrentTenant tenant,
    IPokSubscriptionClient pok,
    IBillingProviderSettings settings,
    ILogger<StartPokCardUpdateHandler> logger)
    : IRequestHandler<StartPokCardUpdateCommand, PokCardUpdateResponse>
{
    /// <summary>How long POK keeps the card page usable.</summary>
    public const int CardPageExpiresAfterMinutes = 30;

    public async Task<PokCardUpdateResponse> Handle(StartPokCardUpdateCommand command, CancellationToken ct)
    {
        if (settings.Provider != BillingProvider.Pok)
            throw new NotFoundException("POK card update", "disabled");

        PokBilledSubscription billed = await PokBilledSubscription.LoadAsync(db, tenant.StudioId, ct);
        if (!billed.BilledOnPok)
            throw new ConflictException("There's no card subscription to update. Subscribe to a plan first.");

        PokSubscriptionInfo started = await pok.StartCardUpdateAsync(
            billed.Merchant, billed.PokSubscriptionId, CardPageExpiresAfterMinutes, ct);
        if (string.IsNullOrWhiteSpace(started.ConfirmUrl))
            throw new ServiceUnavailableException("POK didn't return a card page.");

        logger.LogInformation("POK card update started for studio {StudioId}, POK subscription {PokSubscriptionPrefix}",
            tenant.StudioId, PokIds.Prefix(billed.PokSubscriptionId));
        return new PokCardUpdateResponse(started.ConfirmUrl);
    }
}
