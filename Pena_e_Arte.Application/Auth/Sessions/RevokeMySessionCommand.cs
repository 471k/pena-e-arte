using FluentValidation;
using MediatR;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Auth.Sessions;

/// <summary>PB3: signs one of the caller's own devices out.</summary>
public record RevokeMySessionCommand(Guid SessionId) : IRequest;

public class RevokeMySessionValidator : AbstractValidator<RevokeMySessionCommand>
{
    public RevokeMySessionValidator()
    {
        RuleFor(x => x.SessionId).NotEmpty();
    }
}

public class RevokeMySessionHandler(
    IIdentityService identity,
    ICurrentUser currentUser,
    IRequestSessionContext requestSession)
    : IRequestHandler<RevokeMySessionCommand>
{
    public async Task Handle(RevokeMySessionCommand command, CancellationToken ct)
    {
        SessionCommandGuard.RefuseWhileImpersonating(currentUser);

        SessionRevokeOutcome outcome = await identity.RevokeSessionAsync(
            currentUser.UserId, requestSession.SessionId, command.SessionId, ct);
        SessionCommandGuard.ThrowUnlessDone(outcome, command.SessionId);
    }
}
