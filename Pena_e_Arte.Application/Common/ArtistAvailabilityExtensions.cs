using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;

namespace Pena_e_Arte.Application.Common;

public static class ArtistAvailabilityExtensions
{
    /// <summary>
    /// Whether a client can book anyone here at all: an active artist with at least one working day. One artist when
    /// <paramref name="artistId"/> is given. It says nothing about a free time. The public pages show a Book button only
    /// when this is true (Phi, 23 Dec 2026). IgnoreQueryFilters() with an explicit studioId: the visitor is anonymous,
    /// see <see cref="IsAnyArtistAvailableAsync"/>.
    /// </summary>
    public static Task<bool> CanBeBookedAsync(
        this IAppDbContext db, Guid studioId, Guid? artistId, CancellationToken ct) =>
        db.ArtistSchedules.IgnoreQueryFilters().AnyAsync(
            s => s.StudioId == studioId && s.DeletedAt == null && s.IsAvailable
                 && (artistId == null || s.ArtistId == artistId)
                 && db.Artists.IgnoreQueryFilters().Any(
                     a => a.Id == s.ArtistId && a.StudioId == studioId && a.IsActive && a.DeletedAt == null), ct);

    /// <summary>
    /// A new artist can be booked on the studio's open days until someone changes it (Phi, 23 Dec 2026): without a
    /// schedule an artist is unavailable on every day. A copy at this moment; changing the studio's hours later doesn't
    /// change the artist's. Reads by the artist's own StudioId, with IgnoreQueryFilters(): someone who accepts an
    /// invitation still carries the old studio's token. The caller saves, so artist and schedule are written together.
    /// </summary>
    public static async Task AddStudioHoursAsScheduleAsync(this IAppDbContext db, Artist artist, CancellationToken ct)
    {
        List<StudioHours> openDays = await db.StudioHours.IgnoreQueryFilters().AsNoTracking()
            .Where(h => h.StudioId == artist.StudioId && h.DeletedAt == null && h.IsOpen)
            .ToListAsync(ct);

        db.ArtistSchedules.AddRange(openDays.Select(h => new ArtistSchedule
        {
            ArtistId = artist.Id,
            StudioId = artist.StudioId,
            DayOfWeek = h.DayOfWeek,
            StartTime = h.StartTime,
            EndTime = h.EndTime,
            IsAvailable = true,
        }));
    }

