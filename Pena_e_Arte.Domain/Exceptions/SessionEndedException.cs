namespace Pena_e_Arte.Domain.Exceptions;

/// <summary>
/// SESS1: the device asking has signed out (or its session was ended or ran out), so it gets no new tokens. Its
/// access token is still valid for a few minutes, but that must not be enough to start or renew a session. A 401
/// through <see cref="UnauthorizedAccessException"/>'s existing mapping in ExceptionMiddleware: the app then tries to
/// renew, that fails too, and it shows its usual "Your session expired. Please sign in again." The message is that
/// same sentence.
/// </summary>
public class SessionEndedException() : UnauthorizedAccessException(SessionEndedMessage)
{
    public const string SessionEndedMessage = "Your session expired. Please sign in again.";
}
