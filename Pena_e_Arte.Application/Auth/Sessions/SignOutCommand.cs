using MediatR;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Auth.Sessions;

/// <summary>
/// PB3: signing out ends this device's session on the server, so its refresh token stops working at once (before,
/// signing out only forgot the token in the browser). Takes no input; never fails for a device that is already out.
/// </summary>
public record SignOutCommand : IRequest;

public class SignOutHandler(
    IIdentityService identity,
    ICurrentUser currentUser,
    IRequestSessionContext requestSession)
    : IRequestHandler<SignOutCommand>
{
    public async Task Handle(SignOutCommand command, CancellationToken ct)
    {
        // Ending an "acting as a studio" view is not a sign-out of the admin's own device.
        if (currentUser.IsImpersonating) return;
        if (requestSession.SessionId is not Guid sessionId) return;

        await identity.SignOutAsync(currentUser.UserId, sessionId, ct);
    }
}
