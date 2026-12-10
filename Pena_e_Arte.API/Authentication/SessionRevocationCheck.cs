using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Domain.Services;

namespace Pena_e_Arte.API.Authentication;

/// <summary>
/// SESS2: the per-request session check, two JWT bearer events. After a token is validated, its session id (the
/// <c>sid</c> claim) is looked up in <see cref="ISessionRevocationStore"/> (one Redis read); a session that was ended
/// fails authentication, and the challenge answers 401 with the app's usual body
/// (<c>{"status":401,"message":"Your session expired. Please sign in again."}</c>, the shape ExceptionMiddleware gives
/// <see cref="SessionEndedException"/>). The app then tries to renew, which the ended session refuses, and shows its
/// expired-session screen.
/// <para>A token with no session id (an impersonation token, or one from before sessions) is not checked: it works
/// until it expires, as before. Redis down: allowed (the store fails open and warns). Logs ids only.</para>
/// </summary>
public static class SessionRevocationCheck
{
    public static async Task OnTokenValidatedAsync(TokenValidatedContext context)
    {
        if (!Guid.TryParse(context.Principal?.FindFirst(RefreshTokens.SessionIdClaim)?.Value, out Guid sessionId))
            return;

        ISessionRevocationStore store = context.HttpContext.RequestServices.GetRequiredService<ISessionRevocationStore>();
        if (!await store.IsRevokedAsync(sessionId, context.HttpContext.RequestAborted))
            return;

        ILogger logger = context.HttpContext.RequestServices.GetRequiredService<ILoggerFactory>()
            .CreateLogger(typeof(SessionRevocationCheck));
        string? userId = context.Principal?.FindFirst(ClaimTypes.NameIdentifier)?.Value
            ?? context.Principal?.FindFirst("sub")?.Value;
        logger.LogInformation("Access token refused: session {SessionId} of user {UserId} has ended", sessionId, userId);
        context.Fail(new SessionEndedException());
    }

    public static async Task OnChallengeAsync(JwtBearerChallengeContext context)
    {
        if (context.AuthenticateFailure is not SessionEndedException)
            return;

        context.HandleResponse();
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        context.Response.Headers.WWWAuthenticate = "Bearer error=\"invalid_token\", error_description=\"The session has ended\"";
        context.Response.ContentType = "application/json";
        await context.Response.WriteAsync(JsonSerializer.Serialize(
            new { status = StatusCodes.Status401Unauthorized, message = SessionEndedException.SessionEndedMessage }));
    }
}
