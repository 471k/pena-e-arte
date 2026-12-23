using FluentValidation;
using MediatR;
using Pena_e_Arte.Application.Common;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Auth.Commands;

public record ResetPasswordCommand(ResetPasswordRequest Request) : IRequest;

public class ResetPasswordHandler(IIdentityService identity, ClientRecordLinker linker)
    : IRequestHandler<ResetPasswordCommand>
{
    public async Task Handle(ResetPasswordCommand command, CancellationToken ct)
    {
        ResetPasswordRequest req = command.Request;
        (bool success, string[] errors, bool tokenInvalid) =
            await identity.ResetPasswordAsync(req.Email, req.Token, req.NewPassword);

        if (success)
        {
            // The link came by email, so using it confirmed the address too.
            if (await identity.GetUserIdByEmailAsync(req.Email, ct) is Guid userId)
                await linker.TryLinkAsync(userId, ct);
            return;
        }

        if (tokenInvalid)
            throw new PasswordResetTokenInvalidException();

        throw new BusinessRuleViolationException(
            errors.Length > 0 ? string.Join(" ", errors) : "Password reset failed.");
    }
}

public class ResetPasswordValidator : AbstractValidator<ResetPasswordCommand>
{
    public ResetPasswordValidator()
    {
        RuleFor(x => x.Request.Email).NotEmpty().EmailAddress();
        RuleFor(x => x.Request.Token).NotEmpty();
        RuleFor(x => x.Request.NewPassword).NotEmpty().MinimumLength(8);
    }
}
