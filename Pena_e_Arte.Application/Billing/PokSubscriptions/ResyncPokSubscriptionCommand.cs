using FluentValidation;
using MediatR;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Billing.PokSubscriptions;

/// <summary>
/// POST /api/v1/platform/subscriptions/{studioId}/pok-sync (AdminOnly, W1 S3 Phase 5). Reads the studio's stored POK
/// subscription from POK and applies POK's state (<see cref="PokSubscriptionSync"/>), for when the admin sees a studio
/// that doesn't match POK (a missed event the catch-up hasn't reached, or a stale-check error). Audited; the metadata
/// holds the outcome only. With <c>Billing:Provider = None</c> it is refused before POK is read (W9).
/// <para>Platform scope: <see cref="Domain.Entities.Subscription"/> carries no tenant query filter (no IgnoreQueryFilters).</para>
/// </summary>
public record ResyncPokSubscriptionCommand(Guid StudioId) : IRequest<PokResyncResponse>, IAuditableCommand
{
    public string AuditAction => AuditActions.SubscriptionPokResynced;
    public string AuditTargetType => AuditTargetTypes.Subscription;
    public Guid AuditTargetId => StudioId;
    public Guid? AuditStudioId => StudioId;

    /// <summary>Set by the handler for the audit metadata (AuditLogBehavior reads it after the handler ran).</summary>
    public string? Outcome { get; set; }
}

public class ResyncPokSubscriptionValidator : AbstractValidator<ResyncPokSubscriptionCommand>
{
    public ResyncPokSubscriptionValidator()
    {
        RuleFor(c => c.StudioId).NotEmpty();
    }
}

public class ResyncPokSubscriptionHandler(
    IAppDbContext db,
    IPokSubscriptionClient pok,
    PokSubscriptionSync sync,
    IBillingProviderSettings settings,
    ILogger<ResyncPokSubscriptionHandler> logger)
    : IRequestHandler<ResyncPokSubscriptionCommand, PokResyncResponse>
{
    public const string UnknownToPok = "UnknownToPok";

    public async Task<PokResyncResponse> Handle(ResyncPokSubscriptionCommand command, CancellationToken ct)
    {
        PaidPlans.EnsureAvailable(settings);

        PokBilledSubscription before = await PokBilledSubscription.LoadAsync(db, command.StudioId, ct);
        if (before.Subscription is not { PokSubscriptionId: { } pokId, PokMerchantId: { } merchant })
            throw new ConflictException("This studio has no POK subscription to re-sync.");

        string prefix = PokIds.Prefix(pokId);
        PokSubscriptionInfo? info = await pok.GetSubscriptionAsync(merchant, pokId, ct);
        if (info is null)
        {
            logger.LogWarning("Admin POK re-sync for studio {StudioId}: POK doesn't know {PokSubscriptionPrefix}; nothing changed",
                command.StudioId, prefix);
            command.Outcome = UnknownToPok;
            return new PokResyncResponse(UnknownToPok, null, prefix, before.Subscription.Status.ToString());
        }

        PokSyncResult result = await sync.ApplyAsync(command.StudioId, info, new PokSyncSource("AdminPokResync"), ct);
        command.Outcome = result.Outcome.ToString();

        PokBilledSubscription after = await PokBilledSubscription.LoadAsync(db, command.StudioId, ct);
        return new PokResyncResponse(result.Outcome.ToString(), info.Status, prefix, after.Subscription.Status.ToString());
    }
}
