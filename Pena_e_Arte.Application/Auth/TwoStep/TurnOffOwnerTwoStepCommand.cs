using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Auth.TwoStep;

/// <summary>
/// AUTH-SECOND-STEP: an owner lost the phone and the recovery codes, and a platform admin lets them in with the password
/// again. The owner's devices stay signed in. Never for an account that is an admin's too: that takes the command on the
/// server (<see cref="TurnOffTwoStepOnServerCommand"/>).
/// </summary>
public record TurnOffOwnerTwoStepCommand(Guid StudioId, TurnOffOwnerTwoStepRequest Request) : IRequest, IAuditableCommand
{
    public Guid OwnerUserId { get; internal set; }

    public string AuditAction => AuditActions.TwoStepDisabledByAdmin;
    public string AuditTargetType => AuditTargetTypes.User;
    public Guid AuditTargetId => OwnerUserId;
    public Guid? AuditStudioId => StudioId;
}

public class TurnOffOwnerTwoStepValidator : AbstractValidator<TurnOffOwnerTwoStepCommand>
{
    public TurnOffOwnerTwoStepValidator()
    {
        RuleFor(x => x.StudioId).NotEmpty();
        RuleFor(x => x.Request.Reason).Must(reason => reason?.Trim().Length >= 5).WithMessage("Say why, in at least 5 characters.")
            .MaximumLength(500);
    }
}

public class TurnOffOwnerTwoStepHandler(IAppDbContext db, IIdentityService identity, ITwoStepService twoStep, TwoStepNews news)
    : IRequestHandler<TurnOffOwnerTwoStepCommand>
{
    public async Task Handle(TurnOffOwnerTwoStepCommand command, CancellationToken ct)
    {
        Domain.Entities.Studio studio = await db.Studios.FirstOrDefaultAsync(s => s.Id == command.StudioId, ct)
            ?? throw new NotFoundException(nameof(Studio), command.StudioId);

        command.OwnerUserId = await StudioOwnerTwoStep.OwnerOfAsync(identity, studio, ct)
            ?? throw new BusinessRuleViolationException("This studio has no owner account.");
        if (await StudioOwnerTwoStep.IsAdminAsync(identity, command.OwnerUserId, ct))
            throw new ForbiddenException("This owner is a platform admin too, so it can't be switched off here.");
        Guid switchedOff = await twoStep.TurnOffAsync(command.OwnerUserId, ct)
            ?? throw new BusinessRuleViolationException("Two-step sign-in isn't on for this owner.");

        await news.TellAsync(switchedOff, TwoStepNewsText.TurnedOffByOurTeam);
    }
}

/// <summary>The owner's side of it, for the admin's page about a studio.</summary>
public static class StudioOwnerTwoStep
{
    /// <summary>
    /// The account behind the address the page shows, when it is still an owner of this studio, and otherwise an owner who
    /// is. The address alone isn't enough here: after a change of the sign-in email somebody else can hold it.
    /// </summary>
    public static async Task<Guid?> OwnerOfAsync(IIdentityService identity, Studio studio, CancellationToken ct)
    {
        Guid? declared = string.IsNullOrWhiteSpace(studio.OwnerEmail)
            ? null
            : await identity.GetUserIdByEmailAsync(studio.OwnerEmail, ct);
        if (declared is Guid id
            && (await identity.GetUserRolesAsync(id, ct)).Contains("owner")
            && (await identity.GetTenantIdsAsync(id, ct)).Contains(studio.Id))
            return id;
        return await identity.GetStudioOwnerUserIdAsync(studio.Id, ct);
    }

    public static async Task<bool> IsAdminAsync(IIdentityService identity, Guid userId, CancellationToken ct) =>
        (await identity.GetUserRolesAsync(userId, ct)).Contains("admin");

    public static async Task<OwnerTwoStepResponse?> ReadAsync(
        IIdentityService identity, ITwoStepService twoStep, Studio studio, CancellationToken ct)
    {
        if (await OwnerOfAsync(identity, studio, ct) is not Guid ownerId) return null;
        TwoStepStatus status = await twoStep.GetStatusAsync(ownerId, ct);
        return new OwnerTwoStepResponse(status.On, status.Since, CanTurnOff: status.On && !await IsAdminAsync(identity, ownerId, ct));
    }
}
