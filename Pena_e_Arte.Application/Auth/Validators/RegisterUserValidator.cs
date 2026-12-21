using FluentValidation;
using Pena_e_Arte.Application.Auth.Commands;

namespace Pena_e_Arte.Application.Auth.Validators;

public class RegisterUserValidator : AbstractValidator<RegisterUserCommand>
{
    // This endpoint is [AllowAnonymous], so only "client" (public sign-up) may pass: artists are provisioned by an
    // authenticated owner, admin is the cross-tenant platform-admin role, and studio owners sign up at
    // POST /auth/register/studio-owner (SIGNUP-CLEANUP, 21 Dec 2026: the owner role went from here).
    private static readonly string[] ValidRoles = ["client"];

    public RegisterUserValidator()
    {
        RuleFor(x => x.Request.Email).NotEmpty().EmailAddress();
        RuleFor(x => x.Request.Password).NotEmpty().MinimumLength(8);
        RuleFor(x => x.Request.Role)
            .NotEmpty()
            .Must(r => ValidRoles.Contains(r, StringComparer.OrdinalIgnoreCase))
            .WithMessage("Role must be 'client'. Studio owners sign up at /register.");
    }
}
