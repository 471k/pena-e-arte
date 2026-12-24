using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Application.Studios;
using Pena_e_Arte.Application.Studios.Commands;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Auth.Commands;

public record RegisterStudioOwnerCommand(RegisterStudioOwnerRequest Request) : IRequest<StudioResponse>;

/// <summary>
/// Studio sign-up in one request. The order is the point: every check that can refuse runs before anything is written;
/// then the account; then the studio in one save, and the account is deleted again if that save fails; e-mails and
/// trial jobs only once both exist. A sign-up that fails leaves neither a studio without an owner nor an account
/// without a studio.
/// </summary>
public class RegisterStudioOwnerHandler(
    IAppDbContext db,
    IIdentityService identity,
    IOAuthTokenValidator oauth,
    IJobScheduler jobs,
    ISender sender,
    IEmailRenderer emailRenderer,
    INotificationService notifications,
    IAppSettings appSettings,
    IAuthMailPace mailPace,
    TimeProvider clock,
    ILogger<RegisterStudioOwnerHandler> logger)
    : IRequestHandler<RegisterStudioOwnerCommand, StudioResponse>
{
    public async Task<StudioResponse> Handle(RegisterStudioOwnerCommand command, CancellationToken ct)
    {
        RegisterStudioOwnerRequest req = command.Request;
        string email = req.Studio.OwnerEmail;

        // 1. Checks only, nothing written.
        OAuthUserInfo? oauthUser = await ValidateOAuthAsync(req, ct);
        if (oauthUser is { EmailVerified: false })
            throw new BusinessRuleViolationException(
                $"{ProviderName(req)} hasn't confirmed this email address. Go back and use a password instead.");
        if (oauthUser is not null && !string.Equals(oauthUser.Email, email, StringComparison.OrdinalIgnoreCase))
            throw new UnauthorizedAccessException("You are not authorized to register as the owner of this studio.");

        NewStudio newStudio = await NewStudio.BuildAsync(db, req.Studio, clock.GetUtcNow().UtcDateTime, logger, ct);
        Studio studio = newStudio.Studio;

        if (await identity.GetUserIdByEmailAsync(email, ct) is not null)
            throw new BusinessRuleViolationException(EmailTaken(email));

        // 2. The account. studio.Id is generated in memory, so it can go into the account's tenant claim already.
        (bool success, Guid userId, string[] errors) = oauthUser is not null
            ? await identity.CreateOAuthUserAsync(oauthUser.Email, "owner", studio.Id, oauthUser.FirstName)
            : await identity.CreateUserAsync(email, req.Password!, "owner", studio.Id);

        if (!success)
            throw new BusinessRuleViolationException(string.Join("; ", errors));

        // 3. The studio.
        try
        {
            newStudio.AddTo(db);
            await db.SaveChangesAsync(ct);
        }
        catch
        {
            await DeleteAccountAsync(userId, newStudio);
            throw;
        }

        // 4. Both exist: everything that reaches outside the database.
        newStudio.ScheduleTrialJobs(jobs);
        await sender.Send(new SendStudioRegisteredNotificationCommand(studio.Id), ct);
        if (oauthUser is null) // a provider has already confirmed the address
            await SendVerificationEmailAsync(userId, email, ct);

        logger.LogInformation(
            "Studio owner registered {@UserId} studio {@StudioId} nipt_provided={@NiptProvided} oauth={@OAuth}",
            userId, studio.Id, studio.Nipt is not null, oauthUser is not null);

        return newStudio.ToResponse();
    }

    /// <summary>ASP.NET Identity's own sentence for a taken user name, which /auth/register answers for the same case.</summary>
    private static string EmailTaken(string email) => $"Username '{email}' is already taken.";

    private static string ProviderName(RegisterStudioOwnerRequest req) => req.OAuthProvider == "apple" ? "Apple" : "Google";

    private async Task<OAuthUserInfo?> ValidateOAuthAsync(RegisterStudioOwnerRequest req, CancellationToken ct)
    {
        if (req.OAuthProvider is null)
            return null;

        try
        {
            return req.OAuthProvider switch
            {
                "google" => await oauth.ValidateGoogleTokenAsync(req.OAuthIdToken!, ct),
                "apple" => await oauth.ValidateAppleTokenAsync(req.OAuthIdToken!, ct),
                _ => throw new BusinessRuleViolationException($"Unsupported OAuth provider: {req.OAuthProvider}"),
            };
        }
        catch (InvalidOperationException ex)
        {
            // The token is taken on the first step of the form and lasts an hour, so an owner who takes longer over the
            // studio step gets here: say what to do instead of "An unexpected error occurred."
            logger.LogInformation(ex, "Studio sign-up refused: the {@Provider} ID token is not valid", req.OAuthProvider);
            string provider = ProviderName(req);
            throw new BusinessRuleViolationException(
                $"Your {provider} sign-in has expired or isn't valid. Go back and sign in with {provider} again.");
        }
    }

    /// <summary>
    /// Undoes step 2 after a failed step 3. Never throws, so the caller still sees why the save failed, and ignores the
    /// request's cancellation, which may be that reason.
    /// </summary>
    private async Task DeleteAccountAsync(Guid userId, NewStudio newStudio)
    {
        Guid studioId = newStudio.Studio.Id;
        try
        {
            newStudio.RemoveFrom(db);

            // A save can report a failure after the database committed it (the connection dropped before the answer).
            // The studio has its owner then, and deleting the account would leave the ownerless studio this prevents.
            if (await db.Studios.AnyAsync(s => s.Id == studioId, CancellationToken.None))
            {
                logger.LogWarning("Studio {@StudioId} was saved although its save reported a failure; kept its owner {@UserId}",
                    studioId, userId);
                return;
            }

            await identity.DeleteUserAsync(userId, CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not delete account {@UserId} after studio {@StudioId} failed to save",
                userId, studioId);
        }
    }

    /// <summary>Non-blocking, as in RegisterUserHandler: the owner can ask for another one after signing in.</summary>
    private async Task SendVerificationEmailAsync(Guid userId, string email, CancellationToken ct)
    {
        try
        {
            string token = await identity.GenerateEmailConfirmationTokenAsync(userId);
            string confirmationUrl = $"{appSettings.BaseUrl}/verify-email?token={Uri.EscapeDataString(token)}&userId={userId}";
            string body = emailRenderer.RenderEmailVerification(confirmationUrl);

            // Always sent; counted, so that "Send the link again" right after it says that it's on its way.
            await mailPace.TryTakeAsync(AuthMailKinds.ConfirmEmail, email, ct);
            await notifications.SendEmailAsync(email, "Confirm your TattooOS account", body, ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to send email verification for user {@UserId}", userId);
        }
    }
}
