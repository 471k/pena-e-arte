using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Billing;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Domain.Money;
using Pena_e_Arte.Domain.Utilities;

namespace Pena_e_Arte.Application.Auth.Commands;

public record RegisterSoloArtistCommand(RegisterSoloArtistRequest Request) : IRequest;

public class RegisterSoloArtistValidator : AbstractValidator<RegisterSoloArtistCommand>
{
    public RegisterSoloArtistValidator()
    {
        RuleFor(x => x.Request.Email).NotEmpty().EmailAddress();
        RuleFor(x => x.Request.Password).NotEmpty().MinimumLength(8);
        RuleFor(x => x.Request.FirstName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.Request.LastName).NotEmpty().MaximumLength(100);

        // Optional here only for backward compat with old clients (the handler defaults to
        // AL/ALL when omitted) — the studio sign-up (RegisterStudioRequestValidator) requires it.
        RuleFor(x => x.Request.CountryCode)
            .Length(2)
            .Must(c => CountryCurrency.IsKnownCountry(c!.ToUpperInvariant()))
            .WithMessage("Country must be a known ISO 3166-1 alpha-2 code.")
            .When(x => !string.IsNullOrWhiteSpace(x.Request.CountryCode));
        RuleFor(x => x.Request.Currency)
            .Must(StudioCurrencies.IsOffered)
            .WithMessage("Currency must be ALL (Albanian lek) or EUR (euro).")
            .When(x => x.Request.Currency is not null);
        RuleFor(x => x.Request.Timezone)
            .Must(tz => TimeZoneInfo.TryFindSystemTimeZoneById(tz!.Trim(), out _))
            .WithMessage("Timezone must be a valid IANA time zone id.")
            .When(x => !string.IsNullOrWhiteSpace(x.Request.Timezone));
    }
}