    /// <summary>
    /// True if the studio is open (StudioClosures, StudioHours) at [date, date +
    /// durationMinutes) AND at least one active artist has open schedule, no
    /// time-off, and no conflicting appointment covering that window. Used
    /// only for the "book with the studio" path, where no specific artist has been chosen yet —
    /// this is a soft, advisory check. AssignAppointmentArtistCommand re-validates the specific
    /// artist actually chosen at assignment time, under a real per-artist lock, independent of
    /// this.
    /// Takes an explicit studioId AND calls IgnoreQueryFilters() on every query — approved
    /// exception, see architecture.md IgnoreQueryFilters() table — because this is called from
    /// both an authenticated context (CreateAppointmentCommand, RescheduleAppointmentCommand,
    /// CheckSlotAvailabilityQuery — ICurrentTenant.StudioId populated) and an anonymous one
    /// (CreateGuestAppointmentCommand via CreateAppointmentCoreAsync,
    /// CheckPublicSlotAvailabilityQuery — no JWT at all). For an anonymous caller,
    /// ICurrentTenant.StudioId defaults to Guid.Empty (CurrentTenantService), so EF Core's
    /// global query filter (StudioId == tenant.StudioId) would silently AND against every query
    /// below in addition to the explicit studioId predicate — always producing zero rows,
    /// regardless of the real studio — unless the ambient filter is explicitly bypassed here.
    /// The explicit studioId predicate makes IgnoreQueryFilters() safe for the authenticated
    /// caller too: results are identical either way since the predicate already scopes
    /// correctly. Found and fixed during the guest-checkout booking prompt, 2026-08-31 — every
    /// query in this file originally relied on the ambient filter alone and would have silently
    /// returned "unavailable"/empty for every guest request.
    /// </summary>
    public static async Task<bool> IsAnyArtistAvailableAsync(
        this IAppDbContext db, Guid studioId, DateTime date, int durationMinutes, CancellationToken ct)
    {
        SlotWindow w = await db.ToStudioWindowAsync(studioId, date, durationMinutes, ct);
        DayOfWeek day = w.Day;
        TimeSpan startTime = w.StartTime;
        TimeSpan endTime = w.EndTime;

        bool studioClosed = await db.StudioClosures.IgnoreQueryFilters().AnyAsync(
            c => c.StudioId == studioId && c.DeletedAt == null
                 && c.StartDate <= w.LocalDate && c.EndDate >= w.LocalDate, ct);
        if (studioClosed) return false;

        StudioHours? studioHours = await db.StudioHours.IgnoreQueryFilters().FirstOrDefaultAsync(
            h => h.StudioId == studioId && h.DeletedAt == null && h.DayOfWeek == day, ct);
        if (StudioHoursRefusal(w, studioHours) is not null) return false;

        List<Guid> candidateArtistIds = await db.Artists
            .IgnoreQueryFilters()
            .Where(a => a.StudioId == studioId && a.IsActive && a.DeletedAt == null)
            .Select(a => a.Id)
            .ToListAsync(ct);
        if (candidateArtistIds.Count == 0) return false;

        // Batched — one query per check across every candidate artist, instead of the previous
        // per-artist loop (3 sequential queries × N artists, a real N+1 now reachable by
        // anonymous traffic via the guest-checkout/public-availability paths). Same semantics:
        // an artist clears this check iff it has a matching schedule AND is not on time-off AND
        // has no conflicting appointment. Found via /code-review, 2026-09-01.
        HashSet<Guid> scheduledArtistIds = (await db.ArtistSchedules.IgnoreQueryFilters()
            .Where(s => s.StudioId == studioId && s.DeletedAt == null
                        && candidateArtistIds.Contains(s.ArtistId) && s.DayOfWeek == day && s.IsAvailable
                        && startTime >= s.StartTime && endTime <= s.EndTime)
            .Select(s => s.ArtistId)
            .ToListAsync(ct))
            .ToHashSet();
        if (scheduledArtistIds.Count == 0) return false;

        HashSet<Guid> onTimeOffArtistIds = (await db.ArtistTimeOffs.IgnoreQueryFilters()
            .Where(t => t.StudioId == studioId && t.DeletedAt == null
                        && candidateArtistIds.Contains(t.ArtistId)
                        && t.StartDate <= w.LocalDate && t.EndDate >= w.LocalDate)
            .Select(t => t.ArtistId)
            .ToListAsync(ct))
            .ToHashSet();

        HashSet<Guid> conflictedArtistIds = (await db.Appointments.IgnoreQueryFilters()
            .Where(a => a.StudioId == studioId && a.DeletedAt == null
                        && a.ArtistId != null && candidateArtistIds.Contains(a.ArtistId.Value)
                        && a.Date < w.UtcEnd && a.EndDate > w.UtcStart
                        && a.Status != AppointmentStatus.Cancelled)
            .Select(a => a.ArtistId!.Value)
            .ToListAsync(ct))
            .ToHashSet();

        return candidateArtistIds.Any(id =>
            scheduledArtistIds.Contains(id) && !onTimeOffArtistIds.Contains(id) && !conflictedArtistIds.Contains(id));
    }

