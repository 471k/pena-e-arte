using FluentValidation;
using MediatR;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Domain.Services;

namespace Pena_e_Arte.Application.Auth.TwoStep;

// AUTH-SECOND-STEP: one's own two-step sign-in, on the page with the signed-in devices. Every request is about the caller
// and nobody else; TwoStepGuard asks who that is and for the proof.

/// <summary>Whether it is on, since when, and how many recovery codes are left.</summary>
public record GetTwoStepStatusQuery : IRequest<TwoStepStatusResponse>;

public class GetTwoStepStatusHandler(IIdentityService identity, ITwoStepService twoStep, ICurrentUser currentUser)
    : IRequestHandler<GetTwoStepStatusQuery, TwoStepStatusResponse>
{
    public async Task<TwoStepStatusResponse> Handle(GetTwoStepStatusQuery query, CancellationToken ct)
    {
        // An admin looking at a studio is shown nothing: the devices on that page aren't theirs to see either.
        if (currentUser.IsImpersonating) return new TwoStepStatusResponse(false, false, null, 0, false, false);

        TwoStepStatus status = await twoStep.GetStatusAsync(currentUser.UserId, ct);
        return new TwoStepStatusResponse(
            IsOffered: TwoStepRules.IsOfferedTo(currentUser.Roles),
            status.On, status.Since, status.RecoveryCodesLeft,
            CanTurnOff: status.On && !currentUser.Roles.Contains("admin"),
            HasPassword: await identity.HasPasswordAsync(currentUser.UserId, ct),
            IsRequired: currentUser.Roles.Any(twoStep.IsRequiredFor));
    }
}

/// <summary>Makes a key to scan. When it is on already, this moves it to another phone, and that takes a code of the old
/// one or a recovery code.</summary>
public record BeginTwoStepCommand(BeginTwoStepRequest Request) : IRequest<TwoStepSetupResponse>;

public class BeginTwoStepValidator : AbstractValidator<BeginTwoStepCommand>
{
    public BeginTwoStepValidator()
    {
        RuleFor(x => x.Request.Proof).NotNull().SetValidator(new IdentityProofValidator());
        RuleFor(x => x.Request.Code).MaximumLength(TwoStepCodeRules.MaxLength);
    }
}

public class BeginTwoStepHandler(
    TwoStepGuard guard, IIdentityService identity, ITwoStepService twoStep, ICurrentUser currentUser, IQrCodeService qrCodes)
    : IRequestHandler<BeginTwoStepCommand, TwoStepSetupResponse>
{
    public async Task<TwoStepSetupResponse> Handle(BeginTwoStepCommand command, CancellationToken ct)
    {
        Guid userId = await guard.CallerAsync(ct);
        bool isOn = (await twoStep.GetStatusAsync(userId, ct)).On;
        if (!isOn && !TwoStepRules.IsOfferedTo(currentUser.Roles))
            throw new ForbiddenException("Two-step sign-in is for studio owners."); // TODO(marketing)
        // The way back into an account goes through its email, so it must be somebody's who can read it.
        if (!isOn && !await identity.IsEmailConfirmedAsync(userId, ct))
            throw new EmailNotConfirmedException();

        await guard.EnsureProofAsync(userId, command.Request.Proof, ct);
        if (isOn) await guard.EnsureCodeAsync(userId, command.Request.Code, command.Request.IsRecoveryCode, hasItsOwnEmail: false, ct);

        TwoStepSetup setup = await twoStep.OfferKeyAsync(userId, ct);
        string image = Convert.ToBase64String(qrCodes.GeneratePng(setup.AppAddress, pixelSize: 6));
        return new TwoStepSetupResponse($"data:image/png;base64,{image}", setup.Key);
    }
}

/// <summary>The first code of the scanned key: from now on signing in asks for one. Every other device is signed out.</summary>
public record ConfirmTwoStepCommand(ConfirmTwoStepRequest Request) : IRequest<RecoveryCodesResponse>, IAuditableCommand
{
    /// <summary>Set by the handler: it was on before, so the app was changed and nothing was switched on.</summary>
    public bool WasOn { get; internal set; }
    public Guid UserId { get; internal set; }

    public string AuditAction => WasOn ? AuditActions.TwoStepMoved : AuditActions.TwoStepTurnedOn;
    public string AuditTargetType => AuditTargetTypes.User;
    public Guid AuditTargetId => UserId;
}

public class ConfirmTwoStepValidator : AbstractValidator<ConfirmTwoStepCommand>
{
    public ConfirmTwoStepValidator() => RuleFor(x => x.Request.Code).TwoStepCode();
}

