using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Auth.Sessions;

/// <summary>PB3: the rules the "sign a device out" commands share.</summary>
internal static class SessionCommandGuard
{
    public const string SignedOutDeviceMessage =
        "This device is no longer signed in, so it can't sign other devices out. Sign in again and try again.";

    public static void RefuseWhileImpersonating(ICurrentUser currentUser)
    {
        if (currentUser.IsImpersonating)
            throw new ForbiddenException("Signed-in devices can't be changed while acting as a studio.");
    }

    public static void ThrowUnlessDone(SessionRevokeOutcome outcome, Guid? sessionId = null)
    {
        switch (outcome)
        {
            case SessionRevokeOutcome.Done:
                return;
            case SessionRevokeOutcome.CallerSessionEnded:
                throw new ForbiddenException(SignedOutDeviceMessage);
            default:
                // Someone else's session and a missing one give the same answer, so an id can't be probed.
                throw new NotFoundException("Signed-in device", sessionId ?? Guid.Empty);
        }
    }
}