    /// <summary>
    /// Schedule-side specific-artist availability (studio-closure → studio hours →
    /// artist schedule → artist's own hours → time-off — deliberately NO conflict check).
    /// "Studio hours" (StudioHours, added 2026-09-09) is a studio-wide day/time gate,
    /// distinct from "artist's own hours" (the StartTime/EndTime on the artist's own
    /// ArtistSchedule row for that day) — an artist can never be booked outside either.
    /// Shared by CreateAppointmentCommand's
    /// CreateAppointmentCoreAsync (both authenticated and guest paths) for its PRE-LOCK check,
    /// and by <see cref="CheckArtistSlotAvailabilityAsync"/> below. Kept separate from the
    /// conflict check because CreateAppointmentCoreAsync must run its authoritative conflict
    /// check AFTER taking the artist booking claim (IAppDbContext.ClaimArtistForBookingAsync, a
    /// database row lock on the artist — race safety: two concurrent requests could both pass a
    /// pre-lock conflict check). That post-lock check still throws SlotAlreadyBookedException.
    /// IgnoreQueryFilters() + explicit studioId — see <see cref="IsAnyArtistAvailableAsync"/>'s
    /// doc comment for why both are required for the anonymous/guest callers.
    /// Note: prior to this extraction, CreateAppointmentHandler's inline specific-artist check
    /// did NOT check StudioClosures (only the any-artist path did) — that gap is closed here as
    /// a side effect of sharing this chain; see architecture.md's 2026-08-31 log entry.
    /// </summary>
    public static async Task<(bool Available, string? Reason)> CheckArtistScheduleAsync(
        this IAppDbContext db, Guid studioId, Guid artistId, DateTime date, int durationMinutes,
        CancellationToken ct)
    {
        SlotWindow w = await db.ToStudioWindowAsync(studioId, date, durationMinutes, ct);
        DayOfWeek day = w.Day;

        bool studioClosed = await db.StudioClosures.IgnoreQueryFilters().AnyAsync(
            c => c.StudioId == studioId && c.DeletedAt == null
                 && c.StartDate <= w.LocalDate && c.EndDate >= w.LocalDate, ct);
        if (studioClosed)
            return (false, StudioClosedReason);

        StudioHours? studioHours = await db.StudioHours.IgnoreQueryFilters().FirstOrDefaultAsync(
            h => h.StudioId == studioId && h.DeletedAt == null && h.DayOfWeek == day, ct);
        if (StudioHoursRefusal(w, studioHours) is string hoursRefusal)
            return (false, hoursRefusal);

        ArtistSchedule? schedule = await db.ArtistSchedules
            .IgnoreQueryFilters()
            .Where(s => s.StudioId == studioId && s.DeletedAt == null && s.ArtistId == artistId &&
                        s.DayOfWeek == day && s.IsAvailable)
            .FirstOrDefaultAsync(ct);

        if (ArtistScheduleRefusal(w, schedule) is string scheduleRefusal)
            return (false, scheduleRefusal);

        bool onLeave = await db.ArtistTimeOffs.IgnoreQueryFilters().AnyAsync(
            t => t.StudioId == studioId && t.DeletedAt == null && t.ArtistId == artistId &&
                 t.StartDate <= w.LocalDate && t.EndDate >= w.LocalDate, ct);

        if (onLeave)
            return (false, OnLeaveReason);

        return (true, null);
    }

    // ── The rule steps, shared by the one-slot chain above and AvailableSlots (C03, slice 7) ──
    // The chain reads one row at a time; AvailableSlots reads a range of rows once. Both decide with these
    // functions, so the slot list cannot grow a second idea of what "open" means.

    internal const string StudioClosedReason = "Studio is closed that day.";
    internal const string OnLeaveReason = "Artist is on leave that day.";
    internal const string AlreadyBookedReason = "That slot is already booked.";

    /// <summary>Null when the studio's hours for the window's day hold the whole window.</summary>
    internal static string? StudioHoursRefusal(SlotWindow w, StudioHours? studioHours)
    {
        if (studioHours is null || !studioHours.IsOpen)
            return StudioClosedReason;
        if (w.StartTime < studioHours.StartTime || w.EndTime > studioHours.EndTime)
            return $"Outside studio hours ({studioHours.StartTime:hh\\:mm}–{studioHours.EndTime:hh\\:mm}).";
        return null;
    }

    /// <summary>
    /// Null when the artist's available schedule row for the window's day holds the whole window. The row
    /// passed must be the artist's IsAvailable row for that day (uix_artist_schedule_artist_day allows one
    /// per artist and day), or null.
    /// </summary>
    internal static string? ArtistScheduleRefusal(SlotWindow w, ArtistSchedule? schedule)
    {
        if (schedule is null)
            return $"Artist is not available on {w.Day}s.";
        if (w.StartTime < schedule.StartTime || w.EndTime > schedule.EndTime)
            return $"Outside artist's hours ({schedule.StartTime:hh\\:mm}–{schedule.EndTime:hh\\:mm}).";
        return null;
    }

