using MediatR;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Common;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Auth.Commands;

public record RegisterUserCommand(RegisterUserRequest Request) : IRequest;

public class RegisterUserHandler(
    IIdentityService identity,
    IAppDbContext db,
    IEmailRenderer emailRenderer,
    INotificationService notifications,
    IAppSettings appSettings,
    IAuthMailPace mailPace,
    ILogger<RegisterUserHandler> logger)
    : IRequestHandler<RegisterUserCommand>
{
    public async Task Handle(RegisterUserCommand command, CancellationToken ct)
    {
        RegisterUserRequest req = command.Request;

        (bool success, Guid userId, string[] errors) = await identity.CreateUserAsync(
            req.Email, req.Password, req.Role, req.StudioId, req.FirstName);

        if (!success)
            throw new BusinessRuleViolationException(string.Join("; ", errors));

        // A client account needs a Client record at its studio to book, pay deposits or see
        // its bookings. When the studio has none under this email, the client's own is
        // created here. When it has one, nothing is linked and no second one is made:
        // ClientRecordLinker links it once the email below is confirmed.
        // A client registering with no StudioId (studio-less signup) gets no Client
        // row here at all — their first one is created on demand by SwitchStudioHandler
        // the first time they book at a studio.
        if (req.Role == "client" && req.StudioId is not null)
        {
            Guid studioId = req.StudioId.Value;

            if (await db.FindClientByEmailAtStudioAsync(studioId, req.Email, ct) is null)
            {
                db.Clients.Add(new Client
                {
                    StudioId = studioId,
                    UserId = userId,
                    FirstName = req.FirstName ?? req.Email.Split('@')[0],
                    LastName = string.Empty,
                    Email = req.Email,
                });
                await db.SaveChangesAsync(ct);
            }
        }

        // Send email verification (non-blocking; failure must not abort registration)
        try
        {
            string token = await identity.GenerateEmailConfirmationTokenAsync(userId);
            string confirmationUrl = $"{appSettings.BaseUrl}/verify-email?token={Uri.EscapeDataString(token)}&userId={userId}";
            string body = emailRenderer.RenderEmailVerification(confirmationUrl);

            // Always sent; counted, so that "Send the link again" right after it says that it's on its way.
            await mailPace.TryTakeAsync(AuthMailKinds.ConfirmEmail, req.Email, ct);
            await notifications.SendEmailAsync(
                req.Email,
                "Confirm your TattooOS account",
                body, ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to send email verification for user {@UserId}", userId);
        }
    }
}
