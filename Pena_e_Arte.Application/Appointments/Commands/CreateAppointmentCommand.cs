using MediatR;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Appointments;
using Pena_e_Arte.Application.Clients;
using Pena_e_Arte.Application.Common;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Application.Waitlists.Commands;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Domain.Money;
using Pena_e_Arte.Domain.Services;
using Pena_e_Arte.Domain.ValueObjects;

namespace Pena_e_Arte.Application.Appointments.Commands;

// W4: not IQuotaCheckedCommand any more. The pipeline check can't tell a client from staff, and a client's booking is
// never refused for the cap (R6); the handler checks staff itself (R7).
public record CreateAppointmentCommand(CreateAppointmentRequest Request) : IRequest<AppointmentResponse>;

public class CreateAppointmentHandler(
    IAppDbContext db,
    ICurrentTenant tenant,
    ICurrentUser currentUser,
    ISlotLocker slotLocker,
    IJobScheduler jobs,
    IRealtimeNotifier realtime,
    ISender sender,
    IPlanLimitService planLimits,
    IPaymentProvider paymentProvider,
    TimeProvider time,
    IBookingCapNotifier capNotifier)
    : IRequestHandler<CreateAppointmentCommand, AppointmentResponse>
{
    public async Task<AppointmentResponse> Handle(CreateAppointmentCommand command, CancellationToken ct)
    {
        CreateAppointmentRequest req = command.Request;

        // Clients cannot book on behalf of another client — always enforce JWT identity.
        // The JWT carries the IdentityUser id; resolve it to the tenant's Client record.
        Guid clientId;
        if (currentUser.Role == "client")
        {
            Client client = await db.RequireClientForUserAsync(currentUser, ct);
            clientId = client.Id;
        }
        else
        {
            // R7: staff (owner, artist, admin) creating an appointment stay refused at the plan's monthly cap, with
            // the same message as before W4, before anything is written.
            await planLimits.EnsureWithinLimitAsync(QuotaType.AppointmentsPerMonth, ct);

            // Both ids come from the browser: the client must be one of this studio's, and an artist books only for
            // themselves (STAFF-BOOKING).
            clientId = (await db.RequireBookableClientAsync(req.ClientId, ct)).Id;
            req = req with { ArtistId = await StaffBookingArtist.ResolveAsync(db, currentUser, req.ArtistId, ct) };
        }

        // A client booking for themselves is held to the 50-day card-deposit limit; staff booking for a client are
        // not (the client's card payment then opens 50 days before, CreateDepositPaymentCommand).
        AppointmentResponse response;
        try
        {
            response = await CreateAppointmentCoreAsync(
                db, tenant.StudioId, clientId, req, slotLocker, jobs, realtime, sender, planLimits,
                paymentProvider, selfBooking: currentUser.Role == "client", time.GetUtcNow().UtcDateTime, ct);
        }
        catch (SlotAlreadyBookedException) when (currentUser.Role != "client")
        {
            // The connection broke before the answer arrived and staff sent the same booking again. It is theirs: they get
            // it, not "just booked by someone else", which would lead them to book the client twice. Nothing is sent again.
            AppointmentResponse? same = await FindSameStaffBookingAsync(clientId, req, ct);
            if (same is null) throw;
            return same;
        }

        // C09: a booking started from a waitlist claim closes that offer. Never fails the booking.
        if (!string.IsNullOrWhiteSpace(req.WaitlistClaimToken))
            await sender.Send(new CompleteWaitlistClaimCommand(tenant.StudioId, clientId, req.WaitlistClaimToken), ct);

        // R8: a client's request over the cap was kept; tell the owner (once a month). Never throws.
        if (currentUser.Role == "client")
            await capNotifier.NotifyIfOverCapAsync(tenant.StudioId, ct);

        return response;
    }

    /// <summary>An appointment staff made for this client, with this artist, at this very time. There can only be one.</summary>
    private async Task<AppointmentResponse?> FindSameStaffBookingAsync(
        Guid clientId, CreateAppointmentRequest req, CancellationToken ct)
    {
        Appointment? same = await db.Appointments.AsNoTracking()
            .Include(a => a.Service)
            .Include(a => a.Intake)
            .FirstOrDefaultAsync(a =>
                a.ClientId == clientId && a.ArtistId == req.ArtistId && a.Date == req.Date && !a.BookedByClient
                && a.ServiceId == req.ServiceId && (a.ServiceId != null || a.DurationMinutes == req.DurationMinutes)
                && a.Status != AppointmentStatus.Cancelled, ct);
        return same is null ? null : Map(same);
    }

    /// <summary>
    /// Shared appointment-creation core: artist validation, slot lock, conflict check, deposit
    /// calc, Appointment + BookingIntake + categorized Attachments construction, save, reminder
    /// scheduling, realtime notify, created-notification send. Called by both the authenticated
    /// handler above (after resolving clientId from the JWT/request) and
    /// CreateGuestAppointmentHandler (Public/Commands) after provisioning a new guest Client.
    /// Takes studioId explicitly rather than reading ICurrentTenant — the guest caller has no
    /// ambient tenant scope (no JWT) — same shape GetPublicStudioQuery and friends already use
    /// for every other public handler.
    /// <paramref name="selfBooking"/>: true when the client books for themselves (a signed-in client, or a guest).
    /// Each caller states it: the core is shared with the anonymous guest path and can't tell who is calling. A self
    /// booking that needs a deposit, at a studio that can take card deposits, can't start more than 50 days ahead
    /// (<see cref="CardRefundWindow"/>); staff bookings aren't limited here. A booking that staff make with an artist is
    /// confirmed at once (STAFF-BOOKING), because the person who books is the one who would confirm it: the client gets the
    /// confirmation instead of "Booking request received". Without an artist it stays a request, as
    /// ConfirmAppointmentCommand couldn't confirm it either. <paramref name="nowUtc"/> is the caller's injected clock, for
    /// that limit and for the reminders.
    /// </summary>
    internal static async Task<AppointmentResponse> CreateAppointmentCoreAsync(
        IAppDbContext db,
        Guid studioId,
        Guid clientId,
        CreateAppointmentRequest req,
        ISlotLocker slotLocker,
        IJobScheduler jobs,
        IRealtimeNotifier realtime,
        ISender sender,
        IPlanLimitService planLimits,
        IPaymentProvider paymentProvider,
        bool selfBooking,
        DateTime nowUtc,
        CancellationToken ct)
    {
        // Loaded once up front — every deposit/discount rounding below rounds to this studio's
        // currency (Studio has no tenant filter, so no IgnoreQueryFilters() needed here even for
        // the anonymous guest-booking path).
        string studioCurrency = await db.Studios
            .Where(s => s.Id == studioId)
            .Select(s => s.Currency)
            .SingleAsync(ct);

        // Service is resolved up front, before anything derived from duration, because a
        // selected service's own DurationMinutes overrides whatever the request carries —
        // never trusted from the client, same convention as Appointment.DepositAmount never
        // being trusted from the client (see CreateDepositPaymentCommand). Null ServiceId
        // preserves the original free-text/no-service flow exactly as before this field existed.
        Service? service = null;
        if (req.ServiceId is Guid serviceId)
        {
            // IgnoreQueryFilters(): this core is shared with the anonymous guest-booking path,
            // which has no ambient tenant scope.
            service = await db.Services.IgnoreQueryFilters()
                .FirstOrDefaultAsync(s => s.StudioId == studioId && s.DeletedAt == null && s.Id == serviceId && s.IsActive, ct)
                ?? throw new NotFoundException(nameof(Service), serviceId);
        }

        int durationMinutes = service?.DurationMinutes ?? req.DurationMinutes;
        DateTime requestEnd = req.Date.AddMinutes(durationMinutes);
        bool confirmedAtOnce = !selfBooking && req.ArtistId is not null;

        Artist? artist = null;
        if (req.ArtistId is Guid artistId)
        {
            // IgnoreQueryFilters(): this core is shared with the anonymous guest-booking path,
            // which has no ambient tenant scope — see ArtistAvailabilityExtensions' doc comment
            // for why every query here must bypass the (Guid.Empty-scoped, for an anonymous
            // caller) global filter in favor of the explicit studioId predicate.
            artist = await db.Artists.IgnoreQueryFilters()
                .FirstOrDefaultAsync(a => a.StudioId == studioId && a.DeletedAt == null && a.Id == artistId, ct)
                ?? throw new NotFoundException(nameof(Artist), artistId);

            (bool available, string? reason) = await db.CheckArtistScheduleAsync(
                studioId, artistId, req.Date, durationMinutes, ct);

            if (!available)
                throw new BusinessRuleViolationException(reason ?? "The artist is not available at that time.");
        }
        else
        {
            // ── Studio-choice path. Soft "someone can do this" check; no specific artist
            // resource is claimed here — the real per-artist claim happens in
            // AssignAppointmentArtistCommand. ──
            bool anyoneAvailable = await db.IsAnyArtistAvailableAsync(studioId, req.Date, durationMinutes, ct);

            if (!anyoneAvailable)
                throw new BusinessRuleViolationException(
                    "No artist is available at that date and time. Please choose a different slot.");
        }

        // First-line guard only: a cheap Redis lock on the exact start minute that turns away an
        // identical double-click early. It is NOT what prevents double-booking — it misses overlapping
        // bookings with different start times and fails open when Redis is down. The database claim
        // below is the authoritative guard.
        bool locked = req.ArtistId is Guid lockArtistId
            && await slotLocker.TryAcquireLockAsync(studioId, lockArtistId, req.Date, ct);

        if (req.ArtistId is not null && !locked) throw new SlotAlreadyBookedException();

        try
        {
            // The authoritative double-booking guard: a transaction holding the artist's booking lock,
            // so the overlap check and the insert below run alone for this artist. A concurrent
            // overlapping booking waits here, then its overlap check sees this one and it gets
            // SlotAlreadyBookedException. Committed right after the appointment is saved.
            // Studio-choice bookings (no artist) claim nothing here — AssignAppointmentArtistCommand
            // makes the real per-artist claim.
            await using IBookingClaim? claim = req.ArtistId is Guid claimArtistId
                ? await db.ClaimArtistForBookingAsync(studioId, claimArtistId, ct)
                : null;

            if (req.ArtistId is Guid checkArtistId)
            {
                bool conflict = await db.Appointments.IgnoreQueryFilters().AnyAsync(a =>
                    a.StudioId == studioId &&
                    a.DeletedAt == null &&
                    a.ArtistId == checkArtistId &&
                    a.Date < requestEnd &&
                    a.EndDate > req.Date &&
                    a.Status != AppointmentStatus.Cancelled, ct);

                if (conflict) throw new SlotAlreadyBookedException();
            }

            // Package-covered booking: skip DepositCalculator entirely (already paid for via the
            // package purchase) rather than computing a deposit that will just be zeroed out.
            PackagePurchase? packagePurchase = null;
            decimal depositAmount;
            DepositStatus depositStatus;

            if (req.PackagePurchaseId is Guid packagePurchaseId)
            {
                packagePurchase = await db.PackagePurchases.IgnoreQueryFilters()
                    .FirstOrDefaultAsync(p => p.StudioId == studioId && p.DeletedAt == null && p.Id == packagePurchaseId, ct)
                    ?? throw new NotFoundException(nameof(PackagePurchase), packagePurchaseId);

                if (packagePurchase.ClientId != clientId)
                    throw new NotFoundException(nameof(PackagePurchase), packagePurchaseId);

                if (packagePurchase.SessionsRemaining <= 0)
                    throw new BusinessRuleViolationException("This package has no sessions remaining.");

                depositAmount = 0;
                depositStatus = DepositStatus.PrePaid;
            }
            else
            {
                // Single-active is enforced by the deposit rule handlers; ordering by
                // UpdatedAt keeps selection deterministic even against legacy data. Only read when
                // no service deposit replaces the rule.
                DepositRule? rule = service?.DepositAmount is null
                    ? await db.DepositRules
                        .IgnoreQueryFilters()
                        .Where(r => r.StudioId == studioId && r.DeletedAt == null && r.IsActive)
                        .OrderByDescending(r => r.UpdatedAt)
                        .FirstOrDefaultAsync(ct)
                    : null;

                depositAmount = BaseDeposit(service, rule, artist?.HourlyRate, durationMinutes, studioCurrency);
                depositStatus = DepositStatus.Pending;
            }

            // The 50-day card-deposit limit (CardRefundWindow), judged on the deposit before codes and credit, the
            // same figure the booking forms estimate and the slot list is cut by.
            if (selfBooking)
                await EnsureWithinCardDepositLimitAsync(
                    db, paymentProvider, studioId, depositAmount, req.Date, nowUtc, ct);

            // ── Discount stacking order (documented once, here, rather than scattered across
            // uncoordinated edits): promo code → gift card → referral-code redemption →
            // referral-reward redemption, each applied to whatever remains after the previous
            // one, floored at 0. Gift card (P1 Group 3) redemption at booking time doesn't
            // exist — gift cards are redeemed separately, not wired into this handler. Entire
            // block skipped for a package-covered booking: depositAmount is already 0 (paid for
            // via the package purchase), so applying a discount would do nothing except
            // needlessly consume the client's code/reward for zero benefit.
            // IgnoreQueryFilters() throughout this block for the same reason as
            // Artists/DepositRules above — this core is shared with the anonymous
            // guest-booking path, which has no ambient tenant scope.
            bool promoCodeApplied = false;
            ClientReferralCode? redeemedReferralCode = null;
            ClientReferralReward? spentReward = null;

            if (packagePurchase is null)
            {
                if (!string.IsNullOrWhiteSpace(req.PromoCode))
                {
                    string normalizedCode = req.PromoCode.Trim().ToUpperInvariant();
                    DateTime now = DateTime.UtcNow;

                    PromoCode? promoCode = await db.PromoCodes
                        .IgnoreQueryFilters()
                        .FirstOrDefaultAsync(p =>
                            p.StudioId == studioId &&
                            p.DeletedAt == null &&
                            p.IsActive &&
                            p.Code == normalizedCode &&
                            (p.ExpiresAt == null || p.ExpiresAt > now) &&
                            (p.MaxRedemptions == null || p.RedemptionCount < p.MaxRedemptions.Value), ct);

                    // A guest fat-fingering a promo code should never block their booking — a
                    // missing/expired/exhausted/wrong-studio code is silently ignored rather than
                    // thrown; PromoCodeApplied on the response tells the frontend whether to show
                    // a "not recognized" note.
                    if (promoCode is not null)
                    {
                        decimal discount = promoCode.AmountFixed
                            ?? CurrencyCatalog.Round(depositAmount * (promoCode.AmountPercent ?? 0m) / 100m, studioCurrency);

                        depositAmount = Math.Max(0m, depositAmount - discount);
                        promoCode.RedemptionCount++;
                        promoCode.UpdatedAt = now;
                        promoCodeApplied = true;
                    }
                }

                if (!string.IsNullOrWhiteSpace(req.ReferralCode))
                {
                    redeemedReferralCode = await db.ClientReferralCodes.IgnoreQueryFilters()
                        .FirstOrDefaultAsync(c => c.StudioId == studioId && c.DeletedAt == null && c.Code == req.ReferralCode, ct)
                        ?? throw new BusinessRuleViolationException("That referral code isn't valid for this studio.");

                    if (redeemedReferralCode.ReferrerClientId == clientId)
                        throw new BusinessRuleViolationException("You can't redeem your own referral code.");

                    bool alreadyRedeemed = await db.ClientReferralRedemptions.IgnoreQueryFilters().AnyAsync(r =>
                        r.ClientReferralCodeId == redeemedReferralCode.Id && r.RedeemedByClientId == clientId, ct);
                    if (alreadyRedeemed)
                        throw new BusinessRuleViolationException("You've already redeemed this referral code.");

                    depositAmount = Math.Max(0, CurrencyCatalog.Round(
                        depositAmount - depositAmount * redeemedReferralCode.RewardPercent / 100m, studioCurrency));
                }

                if (req.ReferralRewardId is Guid rewardId)
                {
                    spentReward = await db.ClientReferralRewards.IgnoreQueryFilters()
                        .FirstOrDefaultAsync(r => r.Id == rewardId && r.DeletedAt == null, ct)
                        ?? throw new NotFoundException(nameof(ClientReferralReward), rewardId);

                    if (spentReward.ClientId != clientId)
                        throw new BusinessRuleViolationException("This referral reward doesn't belong to you.");
                    if (spentReward.IsRedeemed)
                        throw new BusinessRuleViolationException("This referral reward has already been redeemed.");

                    depositAmount = Math.Max(0, CurrencyCatalog.Round(
                        depositAmount - depositAmount * spentReward.RewardPercent / 100m, studioCurrency));
                }
            }

            Appointment appointment = new()
            {
                StudioId = studioId,
                ArtistId = artist?.Id,
                ClientId = clientId,
                ServiceId = service?.Id,
                Service = service,
                Date = req.Date,
                EndDate = requestEnd,
                DurationMinutes = durationMinutes,
                Status = confirmedAtOnce ? AppointmentStatus.Confirmed : AppointmentStatus.Pending,
                DepositStatus = depositStatus,
                BookedByClient = selfBooking, // W6: client or guest, not staff (the monthly summary's after-hours count)
                DepositAmount = depositAmount,
                Notes = req.Notes
            };

            appointment.Intake = new BookingIntake
            {
                StudioId = studioId,
                TattooDescription = req.TattooDescription,
                Style = req.Style,
                SafetyNotes = req.SafetyNotes,
                DesiredPlacement = new BodyMap { Locations = req.DesiredPlacementLocations?.ToList() ?? [] },
                ReferralSource = req.ReferralSource is null
                    ? null
                    : Enum.Parse<ReferralSource>(req.ReferralSource),
                ReferralSourceOther = req.ReferralSourceOther,
            };

            foreach (AppointmentImageRequest image in req.Images ?? [])
            {
                appointment.Attachments.Add(new AppointmentAttachment
                {
                    StudioId = studioId,
                    ImageUrl = image.Url,
                    UploadedAt = DateTime.UtcNow,
                    Category = Enum.Parse<AppointmentAttachmentCategory>(image.Category),
                });
            }

            db.Appointments.Add(appointment);

            if (packagePurchase is not null)
            {
                packagePurchase.SessionsRemaining--;
                packagePurchase.UpdatedAt = DateTime.UtcNow;
            }

            await db.SaveChangesAsync(ct);

            // The appointment is saved: release the artist's booking lock.
            if (claim is not null)
                await claim.CommitAsync(ct);

            // Write-through cache invalidation — the next EnsureWithinLimitAsync call for
            // this studio reflects this new appointment immediately instead of up to 30s later.
            await planLimits.InvalidateUsageCacheAsync(QuotaType.AppointmentsPerMonth, ct);

            AppointmentReminders.Plan(jobs, appointment, nowUtc);

            if (redeemedReferralCode is not null)
            {
                // Ids are client-generated (TenantEntity.Id = Guid.NewGuid() at construction),
                // not DB-assigned — safe to reference redemption.Id before SaveChangesAsync.
                ClientReferralRedemption redemption = new()
                {
                    StudioId = studioId,
                    ClientReferralCodeId = redeemedReferralCode.Id,
                    RedeemedByClientId = clientId,
                    AppointmentId = appointment.Id,
                };
                db.ClientReferralRedemptions.Add(redemption);
                redeemedReferralCode.RedemptionCount++;
                redeemedReferralCode.UpdatedAt = DateTime.UtcNow;

                // Two-sided: the referrer doesn't get their discount applied to anything right
                // now (they aren't necessarily booking) — they get a spendable credit instead.
                db.ClientReferralRewards.Add(new ClientReferralReward
                {
                    StudioId = studioId,
                    ClientId = redeemedReferralCode.ReferrerClientId,
                    SourceRedemptionId = redemption.Id,
                    RewardPercent = redeemedReferralCode.RewardPercent,
                    IsRedeemed = false,
                });
            }

            if (spentReward is not null)
            {
                spentReward.IsRedeemed = true;
                spentReward.RedeemedOnAppointmentId = appointment.Id;
                spentReward.UpdatedAt = DateTime.UtcNow;
            }

            await db.SaveChangesAsync(ct);

            AppointmentResponse response = Map(appointment, promoCodeApplied: promoCodeApplied);
            await realtime.NotifyStudioAsync(studioId, "AppointmentCreated", response, ct);

            if (confirmedAtOnce)
            {
                StaffBookingDeposit deposit = await DepositToMentionAsync(db, paymentProvider, appointment, nowUtc, ct);
                await sender.Send(new SendAppointmentConfirmationCommand(appointment.Id, deposit), ct);
                await sender.Send(new SendStaffBookingNotificationCommand(appointment.Id), ct);
            }
            else
            {
                await sender.Send(new SendAppointmentCreatedNotificationCommand(appointment.Id), ct);
            }
            jobs.EnqueueWebhookDelivery(studioId, "appointment.created", appointment.Id);

            return response;
        }
        finally
        {
            if (req.ArtistId is Guid unlockArtistId)
                await slotLocker.ReleaseLockAsync(studioId, unlockArtistId, req.Date, ct);
        }
    }

    /// <summary>
    /// How the client of a staff booking can pay its deposit, for the sentence in the confirmation. "In My bookings" only
    /// for somebody with an account, and only when a card can be charged there now; My bookings has nothing to pay with
    /// otherwise.
    /// </summary>
    private static async Task<StaffBookingDeposit> DepositToMentionAsync(
        IAppDbContext db, IPaymentProvider paymentProvider, Appointment appointment, DateTime nowUtc, CancellationToken ct)
    {
        if (appointment.DepositStatus != DepositStatus.Pending || appointment.DepositAmount <= 0m)
            return StaffBookingDeposit.None;

        bool byCard = CardRefundWindow.CanTakeCardDepositFor(appointment.Date, nowUtc)
            && await db.Clients.AnyAsync(c => c.Id == appointment.ClientId && c.UserId != null, ct)
            && await Payments.CardDepositAvailability.IsPossibleAsync(db, paymentProvider, appointment.StudioId, ct);
        return byCard ? StaffBookingDeposit.InMyBookingsOrCash : StaffBookingDeposit.CashAtTheStudio;
    }

    /// <summary>
    /// A booking's deposit before any promo code, referral code or credit: the service's own deposit, which REPLACES
    /// the studio's DepositRule entirely (Vagaro/Fresha convention: a service's own deposit is the policy for that
    /// service), else the rule through DepositCalculator. A package-covered booking has none and doesn't come here.
    /// </summary>
    internal static decimal BaseDeposit(
        Service? service, DepositRule? rule, decimal? artistHourlyRate, int durationMinutes, string currency) =>
        service?.DepositAmount ?? DepositCalculator.Calculate(rule, artistHourlyRate, durationMinutes, currency);

    /// <summary>
    /// Refuses a self booking that would take a card deposit more than 50 days before its start (POK's 55-day refund
    /// window, <see cref="CardRefundWindow"/>). Only when a deposit is due and the studio can take card deposits right
    /// now (<see cref="Payments.CardDepositAvailability"/>): with no deposit, or cash only, there is no limit. A studio
    /// that connects POK later is still covered: CreateDepositPaymentCommand won't mint a card order until 50 days
    /// before the start.
    /// </summary>
    internal static async Task EnsureWithinCardDepositLimitAsync(
        IAppDbContext db, IPaymentProvider paymentProvider, Guid studioId, decimal baseDeposit,
        DateTime startUtc, DateTime nowUtc, CancellationToken ct)
    {
        if (baseDeposit <= 0m || CardRefundWindow.CanTakeCardDepositFor(startUtc, nowUtc))
            return;
        if (!await Payments.CardDepositAvailability.IsPossibleAsync(db, paymentProvider, studioId, ct))
            return;

        throw new CardDepositDateLimitException(CardDepositTooFarAheadMessage, CardRefundWindow.LatestCardDepositStart(nowUtc));
    }

    /// <summary>
    /// The same limit, judged from a request before anything is written: the guest path calls it before it creates
    /// the guest's login, so a refused booking never leaves an orphaned account (which would also turn the guest's
    /// next try into the "email already has an account" path). Needs the studio's tenant scope already set, as the
    /// guest handler does; a service or artist that doesn't exist is left for the core to refuse.
    /// </summary>
    internal static async Task EnsureRequestWithinCardDepositLimitAsync(
        IAppDbContext db, IPaymentProvider paymentProvider, Guid studioId, CreateAppointmentRequest req,
        DateTime nowUtc, CancellationToken ct)
    {
        if (req.PackagePurchaseId is not null || CardRefundWindow.CanTakeCardDepositFor(req.Date, nowUtc))
            return;

        Service? service = req.ServiceId is Guid serviceId
            ? await db.Services.FirstOrDefaultAsync(s => s.Id == serviceId && s.IsActive, ct)
            : null;
        decimal? hourlyRate = req.ArtistId is Guid artistId
            ? await db.Artists.Where(a => a.Id == artistId).Select(a => a.HourlyRate).FirstOrDefaultAsync(ct)
            : null;
        DepositRule? rule = service?.DepositAmount is null
            ? await db.DepositRules.Where(r => r.IsActive).OrderByDescending(r => r.UpdatedAt).FirstOrDefaultAsync(ct)
            : null;
        string currency = await db.Studios.Where(s => s.Id == studioId).Select(s => s.Currency).SingleAsync(ct);
        int durationMinutes = service?.DurationMinutes ?? req.DurationMinutes;

        await EnsureWithinCardDepositLimitAsync(
            db, paymentProvider, studioId, BaseDeposit(service, rule, hourlyRate, durationMinutes, currency),
            req.Date, nowUtc, ct);
    }

    internal const string CardDepositTooFarAheadMessage =
        "Bookings with a deposit can be made up to 50 days ahead. Choose an earlier date, or contact the studio to " +
        "book further ahead.";

    internal static AppointmentResponse Map(
        Appointment a, string? clientName = null, string? artistName = null, Guid? clientUserId = null,
        bool promoCodeApplied = false) =>
        new(
            a.Id, a.StudioId, a.ArtistId, a.ClientId,
            a.Date, a.EndDate, a.DurationMinutes,
            a.Status.ToString(), a.DepositStatus.ToString(),
            a.DepositAmount, a.Notes, a.CreatedAt,
            a.CancellationReason?.ToString(),
            a.AftercareSentAt,
            clientName,
            // No photos from here (RUN10): a stored reference is not something a browser can open, and this response
            // also goes to the studio's live-update group. The four reads that show photos add signed links with
            // AppointmentPhotos.WithPhotos.
            ImageUrls: null,
            artistName,
            clientUserId,
            a.Intake?.TattooDescription,
            a.Intake?.Style,
            a.Intake?.SafetyNotes,
            a.Intake?.DesiredPlacement.Locations,
            a.Intake?.ReferralSource?.ToString(),
            a.Intake?.ReferralSourceOther,
            Attachments: null,
            promoCodeApplied,
            a.ServiceId,
            a.Service?.Name);
}
