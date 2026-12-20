using FluentValidation;
using Pena_e_Arte.Application.Auth.Commands;
using Pena_e_Arte.Application.Studios.Validators;
using Pena_e_Arte.Contracts.Requests;

namespace Pena_e_Arte.Application.Auth.Validators;

public class RegisterStudioOwnerValidator : AbstractValidator<RegisterStudioOwnerCommand>
{
    private static readonly string[] AllowedProviders = ["google", "apple"];

    public RegisterStudioOwnerValidator()
    {
        RuleFor(x => x.Request.Studio).NotNull().SetValidator(new RegisterStudioRequestValidator());

        RuleFor(x => x.Request)
            .Must(HasExactlyOneWayToSignIn)
            .WithMessage("Choose one way to sign in: a password, or Google or Apple.");

        // Same rules as RegisterUserValidator and RegisterOAuthUserValidator.
        RuleFor(x => x.Request.Password)
            .NotEmpty().MinimumLength(8)
            .When(x => HasExactlyOneWayToSignIn(x.Request) && x.Request.Password is not null);
        RuleFor(x => x.Request.OAuthProvider)
            .Must(p => AllowedProviders.Contains(p))
            .WithMessage("Provider must be 'google' or 'apple'.")
            .When(x => HasExactlyOneWayToSignIn(x.Request) && x.Request.Password is null);
        RuleFor(x => x.Request.OAuthIdToken)
            .NotEmpty().MaximumLength(4096)
            .When(x => HasExactlyOneWayToSignIn(x.Request) && x.Request.Password is null);
    }

    private static bool HasExactlyOneWayToSignIn(RegisterStudioOwnerRequest request)
    {
        bool password = request.Password is not null;
        bool oauth = request.OAuthProvider is not null || request.OAuthIdToken is not null;
        return password != oauth;
    }
}
