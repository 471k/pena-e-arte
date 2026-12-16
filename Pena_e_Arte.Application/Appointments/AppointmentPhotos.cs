using Pena_e_Arte.Application.Files;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Appointments;

/// <summary>
/// RUN10: the photos of an appointment as links a browser can open for 15 minutes. CreateAppointmentHandler.Map
/// leaves them out, so a response that shows photos has to ask for them here.
/// </summary>
internal static class AppointmentPhotos
{
    /// <param name="attachments">The appointment's own rows; the caller has loaded them.</param>
    public static AppointmentResponse WithPhotos(
        this AppointmentResponse response, IEnumerable<AppointmentAttachment> attachments, IR2Service r2)
    {
        List<AppointmentAttachmentResponse> photos = attachments
            .OrderBy(x => x.UploadedAt)
            .Select(x => new AppointmentAttachmentResponse(r2.GetReadUrl(x.ImageUrl), x.Category.ToString()))
            .ToList();

        return response with
        {
            Attachments = photos,
            // Deprecated flat mirror of the Reference photos (see AppointmentResponse).
            ImageUrls = photos
                .Where(p => p.Category == nameof(AppointmentAttachmentCategory.Reference))
                .Select(p => p.Url)
                .ToList(),
        };
    }
}
