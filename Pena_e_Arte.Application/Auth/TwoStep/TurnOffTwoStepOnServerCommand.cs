using FluentValidation;
using MediatR;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Auth.TwoStep;

public enum TwoStepOnServer { NoSuchAccount = 0, NotAnAdmin = 1, WasNotOn = 2, SwitchedOff = 3 }

/// <summary>
/// AUTH-SECOND-STEP: a platform admin lost the phone and the recovery codes. Sent only by the one-off mode of the API image
/// (TurnOffTwoStepCommandLine), never by an endpoint; see docs/infra/admin-lost-phone-runbook.md. When nothing is on it
/// changes nothing.
/// </summary>
public record TurnOffTwoStepOnServerCommand(Guid UserId) : IRequest<TwoStepOnServer>, IAuditableCommand
{
    public TwoStepOnServer Result { get; internal set; }

    public string AuditAction => AuditActions.TwoStepDisabledOnServer;
    public string AuditTargetType => AuditTargetTypes.User;
    public Guid AuditTargetId => UserId;
    public bool ShouldAudit => Result == TwoStepOnServer.SwitchedOff;
}

public class TurnOffTwoStepOnServerValidator : AbstractValidator<TurnOffTwoStepOnServerCommand>
{
    public TurnOffTwoStepOnServerValidator() => RuleFor(x => x.UserId).NotEmpty();
}

public class TurnOffTwoStepOnServerHandler(
    IIdentityService identity, ITwoStepService twoStep, ICurrentUser currentUser, TwoStepNews news)
    : IRequestHandler<TurnOffTwoStepOnServerCommand, TwoStepOnServer>
{
    public async Task<TwoStepOnServer> Handle(TurnOffTwoStepOnServerCommand command, CancellationToken ct)
    {
        // On the server nobody is signed in. Whoever is came over the web.
        if (currentUser.IsAuthenticated) throw new ForbiddenException("This only runs on the server.");

        if (await identity.GetUserEmailAsync(command.UserId, ct) is null) return command.Result = TwoStepOnServer.NoSuchAccount;
        if (!(await identity.GetUserRolesAsync(command.UserId, ct)).Contains("admin")) return command.Result = TwoStepOnServer.NotAnAdmin;
        if (!(await twoStep.GetStatusAsync(command.UserId, ct)).On) return command.Result = TwoStepOnServer.WasNotOn;

        // The sessions first: if this stops in between, running it again still does the rest.
        await identity.EndEverySessionAsync(command.UserId, ct);
        await twoStep.TurnOffAsync(command.UserId, ct);
        await news.TellAsync(command.UserId, TwoStepNewsText.TurnedOffOnServer);
        return command.Result = TwoStepOnServer.SwitchedOff;
    }
}