public class ConfirmTwoStepHandler(TwoStepGuard guard, IIdentityService identity, ITwoStepService twoStep, TwoStepNews news)
    : IRequestHandler<ConfirmTwoStepCommand, RecoveryCodesResponse>
{
    public async Task<RecoveryCodesResponse> Handle(ConfirmTwoStepCommand command, CancellationToken ct)
    {
        command.UserId = await guard.CallerAsync(ct);
        command.WasOn = (await twoStep.GetStatusAsync(command.UserId, ct)).On;

        IReadOnlyList<string> codes = await twoStep.ConfirmAsync(command.UserId, command.Request.Code, ct)
            ?? throw new WrongTwoStepCodeException(isRecoveryCode: false);
        // It is on. The rest happens also when the browser has gone meanwhile.
        await identity.KeepOnlyThisDeviceAsync(command.UserId, CancellationToken.None);
        await news.TellAsync(command.UserId, command.WasOn ? TwoStepNewsText.Moved : TwoStepNewsText.TurnedOn);
        return new RecoveryCodesResponse(codes);
    }
}

/// <summary>Switches it off. Not for a platform admin: that account needs it, and losing the phone has its own way
/// (docs/infra, "The admin lost the phone").</summary>
public record TurnOffTwoStepCommand(ChangeTwoStepRequest Request) : IRequest, IAuditableCommand
{
    public Guid UserId { get; internal set; }
    public bool WasOn { get; internal set; }

    public string AuditAction => AuditActions.TwoStepTurnedOff;
    public string AuditTargetType => AuditTargetTypes.User;
    public Guid AuditTargetId => UserId;
    public bool ShouldAudit => WasOn;
}

public class TurnOffTwoStepValidator : AbstractValidator<TurnOffTwoStepCommand>
{
    public TurnOffTwoStepValidator() => RuleFor(x => x.Request).SetValidator(new ChangeTwoStepRequestValidator());
}

public class ChangeTwoStepRequestValidator : AbstractValidator<ChangeTwoStepRequest>
{
    public ChangeTwoStepRequestValidator()
    {
        RuleFor(x => x.Proof).NotNull().SetValidator(new IdentityProofValidator());
        RuleFor(x => x.Code).TwoStepCode();
    }
}

public class TurnOffTwoStepHandler(TwoStepGuard guard, ITwoStepService twoStep, ICurrentUser currentUser, TwoStepNews news)
    : IRequestHandler<TurnOffTwoStepCommand>
{
    public async Task Handle(TurnOffTwoStepCommand command, CancellationToken ct)
    {
        command.UserId = await guard.CallerAsync(ct);
        if (currentUser.Roles.Contains("admin"))
            throw new ForbiddenException("An admin's two-step sign-in can't be switched off here."); // TODO(marketing)
        await guard.EnsureProofAsync(command.UserId, command.Request.Proof, ct);
        await guard.EnsureCodeAsync(command.UserId, command.Request.Code, command.Request.IsRecoveryCode, hasItsOwnEmail: true, ct);

        command.WasOn = await twoStep.TurnOffAsync(command.UserId, ct) is not null;
        if (command.WasOn) await news.TellAsync(command.UserId, TwoStepNewsText.TurnedOff);
    }
}

/// <summary>Ten new recovery codes. The old ones stop working.</summary>
public record RenewRecoveryCodesCommand(ChangeTwoStepRequest Request) : IRequest<RecoveryCodesResponse>, IAuditableCommand
{
    public Guid UserId { get; internal set; }

    public string AuditAction => AuditActions.TwoStepNewRecoveryCodes;
    public string AuditTargetType => AuditTargetTypes.User;
    public Guid AuditTargetId => UserId;
}

public class RenewRecoveryCodesValidator : AbstractValidator<RenewRecoveryCodesCommand>
{
    public RenewRecoveryCodesValidator() => RuleFor(x => x.Request).SetValidator(new ChangeTwoStepRequestValidator());
}

public class RenewRecoveryCodesHandler(TwoStepGuard guard, ITwoStepService twoStep, TwoStepNews news)
    : IRequestHandler<RenewRecoveryCodesCommand, RecoveryCodesResponse>
{
    public async Task<RecoveryCodesResponse> Handle(RenewRecoveryCodesCommand command, CancellationToken ct)
    {
        command.UserId = await guard.CallerAsync(ct);
        await guard.EnsureProofAsync(command.UserId, command.Request.Proof, ct);
        // Only somebody who has it on has a right code, so this also refuses everybody else.
        await guard.EnsureCodeAsync(command.UserId, command.Request.Code, command.Request.IsRecoveryCode, hasItsOwnEmail: true, ct);

        IReadOnlyList<string> codes = await twoStep.RenewRecoveryCodesAsync(command.UserId, ct);
        await news.TellAsync(command.UserId, TwoStepNewsText.NewCodes);
        return new RecoveryCodesResponse(codes);
    }
}
