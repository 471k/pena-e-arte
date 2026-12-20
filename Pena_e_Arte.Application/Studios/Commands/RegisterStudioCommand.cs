using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Billing;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Domain.Money;

namespace Pena_e_Arte.Application.Studios.Commands;

public record RegisterStudioCommand(RegisterStudioRequest Request) : IRequest<StudioResponse>;

public class RegisterStudioHandler(
    IAppDbContext db,
    IJobScheduler jobs,
    ISender sender,
    TimeProvider clock,
    ILogger<RegisterStudioHandler> logger)
    : IRequestHandler<RegisterStudioCommand, StudioResponse>
{
    public async Task<StudioResponse> Handle(RegisterStudioCommand command, CancellationToken ct)
    {
        RegisterStudioRequest req = command.Request;

        string slug = req.Slug;
        int suffix = 2;
        while (await db.Studios.AnyAsync(s => s.Slug == slug, ct))
            slug = $"{req.Slug}-{suffix++}";

        // Without a NIPT there is nothing to look up: "none" would match every studio that has none.
        string? normalizedNipt = string.IsNullOrWhiteSpace(req.Nipt) ? null : req.Nipt.Trim().ToUpperInvariant();
        if (normalizedNipt is not null)
        {
            Studio? conflictingStudio = await db.Studios.IgnoreQueryFilters()
                .Where(s => s.Nipt == normalizedNipt && s.IsActive)
                .FirstOrDefaultAsync(ct);
            if (conflictingStudio is not null &&
                !string.Equals(conflictingStudio.OwnerEmail, req.OwnerEmail, StringComparison.OrdinalIgnoreCase))
            {
                throw new DuplicateNiptException();
            }
        }

        DateTime now = clock.GetUtcNow().UtcDateTime;

        // Validate referral code if provided
        Guid? pendingReferralCodeId = null;
        if (!string.IsNullOrWhiteSpace(req.ReferralCode))
        {
            ReferralCode? referralCode = await db.ReferralCodes
                .FirstOrDefaultAsync(r => r.Code == req.ReferralCode && r.IsActive, ct);

            if (referralCode is null)
                throw new BusinessRuleViolationException("Referral code is invalid or no longer active.");

            if (referralCode.ExpiresAt.HasValue && referralCode.ExpiresAt < now)
                throw new BusinessRuleViolationException("Referral code has expired.");

            pendingReferralCodeId = referralCode.Id;
            logger.LogInformation("Applying referral code {@ReferralCodeId} to new studio registration",
                referralCode.Id);
        }

        // REF1 (D13): a valid referral code gives the new studio TrialPolicy.ReferralBonusDays more trial days, and the
        // grace period starts after that longer trial. An invalid or expired code never gets here (refused above).
        (DateTime trialEnd, DateTime graceEnd) = TrialPolicy.StartingAt(now, referralCodeApplied: pendingReferralCodeId is not null);

        string countryCode = req.CountryCode!.Trim().ToUpperInvariant();
        string currency = req.Currency?.ToUpperInvariant() ?? StudioCurrencies.DefaultFor(countryCode);

        Studio studio = new()
        {
            Name = req.Name,
            Slug = slug,
            City = req.City,
            OwnerEmail = req.OwnerEmail,
            Nipt = normalizedNipt,
            AddressLine1 = req.AddressLine1.Trim(),
            AddressLine2 = string.IsNullOrWhiteSpace(req.AddressLine2) ? null : req.AddressLine2.Trim(),
            PostalCode = string.IsNullOrWhiteSpace(req.PostalCode) ? null : req.PostalCode.Trim(),
            Latitude = req.Latitude,
            Longitude = req.Longitude,
            CountryCode = countryCode,
            Currency = currency,
            IsActive = true,
            IsSolo = false,
            IsPublished = true,
            TrialExpiresAt = trialEnd,
            PendingReferralCodeId = pendingReferralCodeId,
        };

        // Omitted by old clients: keep the entity default rather than guess a zone.
        if (!string.IsNullOrWhiteSpace(req.Timezone))
            studio.Timezone = req.Timezone.Trim();

        Subscription subscription = new()
        {
            StudioId = studio.Id,
            Status = SubscriptionStatus.Trialing,
            TrialExpiresAt = trialEnd,
            GracePeriodEnd = graceEnd,
            CurrentPeriodEnd = trialEnd
        };

        db.Studios.Add(studio);
        db.Subscriptions.Add(subscription);

        // RUN8 REF2: one redemption row per studio that registers with a valid code, so the referrer's card can say
        // how many studios joined with its code ("Studios that joined" = ReferralStatsResponse.RedemptionCount). No
        // discount or reward is attached (POK has no coupons): DiscountApplied and ReferrerRewardApplied stay false.
        if (pendingReferralCodeId is Guid redeemedCodeId)
        {
            db.ReferralRedemptions.Add(new ReferralRedemption
            {
                ReferralCodeId = redeemedCodeId,
                NewStudioId = studio.Id,
                RedeemedAt = now,
            });
        }

        // Default Mon–Fri, 09:00–18:00 hours so a new studio is bookable immediately —
        // correctable in settings, not a blocking required step (mirrors SetupChecklist's
        // posture toward "things a new owner should set but isn't blocked without"). Weekend
        // days are simply absent — StudioHours' own "no entry = closed" convention already
        // covers that, no need to insert closed-day rows.
        foreach (DayOfWeek day in new[]
                 {
                     DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday,
                     DayOfWeek.Thursday, DayOfWeek.Friday,
                 })
        {
            db.StudioHours.Add(new StudioHours
            {
                StudioId = studio.Id,
                DayOfWeek = day,
                StartTime = new TimeSpan(9, 0, 0),
                EndTime = new TimeSpan(18, 0, 0),
                IsOpen = true,
            });
        }

        await db.SaveChangesAsync(ct);

        jobs.ScheduleTrialExpiryWarning(studio.Id, trialEnd.AddHours(-48));
        jobs.ScheduleTrialExpiry(studio.Id, trialEnd);
        jobs.ScheduleGracePeriodEnd(studio.Id, graceEnd);

        await sender.Send(new SendStudioRegisteredNotificationCommand(studio.Id), ct);

        logger.LogInformation("Studio registered {@StudioId} nipt_provided={@NiptProvided}",
            studio.Id, !string.IsNullOrEmpty(studio.Nipt));

        return new StudioResponse(
            studio.Id, studio.Name, studio.Slug, studio.City,
            studio.Latitude, studio.Longitude,
            studio.ShowPlatformBranding,
            AllowBrandingRemoval: false,
            AllowApiAccess: false,
            studio.TrialExpiresAt, studio.CreatedAt, studio.IsActive,
            studio.SlugLockedAt, PhoneNumber: null, InstagramHandle: null, Nipt: studio.Nipt,
            IsSolo: studio.IsSolo, IsPublished: studio.IsPublished, Timezone: studio.Timezone,
            AddressLine1: studio.AddressLine1, AddressLine2: studio.AddressLine2, PostalCode: studio.PostalCode,
            // A brand-new studio can never be locked — no money has moved yet in the same
            // transaction that just created it. Cheaper and just as correct as querying.
            CountryCode: studio.CountryCode, Currency: studio.Currency, CurrencyLocked: false,
            ListedOnDiscover: studio.ListedOnDiscover);
    }
}