    /// <summary>
    /// Full specific-artist availability chain (<see cref="CheckArtistScheduleAsync"/> +
    /// conflict check) — used by CheckSlotAvailabilityHandler and the public
    /// CheckPublicSlotAvailabilityQuery, where there is no subsequent lock/create step and the
    /// caller just wants a single yes/no/why preview. NOT used by CreateAppointmentCoreAsync's
    /// pre-lock check — see CheckArtistScheduleAsync's doc comment for why.
    /// <paramref name="excludeAppointmentId"/> (E04b, A02): the appointment being moved, so it doesn't
    /// conflict with its own current slot, exactly as RescheduleAppointmentHandler's save excludes it.
    /// Null for every other caller. The caller must have checked that the excluded appointment is one
    /// the requester may move (CheckSlotAvailabilityHandler does).
    /// </summary>
    public static async Task<(bool Available, string? Reason)> CheckArtistSlotAvailabilityAsync(
        this IAppDbContext db, Guid studioId, Guid artistId, DateTime date, int durationMinutes,
        CancellationToken ct, Guid? excludeAppointmentId = null)
    {
        (bool available, string? reason) = await db.CheckArtistScheduleAsync(studioId, artistId, date, durationMinutes, ct);
        if (!available) return (available, reason);

        DateTime start = TimezoneUtils.AsUtc(date);
        DateTime end = start.AddMinutes(durationMinutes);
        bool conflict = await db.Appointments.IgnoreQueryFilters().AnyAsync(a =>
            a.StudioId == studioId &&
            a.DeletedAt == null &&
            (excludeAppointmentId == null || a.Id != excludeAppointmentId) &&
            a.ArtistId == artistId &&
            a.Date < end &&
            a.EndDate > start &&
            a.Status != AppointmentStatus.Cancelled, ct);

        if (conflict)
            return (false, AlreadyBookedReason);

        return (true, null);
    }

    /// <summary>
    /// A requested slot as both UTC instants (for conflicts with stored appointments, which are
    /// UTC) and the studio's local wall clock (for StudioHours, ArtistSchedules, closures and time
    /// off, which are all studio-local) — G-1: these used to compare the UTC instant's TimeOfDay
    /// and DayOfWeek with local hours, refusing the first 1–2 hours of an Albanian studio's day and
    /// accepting 1–2 hours after closing. EndTime is measured from the start's local midnight, so a
    /// slot that runs past midnight ends after 24:00 and fails every "ends by closing time" check.
    /// </summary>
    internal readonly record struct SlotWindow(
        DateTime UtcStart, DateTime UtcEnd, DateTime LocalDate, DayOfWeek Day, TimeSpan StartTime, TimeSpan EndTime);

    internal static async Task<SlotWindow> ToStudioWindowAsync(
        this IAppDbContext db, Guid studioId, DateTime date, int durationMinutes, CancellationToken ct)
    {
        string? timezone = await db.StudioTimezoneAsync(studioId, ct);
        return ToStudioWindow(timezone, date, durationMinutes);
    }

    internal static Task<string?> StudioTimezoneAsync(this IAppDbContext db, Guid studioId, CancellationToken ct) =>
        db.Studios.IgnoreQueryFilters()
            .Where(s => s.Id == studioId)
            .Select(s => s.Timezone)
            .FirstOrDefaultAsync(ct);

    /// <summary>The window for a requested start in a studio's zone. Pure, so AvailableSlots builds it identically.</summary>
    internal static SlotWindow ToStudioWindow(string? timezone, DateTime date, int durationMinutes)
    {
        DateTime utcStart = TimezoneUtils.AsUtc(date);
        DateTime utcEnd = utcStart.AddMinutes(durationMinutes);
        DateTime localStart = TimezoneUtils.ToStudioLocalForRules(utcStart, timezone);
        DateTime localEnd = TimezoneUtils.ToStudioLocalForRules(utcEnd, timezone);

        return new SlotWindow(
            utcStart, utcEnd, localStart.Date, localStart.DayOfWeek, localStart.TimeOfDay, localEnd - localStart.Date);
    }
}
