using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;

namespace Pena_e_Arte.Application.Billing.PokSubscriptions;

/// <summary>
/// W1 S4a (S4-5): tells POK to cancel a suspended studio's card subscription when the suspension couldn't (POK down or
/// refusing). Run only by PokCancelOnSuspensionJob, which Hangfire retries; any exception here means "try again".
/// Skipped when the studio is active again (the admin undid the suspension before POK was told, so the plan simply
/// continues) or no longer billed on POK (a webhook or re-sync got there first). Audited like POK's own events (no user:
/// actor Guid.Empty, role "system-job"), because the pipeline's audit needs a signed-in actor.
/// </summary>
public record CancelPokAfterSuspensionCommand(Guid StudioId) : IRequest<string>;

public class CancelPokAfterSuspensionValidator : AbstractValidator<CancelPokAfterSuspensionCommand>
{
    public CancelPokAfterSuspensionValidator()
    {
        RuleFor(c => c.StudioId).NotEmpty();
    }
}

public class CancelPokAfterSuspensionHandler(
    IAppDbContext db,
    PokCancellation pokCancellation,
    ILogger<CancelPokAfterSuspensionHandler> logger)
    : IRequestHandler<CancelPokAfterSuspensionCommand, string>
{
    public const string ActorRole = "system-job";

    public async Task<string> Handle(CancelPokAfterSuspensionCommand command, CancellationToken ct)
    {
        bool suspended = await db.Studios.AsNoTracking()
            .AnyAsync(s => s.Id == command.StudioId && !s.IsActive, ct);
        if (!suspended)
        {
            logger.LogInformation("POK cancel after suspension skipped for studio {StudioId}: the studio is active again", command.StudioId);
            return "studio active again";
        }

        if (await PokBilledSubscription.TryLoadAsync(db, command.StudioId, ct) is not { BilledOnPok: true } billed)
        {
            logger.LogInformation("POK cancel after suspension for studio {StudioId}: no longer billed on POK, nothing to do", command.StudioId);
            return "not billed on POK";
        }

        PokCancelResult result = await pokCancellation.CancelAsync(
            billed, atPeriodEnd: false, nameof(CancelPokAfterSuspensionHandler), ct);

        db.AuditLogEntries.Add(AuditLogEntry.Create(
            actorUserId: Guid.Empty,
            actorRole: ActorRole,
            action: AuditActions.SubscriptionCancelledOnPokAfterSuspension,
            targetType: AuditTargetTypes.Subscription,
            targetId: command.StudioId,
            studioId: command.StudioId,
            metadata: $$"""{"outcome":"{{result.Sync.Outcome}}"}"""));
        await db.SaveChangesAsync(ct);
        return result.Sync.Outcome.ToString();
    }
}
