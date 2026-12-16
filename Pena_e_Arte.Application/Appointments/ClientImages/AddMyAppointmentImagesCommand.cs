using System.Globalization;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Common;
using Pena_e_Arte.Application.Files;
using Pena_e_Arte.Application.Notifications.Queries;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Appointments.ClientImages;

/// <summary>
/// PB1: attaches reference images the client has uploaded to their own upcoming appointment, and tells the artist.
/// Returns every reference image the appointment now has.
/// </summary>
public record AddMyAppointmentImagesCommand(Guid AppointmentId, AddMyAppointmentImagesRequest Request)
    : IRequest<IReadOnlyList<AppointmentAttachmentResponse>>;

public class AddMyAppointmentImagesHandler(
    IAppDbContext db,
    ICurrentUser currentUser,
    IR2Service r2,
    IRealtimeNotifier realtime,
    TimeProvider time,
    ILogger<AddMyAppointmentImagesHandler> logger)
    : IRequestHandler<AddMyAppointmentImagesCommand, IReadOnlyList<AppointmentAttachmentResponse>>
{
    public const string NotificationSubject = "New reference image from your client";

    public async Task<IReadOnlyList<AppointmentAttachmentResponse>> Handle(
        AddMyAppointmentImagesCommand command, CancellationToken ct)
    {
        DateTime now = time.GetUtcNow().UtcDateTime;
        Appointment appointment = await MyAppointmentImageRules.LoadOpenOwnAppointmentAsync(
            db, currentUser, command.AppointmentId, now, ct);

        // Only images uploaded through this appointment's own upload URLs: anything else, including a real image
        // in another studio's or another appointment's folder, is refused.
        string prefix = MyAppointmentImageRules.KeyPrefix(appointment.StudioId, appointment.Id);
        List<string> urls = command.Request.Urls.Distinct(StringComparer.Ordinal).ToList();
        if (urls.Any(url => r2.TryParse(url)?.Key.StartsWith(prefix, StringComparison.Ordinal) != true))
            throw new BusinessRuleViolationException("One of the images was not uploaded for this appointment. Upload it again.");

        HashSet<string> alreadyAttached = appointment.Attachments.Select(x => x.ImageUrl).ToHashSet(StringComparer.Ordinal);
        List<string> added = urls.Where(url => !alreadyAttached.Contains(url)).ToList();

        int room = MyAppointmentImageRules.MaxReferenceImages - MyAppointmentImageRules.ReferenceImageCount(appointment);
        if (added.Count > room)
            throw new BusinessRuleViolationException(room <= 0
                ? $"This appointment already has {MyAppointmentImageRules.MaxReferenceImages} reference images, which is the most it can have."
                : $"This appointment can take {room} more reference {(room == 1 ? "image" : "images")}, up to {MyAppointmentImageRules.MaxReferenceImages} in all.");

        foreach (string url in added)
        {
            // Added through the set, not the navigation: the row is new whatever the tracker thinks of the collection.
            db.AppointmentAttachments.Add(new AppointmentAttachment
            {
                StudioId = appointment.StudioId,
                AppointmentId = appointment.Id,
                ImageUrl = url,
                UploadedAt = now,
                Category = AppointmentAttachmentCategory.Reference,
            });
        }

        NotificationLog? notice = added.Count > 0 ? await BuildNoticeAsync(appointment, added.Count, now, ct) : null;
        if (notice is not null) db.NotificationLogs.Add(notice);

        await db.SaveChangesAsync(ct);

        if (notice is not null) await TellStaffAsync(appointment, notice, ct);

        // Ids and a count only: no names, no URLs.
        logger.LogInformation(
            "Client added {ImageCount} reference images to appointment {AppointmentId}", added.Count, appointment.Id);

        return (await db.AppointmentAttachments
            .AsNoTracking()
            .Where(x => x.AppointmentId == appointment.Id && x.Category == AppointmentAttachmentCategory.Reference)
            .OrderBy(x => x.UploadedAt)
            .ToListAsync(ct))
            .Select(x => new AppointmentAttachmentResponse(r2.GetReadUrl(x.ImageUrl), x.Category.ToString()))
            .ToList();
    }

    // In-app only (the bell and the notification log), addressed to the appointment's artist; the studio when no
    // artist is assigned yet. The text names the appointment by its time, not the client.
    private async Task<NotificationLog> BuildNoticeAsync(Appointment appointment, int count, DateTime now, CancellationToken ct)
    {
        string? timezone = await db.Studios
            .Where(s => s.Id == appointment.StudioId)
            .Select(s => s.Timezone)
            .FirstOrDefaultAsync(ct);
        DateTime local = TimezoneUtils.ToStudioLocalForRules(appointment.Date, timezone);
        string when = local.ToString("ddd, dd MMM yyyy 'at' HH:mm", CultureInfo.InvariantCulture);

        return new NotificationLog
        {
            StudioId = appointment.StudioId,
            RecipientId = appointment.ArtistId ?? appointment.StudioId,
            RecipientType = appointment.ArtistId is null ? NotificationRecipientType.Studio : NotificationRecipientType.Artist,
            Channel = NotificationChannel.InApp,
            Subject = NotificationSubject,
            Body = count == 1
                ? $"Your client added a reference image to the appointment on {when}. Open the appointment to see it."
                : $"Your client added {count} reference images to the appointment on {when}. Open the appointment to see them.",
            SentAt = now,
            IsSuccess = true,
            AppointmentId = appointment.Id,
        };
    }

    // The bell's live event, as every other notice sends it: to the studio's group on the notification hub, where
    // each browser asks the server whether the row is in its own list (an artist sees only rows addressed to them),
    // so the payload carries no name. Not NotifyUserAsync: that is the chat hub, which the bell does not listen to.
    // The images are saved by now; a failed push must not turn that into an error. The notice is in the log either way.
    private async Task TellStaffAsync(Appointment appointment, NotificationLog notice, CancellationToken ct)
    {
        try
        {
            await realtime.NotifyStudioAsync(
                appointment.StudioId, "NotificationReceived", GetNotificationsHandler.Map(notice), ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Live notice for new reference images on appointment {AppointmentId} was not delivered", appointment.Id);
        }
    }
}

public class AddMyAppointmentImagesValidator : AbstractValidator<AddMyAppointmentImagesCommand>
{
    public AddMyAppointmentImagesValidator(IR2Service r2)
    {
        RuleFor(x => x.AppointmentId).NotEmpty();
        RuleFor(x => x.Request.Urls)
            .NotEmpty().WithMessage("Choose at least one image.")
            .Must(urls => urls is null || urls.Count <= MyAppointmentImageRules.MaxReferenceImages)
            .WithMessage($"You can attach up to {MyAppointmentImageRules.MaxReferenceImages} reference images.");
        RuleForEach(x => x.Request.Urls)
            .NotEmpty().MaximumLength(2048).Must(r2.IsStorageReference)
            .WithMessage("Image Url must reference a valid storage URL.");
    }
}
