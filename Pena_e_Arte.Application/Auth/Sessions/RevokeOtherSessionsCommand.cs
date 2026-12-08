using MediatR;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Auth.Sessions;

/// <summary>PB3: signs the caller out everywhere except on the device asking. Takes no input.</summary>
public record RevokeOtherSessionsCommand : IRequest<RevokeOtherSessionsResponse>;

public class RevokeOtherSessionsHandler(
    IIdentityService identity,
    ICurrentUser currentUser,
    IRequestSessionContext requestSession)
    : IRequestHandler<RevokeOtherSessionsCommand, RevokeOtherSessionsResponse>
{
    public async Task<RevokeOtherSessionsResponse> Handle(RevokeOtherSessionsCommand command, CancellationToken ct)
    {
        SessionCommandGuard.RefuseWhileImpersonating(currentUser);

        (SessionRevokeOutcome outcome, int ended) = await identity.RevokeOtherSessionsAsync(
            currentUser.UserId, requestSession.SessionId, ct);
        SessionCommandGuard.ThrowUnlessDone(outcome);
        return new RevokeOtherSessionsResponse(ended);
    }
}
