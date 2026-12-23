using FluentValidation;
using Pena_e_Arte.Application.Auth.Commands;

namespace Pena_e_Arte.Application.Auth.Validators;

public class RegisterOAuthUserValidator : AbstractValidator<RegisterOAuthUserCommand>
{
    private static readonly string[] AllowedProviders = ["google", "apple"];

    // Same restriction as RegisterUserValidator: this endpoint is [AllowAnonymous], so only "client" may pass.
    // Studio owners sign up at POST /auth/register/studio-owner (SIGNUP-CLEANUP, 21 Dec 2026).
    private static readonly string[] AllowedRoles = ["client"];

    public RegisterOAuthUserValidator()
    {
        RuleFor(x => x.Request.Provider)
            .NotEmpty()
            .Must(p => AllowedProviders.Contains(p))
            .WithMessage("Provider must be 'google' or 'apple'.");

        RuleFor(x => x.Request.IdToken)
            .NotEmpty()
            .MaximumLength(4096);

        RuleFor(x => x.Request.Role)
            .NotEmpty()
            .Must(r => AllowedRoles.Contains(r, StringComparer.OrdinalIgnoreCase))
            .WithMessage("Role must be 'client'. Studio owners sign up at /register.");

        // No studio is fine (a client picks one later); an empty id is a mistake.
        RuleFor(x => x.Request.StudioId)
            .NotEqual(Guid.Empty);
    }
}
