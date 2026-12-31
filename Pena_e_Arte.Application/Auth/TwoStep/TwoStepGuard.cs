using FluentValidation;
using Pena_e_Arte.Application.Auth.Sessions;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Domain.Services;

namespace Pena_e_Arte.Application.Auth.TwoStep;

/// <summary>AUTH-SECOND-STEP: what every change to one's own two-step sign-in asks first. A stolen open browser alone must
/// not be enough to switch it on, off or over to another phone.</summary>
public class TwoStepGuard(
    IIdentityService identity,
    IOAuthTokenValidator providers,
    ICurrentUser currentUser,
    TwoStepNews news)
{
    /// <summary>The caller, who is signed in on this device and isn't an admin looking at a studio.</summary>
    public async Task<Guid> CallerAsync(CancellationToken ct)
    {
        if (currentUser.IsImpersonating)
            throw new ForbiddenException("Two-step sign-in can't be changed while acting as a studio.");
        await identity.EnsureCallerSessionLiveAsync(currentUser.UserId, ct);
        return currentUser.UserId;
    }

    /// <summary>The password when there is one. Otherwise a new sign-in with the provider, for the same address.</summary>
    public async Task EnsureProofAsync(Guid userId, IdentityProof proof, CancellationToken ct)
    {
        if (await identity.HasPasswordAsync(userId, ct))
        {
            if (string.IsNullOrEmpty(proof.Password) || !await identity.CheckOwnPasswordAsync(userId, proof.Password, ct))
                throw new BusinessRuleViolationException("Incorrect password.");
            return;
        }

        if (string.IsNullOrEmpty(proof.IdToken) || proof.Provider is not ("google" or "apple"))
            throw new BusinessRuleViolationException("Sign in with Google again first."); // TODO(marketing)

        OAuthUserInfo info;
        try
        {
            info = proof.Provider == "apple"
                ? await providers.ValidateAppleTokenAsync(proof.IdToken, ct)
                : await providers.ValidateGoogleTokenAsync(proof.IdToken, ct);
        }
        catch (InvalidOperationException)
        {
            throw new BusinessRuleViolationException("That didn't work. Try again."); // TODO(marketing)
        }

        if (!info.EmailVerified || !EmailAddress.Same(await identity.GetUserEmailAsync(userId, ct), info.Email))
            // TODO(marketing): the sentence.
            throw new BusinessRuleViolationException("That's another account. Choose the one you sign in to TattooOS with.");
    }

    /// <param name="hasItsOwnEmail">The change this code is for tells the person itself, so a used recovery code is only
    /// recorded.</param>
    public async Task EnsureCodeAsync(Guid userId, string? code, bool isRecoveryCode, bool hasItsOwnEmail, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(code) || !await identity.CheckOwnCodeAsync(userId, code, isRecoveryCode, ct))
            throw new WrongTwoStepCodeException(isRecoveryCode);
        if (isRecoveryCode) await news.RecoveryCodeUsedAsync(userId, toSignIn: false, tell: !hasItsOwnEmail);
    }
}

/// <summary>Lengths only: what is typed is checked where it is used.</summary>
public class IdentityProofValidator : AbstractValidator<IdentityProof>
{
    public IdentityProofValidator()
    {
        RuleFor(x => x.Password).MaximumLength(256);
        RuleFor(x => x.IdToken).MaximumLength(4096);
        RuleFor(x => x).Must(x => !string.IsNullOrEmpty(x.Password) || !string.IsNullOrEmpty(x.IdToken))
            .WithName("Password").WithMessage("Enter your password.");
    }
}

public static class TwoStepCodeRules
{
    /// <summary>A recovery code with its dashes is 19 characters.</summary>
    public const int MaxLength = 32;

    public static IRuleBuilderOptions<T, string> TwoStepCode<T>(this IRuleBuilder<T, string> rule) =>
        rule.NotEmpty().WithMessage("Enter the code.").MaximumLength(MaxLength);
}
