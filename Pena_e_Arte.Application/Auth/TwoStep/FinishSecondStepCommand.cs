using FluentValidation;
using MediatR;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Auth.TwoStep;

/// <summary>AUTH-SECOND-STEP: the code after a right password or a provider's sign-in. A right one starts the session.</summary>
public record FinishSecondStepCommand(SecondStepRequest Request) : IRequest<AuthResponse>;

public class FinishSecondStepValidator : AbstractValidator<FinishSecondStepCommand>
{
    public FinishSecondStepValidator()
    {
        RuleFor(x => x.Request.Ticket).NotEmpty().MaximumLength(128);
        RuleFor(x => x.Request.Code).TwoStepCode();
    }
}

public class FinishSecondStepHandler(IIdentityService identity, TwoStepNews news)
    : IRequestHandler<FinishSecondStepCommand, AuthResponse>
{
    public async Task<AuthResponse> Handle(FinishSecondStepCommand command, CancellationToken ct)
    {
        SecondStepRequest request = command.Request;
        SecondStepSignIn signIn = await identity.FinishSecondStepAsync(request.Ticket, request.Code, request.IsRecoveryCode, ct);

        switch (signIn.Outcome)
        {
            case SecondStepOutcome.WrongCode:
                throw new WrongTwoStepCodeException(request.IsRecoveryCode);
            case SecondStepOutcome.LastTryWrong:
            case SecondStepOutcome.Over:
                throw new SecondStepOverException();
        }

        if (request.IsRecoveryCode) await news.RecoveryCodeUsedAsync(signIn.UserId!.Value, toSignIn: true, tell: true);

        return new AuthResponse(signIn.AccessToken!, signIn.RefreshToken!);
    }
}
