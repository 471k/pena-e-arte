using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Common;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Billing.PokSubscriptions;

/// <summary>
/// S4-auto: the recurring run of <see cref="PokPeriodEndCharger"/> (from <c>PokPeriodEndChargeJob</c>). While
/// <see cref="ISavedCardPlanChange"/> is off it does nothing: no read of POK, no charge, no row changed, one log line.
/// </summary>
public record RunPokPeriodEndChargesCommand : IRequest<PokPeriodEndRun?>;

public class RunPokPeriodEndChargesValidator : AbstractValidator<RunPokPeriodEndChargesCommand>
{
    // No input.
}

public class RunPokPeriodEndChargesHandler(
    ISavedCardPlanChange savedCard,
    PokPeriodEndCharger charger,
    ILogger<RunPokPeriodEndChargesHandler> logger)
    : IRequestHandler<RunPokPeriodEndChargesCommand, PokPeriodEndRun?>
{
    public async Task<PokPeriodEndRun?> Handle(RunPokPeriodEndChargesCommand command, CancellationToken ct)
    {
        if (!savedCard.Enabled)
        {
            // #596: a studio still keeping its plan for a charge (switched off meanwhile) moves to Free now, with the
            // plan pending. No call to POK. With no such row this reads one query and changes nothing.
            int released = await charger.ReleaseHeldAsync(ct);
            if (released > 0)
                logger.LogWarning("POK period-end charges: switched off, {Released} kept plans ended (studios on Free, plan pending)", released);
            logger.LogInformation("POK period-end charges: switched off (PokSubscriptions:SavedCardPlanChangeEnabled), nothing done");
            return null;
        }

        PokPeriodEndRun run = await charger.RunDueAsync(ct);
        logger.LogInformation("POK period-end charges: {Due} due, {Charged} charged, {FellBack} fell back, {Retrying} retrying, {Waiting} waiting, {Closed} closed",
            run.Due, run.Charged, run.FellBack, run.Retrying, run.Waiting, run.Closed);
        return run;
    }
}

/// <summary>
/// POST /api/v1/billing/subscription/pok-change/automatic-charge/stop (OwnerOnly, S4-auto): the owner stops the charge
/// scheduled for the period end before it happens. The plan change itself stays scheduled (POK can't undo it): on that
/// day the studio moves to the Free plan and Billing asks the owner to confirm the new plan with a card, as without
/// the saved-card route. Refused (409) once the charge has started. Audited.
/// </summary>
public record StopPokAutomaticChargeCommand(Guid StudioId) : IRequest<Unit>, IAuditableCommand
{
    public string AuditAction => AuditActions.SubscriptionPokAutomaticChargeStopped;
    public string AuditTargetType => AuditTargetTypes.Subscription;
    public Guid AuditTargetId => StudioId;
    public Guid? AuditStudioId => StudioId;
}

public class StopPokAutomaticChargeValidator : AbstractValidator<StopPokAutomaticChargeCommand>
{
    public StopPokAutomaticChargeValidator()
    {
        RuleFor(c => c.StudioId).NotEmpty();
    }
}

public class StopPokAutomaticChargeHandler(
    IAppDbContext db,
    ICurrentUser currentUser,
    TimeProvider clock,
    ILogger<StopPokAutomaticChargeHandler> logger)
    : IRequestHandler<StopPokAutomaticChargeCommand, Unit>
{
    public const string NothingToStop = "There is no automatic charge to stop.";
    public const string AlreadyStarted = "The charge has already started, so it can't be stopped. Check the Billing page in a few minutes.";

    public async Task<Unit> Handle(StopPokAutomaticChargeCommand command, CancellationToken ct)
    {
        await using IBookingClaim claim = await db.ClaimSubscriptionAsync(command.StudioId, ct);

        // Always the caller's own studio: the id comes from the token, never from the request.
        PokPeriodEndCharge? charge = await db.PokPeriodEndCharges
            .FirstOrDefaultAsync(c => c.StudioId == command.StudioId && c.Status == PokPeriodEndChargeStatus.Scheduled, ct);
        if (charge is null)
            throw new ConflictException(NothingToStop);
        // #596 (a): once the period has ended and the plan is kept for the charge, it is under way.
        if (charge.ChargeAttemptedAt is not null || charge.PlanKeptAt is not null)
            throw new ConflictException(AlreadyStarted);

        DateTime now = clock.GetUtcNow().UtcDateTime;
        charge.Status = PokPeriodEndChargeStatus.Stopped;
        charge.Outcome = "StoppedByOwner";
        charge.ClosedAt = now;
        charge.StoppedByUserId = currentUser.UserId;
        await db.SaveChangesAsync(ct);
        await claim.CommitAsync(ct);

        logger.LogInformation("POK period-end charge {ChargeId} of studio {StudioId} ({Kind}) stopped by its owner before it was due",
            charge.Id, charge.StudioId, charge.Kind);
        return Unit.Value;
    }
}
