using MediatR;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Domain.Services;

namespace Pena_e_Arte.Application.Auth.Commands;

public record LoginCommand(LoginRequest Request) : IRequest<SignInResponse>;

public class LoginHandler(IIdentityService identity) : IRequestHandler<LoginCommand, SignInResponse>
{
    public async Task<SignInResponse> Handle(LoginCommand command, CancellationToken ct)
    {
        PasswordSignIn signIn = await identity.LoginAsync(command.Request.Email, command.Request.Password);
        if (!signIn.Success) throw new BusinessRuleViolationException(signIn.Error ?? "Invalid credentials.");
        return SignInAnswer.Of(signIn.AccessToken, signIn.RefreshToken, signIn.SecondStepTicket);
    }
}

/// <summary>Tokens, or the question for a code: the same for a password and for Google or Apple.</summary>
internal static class SignInAnswer
{
    public static SignInResponse Of(string? accessToken, string? refreshToken, string? secondStepTicket) =>
        secondStepTicket is null
            ? new SignInResponse(new AuthResponse(accessToken!, refreshToken!), null)
            : new SignInResponse(null, new SecondStepResponse(secondStepTicket, (int)TwoStepRules.TicketLifetime.TotalSeconds));
}
