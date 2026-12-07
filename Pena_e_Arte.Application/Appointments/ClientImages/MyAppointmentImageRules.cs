using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Common;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Appointments.ClientImages;

/// <summary>
/// PB1 (6 Dec 2026): a client adds reference images to their own appointment after booking. The rules both routes
/// (upload URL, attach) and the appointment page share, so they cannot disagree.
/// </summary>
public static class MyAppointmentImageRules
{
    /// <summary>The same cap as when booking: the booking validators' constant, not a second copy of it.</summary>
    public const int MaxReferenceImages = BookingContentValidationRules.MaxImagesPerCategory;

    /// <summary>Images only, as the booking form accepts (no PDF). The file extension comes from here, never from a
    /// client-supplied file name.</summary>
    public static readonly IReadOnlyDictionary<string, string> ExtensionsByContentType = new Dictionary<string, string>
    {
        ["image/jpeg"] = "jpg",
        ["image/png"] = "png",
        ["image/webp"] = "webp",
    };

    /// <summary>
    /// Where this appointment's client-added reference images live. Built by the server from the appointment alone:
    /// the general upload route lets the caller name a folder, this one does not.
    /// </summary>
    public static string KeyPrefix(Guid studioId, Guid appointmentId) =>
        $"{studioId}/appointments/{appointmentId}/reference/";

    /// <summary>Images can be added while the appointment is still ahead and not cancelled, completed or missed.</summary>
    public static bool CanAdd(AppointmentStatus status, DateTime startsAtUtc, DateTime nowUtc) =>
        status is AppointmentStatus.Pending or AppointmentStatus.Confirmed && startsAtUtc > nowUtc;

    /// <summary>
    /// The caller's own appointment, if images can still be added to it. Anything else is a 404, never a 403 or a
    /// 422: another client's appointment, a past one and a cancelled one must look the same as one that does not exist.
    /// </summary>
    public static async Task<Appointment> LoadOpenOwnAppointmentAsync(
        IAppDbContext db, ICurrentUser currentUser, Guid appointmentId, DateTime nowUtc, CancellationToken ct)
    {
        Appointment? appointment = await db.Appointments
            .Include(a => a.Attachments)
            .FirstOrDefaultAsync(a => a.Id == appointmentId, ct);

        Client? me = appointment is null ? null : await db.FindClientForUserAsync(currentUser, ct);
        if (appointment is null || me is null || me.Id != appointment.ClientId
            || !CanAdd(appointment.Status, appointment.Date, nowUtc))
            throw new NotFoundException(nameof(Appointment), appointmentId);

        return appointment;
    }

    public static int ReferenceImageCount(Appointment appointment) =>
        appointment.Attachments.Count(x => x.Category == AppointmentAttachmentCategory.Reference);
}
