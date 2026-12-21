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

namespace Pena_e_Arte.Application.Studios;

/// <summary>
/// The rows a newly registered studio is made of, for RegisterStudioOwnerHandler (POST /auth/register/studio-owner;
/// POST /studios/register, which shared it, was removed on 21 Dec 2026). <see cref="BuildAsync"/> makes every check that can
/// refuse the studio and writes nothing; the caller decides when the rows are added and saved, and what runs after.
/// </summary>
internal sealed class NewStudio
{
    private readonly Subscription _subscription;
    private readonly IReadOnlyList<StudioHours> _hours;
    private readonly ReferralRedemption? _redemption;
    private readonly DateTime _trialEnd;
    private readonly DateTime _graceEnd;

    private NewStudio(
        Studio studio, Subscription subscription, IReadOnlyList<StudioHours> hours, ReferralRedemption? redemption,
        DateTime trialEnd, DateTime graceEnd)
    {
        Studio = studio;
        _subscription = subscription;
        _hours = hours;
        _redemption = redemption;
        _trialEnd = trialEnd;
        _graceEnd = graceEnd;
    }

    public Studio Studio { get; }

    /// <summary>Checks the NIPT and the referral code, picks a free slug and builds the rows in memory. Reads only.</summary>
    public static async Task<NewStudio> BuildAsync(
        IAppDbContext db, RegisterStudioRequest req, DateTime now, ILogger logger, CancellationToken ct)
    {
        string slug = req.Slug;
        int suffix = 2;
        while (await db.Studios.AnyAsync(s => s.Slug == slug, ct))
            slug = $"{req.Slug}-{suffix++}";

        // Optional. The lookup must not run without one: it would match every studio that has no NIPT.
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

        // RUN8 REF2: one redemption row per studio that registers with a valid code, so the referrer's card can say
        // how many studios joined with its code ("Studios that joined" = ReferralStatsResponse.RedemptionCount). No
        // discount or reward is attached (POK has no coupons): DiscountApplied and ReferrerRewardApplied stay false.
        ReferralRedemption? redemption = pendingReferralCodeId is Guid redeemedCodeId
            ? new ReferralRedemption
            {
                ReferralCodeId = redeemedCodeId,
                NewStudioId = studio.Id,
                RedeemedAt = now,
            }
            : null;

        // Default Mon–Fri, 09:00–18:00 hours so a new studio is bookable immediately —
        // correctable in settings, not a blocking required step (mirrors SetupChecklist's
        // posture toward "things a new owner should set but isn't blocked without"). Weekend
        // days are simply absent — StudioHours' own "no entry = closed" convention already
        // covers that, no need to insert closed-day rows.
        List<StudioHours> hours = new[]
            {
                DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday,
                DayOfWeek.Thursday, DayOfWeek.Friday,
            }
            .Select(day => new StudioHours
            {
                StudioId = studio.Id,
                DayOfWeek = day,
                StartTime = new TimeSpan(9, 0, 0),
                EndTime = new TimeSpan(18, 0, 0),
                IsOpen = true,
            })
            .ToList();

        return new NewStudio(studio, subscription, hours, redemption, trialEnd, graceEnd);
    }

    /// <summary>Adds the rows to the context; nothing is written until the caller saves.</summary>
    public void AddTo(IAppDbContext db)
    {
        db.Studios.Add(Studio);
        db.Subscriptions.Add(_subscription);
        if (_redemption is not null)
            db.ReferralRedemptions.Add(_redemption);
        foreach (StudioHours day in _hours)
            db.StudioHours.Add(day);
    }

    /// <summary>
    /// Forgets rows whose save failed. They are still waiting to be inserted, and the account service saves through the
    /// same context, so without this its next save (deleting the new account) would try them again and fail too.
    /// Removing a row that was never inserted only untracks it.
    /// </summary>
    public void RemoveFrom(IAppDbContext db)
    {
        foreach (StudioHours day in _hours)
            db.StudioHours.Remove(day);
        if (_redemption is not null)
            db.ReferralRedemptions.Remove(_redemption);
        db.Subscriptions.Remove(_subscription);
        db.Studios.Remove(Studio);
    }

    public void ScheduleTrialJobs(IJobScheduler jobs)
    {
        jobs.ScheduleTrialExpiryWarning(Studio.Id, _trialEnd.AddHours(-48));
        jobs.ScheduleTrialExpiry(Studio.Id, _trialEnd);
        jobs.ScheduleGracePeriodEnd(Studio.Id, _graceEnd);
    }

    public StudioResponse ToResponse() => new(
        Studio.Id, Studio.Name, Studio.Slug, Studio.City,
        Studio.Latitude, Studio.Longitude,
        Studio.ShowPlatformBranding,
        AllowBrandingRemoval: false,
        AllowApiAccess: false,
        Studio.TrialExpiresAt, Studio.CreatedAt, Studio.IsActive,
        Studio.SlugLockedAt, PhoneNumber: null, InstagramHandle: null, Nipt: Studio.Nipt,
        IsSolo: Studio.IsSolo, IsPublished: Studio.IsPublished, Timezone: Studio.Timezone,
        AddressLine1: Studio.AddressLine1, AddressLine2: Studio.AddressLine2, PostalCode: Studio.PostalCode,
        // A brand-new studio can never be locked — no money has moved yet in the same
        // transaction that just created it. Cheaper and just as correct as querying.
        CountryCode: Studio.CountryCode, Currency: Studio.Currency, CurrencyLocked: false,
        ListedOnDiscover: Studio.ListedOnDiscover);
}
