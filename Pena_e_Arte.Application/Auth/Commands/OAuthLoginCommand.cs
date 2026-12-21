using MediatR;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Auth.Commands;

public record OAuthLoginCommand(OAuthLoginRequest Request) : IRequest<AuthResponse>;

public class OAuthLoginHandler(
    IOAuthTokenValidator validator,
    IIdentityService identity) : IRequestHandler<OAuthLoginCommand, AuthResponse>
{
    public async Task<AuthResponse> Handle(OAuthLoginCommand command, CancellationToken ct)
    {
        OAuthUserInfo info = command.Request.Provider switch
        {
            "google" => await validator.ValidateGoogleTokenAsync(command.Request.IdToken, ct),
            "apple" => await validator.ValidateAppleTokenAsync(command.Request.IdToken, ct),
            _ => throw new BusinessRuleViolationException(
                             $"Unsupported OAuth provider: {command.Request.Provider}"),
        };

        (bool success, string? accessToken, string? refreshToken, string? error) =
            await identity.LoginWithVerifiedEmailAsync(info.Email);

        // OAUTH_NO_ACCOUNT (21 Dec): its own type, so the API adds a code the page can branch on. Same status and
        // message as before; a locked-out account gets the same answer by design.
        if (!success)
            throw new OAuthAccountNotFoundException(
                error ?? "No account found. Please register first.");

        return new AuthResponse(accessToken!, refreshToken!);
    }
}
