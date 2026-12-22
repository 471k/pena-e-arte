using FluentValidation;
using MediatR;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Files;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Messaging.Queries;

/// <summary>An address to upload one photo to, for a message in this conversation. The server builds the whole key, as for
/// a client's booking images: the general presign route keeps a folder that the caller chooses.</summary>
public record GetMessagePhotoUploadUrlQuery(Guid ConversationId, PresignMessagePhotoRequest Request)
    : IRequest<PresignUploadResponse>;

public class GetMessagePhotoUploadUrlHandler(
    IAppDbContext db,
    ICurrentUser user,
    IMessagingSettings settings,
    IR2Service r2,
    IPlanLimitService planLimits,
    IJobScheduler jobs,
    ILogger<GetMessagePhotoUploadUrlHandler> logger)
    : IRequestHandler<GetMessagePhotoUploadUrlQuery, PresignUploadResponse>
{
    public async Task<PresignUploadResponse> Handle(GetMessagePhotoUploadUrlQuery query, CancellationToken ct)
    {
        Conversation conversation = await ConversationAccessGuard.LoadParticipantConversationAsync(
            db, query.ConversationId, user.UserId, ct);
        MessagePhotoRules.EnsureAvailable(settings);

        // A client is never refused for the studio's storage limit: the owner is told. The team is, as for every file.
        if (user.Role == "client")
            await ClientUploadStorageCap.CheckAsync(planLimits, jobs, logger, conversation.StudioId, ct);
        else
            await planLimits.EnsureWithinLimitAsync(QuotaType.StorageBytes, ct);

        (string uploadUrl, string publicUrl) = await r2.GeneratePresignedUploadUrlAsync(
            MessagePhotoRules.NewKey(conversation, query.Request.ContentType), query.Request.ContentType, query.Request.SizeBytes, ct);
        return new PresignUploadResponse(uploadUrl, publicUrl);
    }
}

public class GetMessagePhotoUploadUrlValidator : AbstractValidator<GetMessagePhotoUploadUrlQuery>
{
    public GetMessagePhotoUploadUrlValidator()
    {
        RuleFor(x => x.ConversationId).NotEmpty();
        RuleFor(x => x.Request.ContentType)
            .Must(type => type is not null && MessagePhotoRules.ExtensionsByContentType.ContainsKey(type))
            .WithMessage("ContentType must be one of: image/jpeg, image/png, image/webp.");
        RuleFor(x => x.Request.SizeBytes).MustBeAnAllowedFileSize();
    }
}
