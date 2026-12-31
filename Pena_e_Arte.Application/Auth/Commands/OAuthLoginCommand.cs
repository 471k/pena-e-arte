using MediatR;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Common;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Auth.Commands;

public record OAuthLoginCommand(OAuthLoginRequest Request) : IRequest<SignInResponse>;

public class OAuthLoginHandler(
    IOAuthTokenValidator validator,
    IIdentityService identity,
    ClientRecordLinker linker,
    IEmailRenderer emailRenderer,
    INotificationService notifications,
    IAppSettings appSettings,
    ILogger<OAuthLoginHandler> logger) : IRequestHandler<OAuthLoginCommand, SignInResponse>
{
    public async Task<SignInResponse> Handle(OAuthLoginCommand command, CancellationToken ct)
    {
        OAuthUserInfo info = command.Request.Provider switch
        {
            "google" => await validator.ValidateGoogleTokenAsync(command.Request.IdToken, ct),
            "apple" => await validator.ValidateAppleTokenAsync(command.Request.IdToken, ct),
            _ => throw new BusinessRuleViolationException(
                             $"Unsupported OAuth provider: {command.Request.Provider}"),
        };

        // The token's email is all this sign-in goes by, so the provider must have confirmed it.
        string provider = command.Request.Provider == "apple" ? "Apple" : "Google";
        if (!info.EmailVerified)
            throw new BusinessRuleViolationException(
                $"{provider} hasn't confirmed this email address. Sign in with your password instead.");

        VerifiedEmailSignIn signIn = await identity.LoginWithVerifiedEmailAsync(info.Email);

        // OAUTH_NO_ACCOUNT (21 Dec): its own type, so the API adds a code the page can branch on. Same status and
        // message as before; a locked-out account gets the same answer by design.
        if (!signIn.Success)
            throw new OAuthAccountNotFoundException(
                signIn.Error ?? "No account found. Please register first.");

        if (signIn.ConfirmedNow)
            await linker.TryLinkAsync(signIn.UserId, ct);
        if (signIn.PasswordRemoved)
            await SendPasswordRemovedAsync(signIn.UserId, info.Email, provider, ct);

        return SignInAnswer.Of(signIn.AccessToken, signIn.RefreshToken, signIn.SecondStepTicket);
    }

    /// <summary>Tells the person why their password no longer works and how to set a new one. A failed email doesn't
    /// fail the sign-in.</summary>
    private async Task SendPasswordRemovedAsync(Guid userId, string email, string provider, CancellationToken ct)
    {
        try
        {
            string body = emailRenderer.RenderPasswordRemoved(provider, $"{appSettings.BaseUrl}/forgot-password");
            // TODO(marketing): the subject.
            await notifications.SendEmailAsync(email, $"You signed in with {provider} for the first time", body, ct);
        }
        catch (Exception ex)
        {
            // The type only: a mail error's text can carry the address.
            logger.LogWarning("Failed to send the password-removed notice to user {@UserId} ({ErrorType})",
                userId, ex.GetType().Name);
        }
    }
}