public class RegisterSoloArtistHandler(
    IAppDbContext db,
    IIdentityService identity,
    IEmailRenderer emailRenderer,
    INotificationService notifications,
    IAppSettings appSettings,
    IAuthMailPace mailPace,
    ILogger<RegisterSoloArtistHandler> logger)
    : IRequestHandler<RegisterSoloArtistCommand>
{
    public async Task Handle(RegisterSoloArtistCommand command, CancellationToken ct)
    {
        RegisterSoloArtistRequest req = command.Request;

        // Studio auto-provisioning mirrors NewStudio's slug-uniqueness loop,
        // minus the NIPT/City/Lat-Long requirements a solo artist hasn't provided yet.
        string baseSlug = SlugHelper.GenerateSlug($"{req.FirstName} {req.LastName}");
        string slug = baseSlug;
        int suffix = 2;
        while (await db.Studios.AnyAsync(s => s.Slug == slug, ct))
            slug = $"{baseSlug}-{suffix++}";

        // Old clients that predate the studio-currency picker send no country — default rather
        // than fail (logged below once studio.Id exists).
        string countryCode = req.CountryCode?.Trim().ToUpperInvariant() ?? "AL";
        string currency = req.CountryCode is null
            ? StudioCurrencies.Primary
            : req.Currency?.ToUpperInvariant() ?? StudioCurrencies.DefaultFor(countryCode);

        Studio studio = new()
        {
            Name = $"{req.FirstName} {req.LastName}",
            Slug = slug,
            City = string.Empty,
            OwnerEmail = req.Email,
            Nipt = null,
            Latitude = 0,
            Longitude = 0,
            CountryCode = countryCode,
            Currency = currency,
            IsActive = true,
            IsSolo = true,
            IsPublished = false,
            // Not trialing — Subscription below is Active immediately on the Free plan.
            // Kept non-null only because the column is non-nullable.
            TrialExpiresAt = DateTime.UtcNow,
        };

        // Omitted by old clients: keep the entity default rather than guess a zone.
        if (!string.IsNullOrWhiteSpace(req.Timezone))
            studio.Timezone = req.Timezone.Trim();

        if (req.CountryCode is null)
        {
            logger.LogInformation(
                "Solo studio {StudioId} created without country; defaulted to AL", studio.Id);
        }

        Guid freePlanId = await FreePlanState.FindPlanIdAsync(db, ct);

        // FreePlanState is the one definition of "on Free" (W1 S3, R5), shared with CreateSubscriptionHandler.
        DateTime now = DateTime.UtcNow;
        Subscription subscription = new()
        {
            StudioId = studio.Id,
            GracePeriodEnd = FreePlanState.NeverExpires(now),
        };
        FreePlanState.Apply(subscription, freePlanId, now, pokSubscriptionEnded: false);

        // Identity user created BEFORE the Studio/Subscription are persisted — studio.Id is
        // already generated in memory (Studio.Id defaults to Guid.NewGuid() at construction), so
        // it can be passed here without saving first. This mirrors CreateArtistHandler's
        // identity-first ordering: if CreateUserAsync fails (duplicate email, transient Identity
        // error), nothing has been written to db yet, so there's no orphaned Studio/Subscription
        // left behind with no owning user. "owner" role, not "artist" — mirrors the existing
        // "owner who is also an artist" pattern via CreateOwnArtistProfileCommand, rather than
        // inventing a second role model. No owner-email-must-match-an-existing-studio check here:
        // this handler IS what creates the studio, in the same request, so there is nothing to
        // cross-check against.
        (bool success, Guid userId, string[] errors) =
            await identity.CreateUserAsync(req.Email, req.Password, "owner", studio.Id, req.FirstName);

        if (!success)
            throw new BusinessRuleViolationException(string.Join("; ", errors));

        db.Studios.Add(studio);
        db.Subscriptions.Add(subscription);
        List<StudioHours> hours = [];

        // Same default Mon–Fri, 09:00–18:00 seeding as NewStudio — without it, a
        // solo studio would have zero StudioHours rows and be permanently unbookable under the
        // ArtistAvailabilityExtensions hard gate (StudioHours' own "no entry = closed" rule).
        foreach (DayOfWeek day in new[]
                 {
                     DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday,
                     DayOfWeek.Thursday, DayOfWeek.Friday,
                 })
        {
            StudioHours open = new()
            {
                StudioId = studio.Id,
                DayOfWeek = day,
                StartTime = new TimeSpan(9, 0, 0),
                EndTime = new TimeSpan(18, 0, 0),
                IsOpen = true,
            };
            hours.Add(open);
            db.StudioHours.Add(open);
        }

        // SIGNUP-CLEANUP (21 Dec 2026): the account exists already, so a failed save would leave an owner account with
        // no studio, unable to sign up again with that email. Delete it, as RegisterStudioOwnerHandler does.
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch
        {
            await DeleteAccountAsync(userId, studio, subscription, hours);
            throw;
        }

        // Send email verification (non-blocking; failure must not abort registration).
        // Duplicated verbatim from RegisterUserHandler rather than extracted into a shared
        // helper — the two handlers' surrounding flow differs enough (this one has no
        // Client-linking step) that a clean extraction would have meant touching
        // RegisterUserHandler's own tested behavior for no functional gain.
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

        logger.LogInformation(
            "Solo artist registered {@UserId} studio {@StudioId}", userId, studio.Id);
    }

    /// <summary>
    /// Undoes the account after the studio failed to save, exactly as RegisterStudioOwnerHandler does. Never throws, so
    /// the caller still sees why the save failed, and ignores the request's cancellation, which may be that reason.
    /// Copied, not shared: the owner handler's rows come from NewStudio, and a solo studio's are built here.
    /// </summary>
    private async Task DeleteAccountAsync(Guid userId, Studio studio, Subscription subscription, List<StudioHours> hours)
    {
        try
        {
            // The refused rows leave the context, so the delete below isn't tried with them again.
            foreach (StudioHours day in hours)
                db.StudioHours.Remove(day);
            db.Subscriptions.Remove(subscription);
            db.Studios.Remove(studio);

            // A save can report a failure after the database committed it (the connection dropped before the answer).
            // The studio has its owner then, and deleting the account would leave a studio nobody can open.
            if (await db.Studios.AnyAsync(s => s.Id == studio.Id, CancellationToken.None))
            {
                logger.LogWarning("Solo studio {@StudioId} was saved although its save reported a failure; kept its owner {@UserId}",
                    studio.Id, userId);
                return;
            }

            await identity.DeleteUserAsync(userId, CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not delete account {@UserId} after solo studio {@StudioId} failed to save",
                userId, studio.Id);
        }
    }
}
