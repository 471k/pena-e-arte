using FluentValidation;
using MediatR;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Files;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Appointments.ClientImages;

/// <summary>
/// PB1: an upload URL for one reference image on the caller's own upcoming appointment.
/// <para>Not the general <c>files/presign</c> route: that one keeps a folder the caller chooses (the 22 Nov
/// finding). Here the whole key is built by the server from the appointment, so the only thing a client decides is
/// the image itself.</para>
/// </summary>
public record GetMyAppointmentImageUploadUrlQuery(Guid AppointmentId, PresignMyAppointmentImageRequest Request)
    : IRequest<PresignUploadResponse>;

public class GetMyAppointmentImageUploadUrlHandler(
    IAppDbContext db,
    ICurrentUser currentUser,
    IR2Service r2,
    IPlanLimitService planLimits,
    TimeProvider time,
    IJobScheduler jobs,
    ILogger<GetMyAppointmentImageUploadUrlHandler> logger)
    : IRequestHandler<GetMyAppointmentImageUploadUrlQuery, PresignUploadResponse>
{
    public async Task<PresignUploadResponse> Handle(GetMyAppointmentImageUploadUrlQuery query, CancellationToken ct)
    {
        Appointment appointment = await MyAppointmentImageRules.LoadOpenOwnAppointmentAsync(
            db, currentUser, query.AppointmentId, time.GetUtcNow().UtcDateTime, ct);

        if (MyAppointmentImageRules.ReferenceImageCount(appointment) >= MyAppointmentImageRules.MaxReferenceImages)
            throw new BusinessRuleViolationException(
                $"This appointment already has {MyAppointmentImageRules.MaxReferenceImages} reference images, which is the most it can have.");

        // The studio's storage allowance, checked against the appointment's studio (not an ambient tenant). E9 gap 1:
        // a client is never refused for it; over it the URL is still issued and the owner is told.
        await ClientUploadStorageCap.CheckAsync(planLimits, jobs, logger, appointment.StudioId, ct);

        string extension = MyAppointmentImageRules.ExtensionsByContentType[query.Request.ContentType];
        string objectKey =
            $"{MyAppointmentImageRules.KeyPrefix(appointment.StudioId, appointment.Id)}{Guid.NewGuid():N}.{extension}";

        (string uploadUrl, string publicUrl) =
            await r2.GeneratePresignedUploadUrlAsync(
                objectKey, query.Request.ContentType, query.Request.SizeBytes, ct);
        return new PresignUploadResponse(uploadUrl, publicUrl);
    }
}

public class GetMyAppointmentImageUploadUrlValidator : AbstractValidator<GetMyAppointmentImageUploadUrlQuery>
{
    public GetMyAppointmentImageUploadUrlValidator()
    {
        RuleFor(x => x.AppointmentId).NotEmpty();
        RuleFor(x => x.Request.ContentType)
            .NotEmpty()
            .Must(type => type is not null && MyAppointmentImageRules.ExtensionsByContentType.ContainsKey(type))
            .WithMessage("ContentType must be one of: image/jpeg, image/png, image/webp.");
        RuleFor(x => x.Request.SizeBytes).MustBeAnAllowedFileSize();
    }
}
