using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Auth.Commands;

public record RegisterOAuthUserCommand(RegisterOAuthUserRequest Request) : IRequest;

public class RegisterOAuthUserHandler(
    IOAuthTokenValidator validator,
    IIdentityService identity,
    IAppDbContext db,
    ILogger<RegisterOAuthUserHandler> logger) : IRequestHandler<RegisterOAuthUserCommand>
{
    public async Task Handle(RegisterOAuthUserCommand command, CancellationToken ct)
    {
        RegisterOAuthUserRequest req = command.Request;

        OAuthUserInfo info = await ValidateTokenAsync(req, ct);

        // The account is created with a confirmed email and no password, so the provider's word for the address is all
        // there is. Nothing is written without it.
        if (!info.EmailVerified)
            throw new BusinessRuleViolationException(
                $"{ProviderName(req)} hasn't confirmed this email address. Create your account with a password instead.");

        (bool success, Guid userId, string[] errors) =
            await identity.CreateOAuthUserAsync(
                info.Email, req.Role, req.StudioId, info.FirstName);

        if (!success)
            throw new BusinessRuleViolationException(string.Join("; ", errors));

        // Mirror the same Client-record logic as RegisterUserCommand for "client" role: without a studio there is no
        // record yet; SwitchStudioHandler creates the first one when the client books somewhere.
        // IgnoreQueryFilters required: registration is anonymous, no tenant JWT.
        if (req.Role == "client" && req.StudioId is not null)
        {
            Guid studioId = req.StudioId.Value;

            Client? existing = await db.Clients
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(
                    c => c.StudioId == studioId && c.Email == info.Email && c.UserId == null, ct);

            if (existing is not null)
            {
                existing.UserId = userId;
                existing.UpdatedAt = DateTime.UtcNow;
            }
            else
            {
                db.Clients.Add(new Client
                {
                    StudioId = studioId,
                    UserId = userId,
                    FirstName = info.FirstName ?? info.Email.Split('@')[0],
                    LastName = string.Empty,
                    Email = info.Email,
                });
            }

            await db.SaveChangesAsync(ct);
        }

        logger.LogInformation(
            "Client registered {@UserId} oauth={@OAuth} studio={@StudioId}", userId, true, req.StudioId);
    }

    private async Task<OAuthUserInfo> ValidateTokenAsync(RegisterOAuthUserRequest req, CancellationToken ct)
    {
        try
        {
            return req.Provider switch
            {
                "google" => await validator.ValidateGoogleTokenAsync(req.IdToken, ct),
                "apple" => await validator.ValidateAppleTokenAsync(req.IdToken, ct),
                _ => throw new BusinessRuleViolationException($"Unsupported OAuth provider: {req.Provider}"),
            };
        }
        catch (InvalidOperationException ex)
        {
            // The token lasts an hour, so a sign-up page left open for longer gets here. Same as RegisterStudioOwnerHandler.
            logger.LogInformation(ex, "Client sign-up refused: the {@Provider} ID token is not valid", req.Provider);
            string provider = ProviderName(req);
            throw new BusinessRuleViolationException(
                $"Your {provider} sign-in has expired or isn't valid. Use the {provider} button again.");
        }
    }

    private static string ProviderName(RegisterOAuthUserRequest req) => req.Provider == "apple" ? "Apple" : "Google";
}
