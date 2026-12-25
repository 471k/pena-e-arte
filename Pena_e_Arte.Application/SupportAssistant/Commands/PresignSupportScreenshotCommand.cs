using MediatR;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.SupportAssistant.Commands;

/// <summary>An address to upload one picture to, from the Help window. The server makes the whole key.</summary>
/// <param name="Guest">Null for a signed-in person.</param>
public record PresignSupportScreenshotCommand(PresignSupportScreenshotRequest Request, SupportGuest? Guest) : IRequest<SupportScreenshotUploadResponse>;

public class PresignSupportScreenshotHandler(
    IAppDbContext db, ICurrentUser user, ICurrentTenant tenant, SupportScreenshots screenshots, IR2Service r2, TimeProvider clock)
    : IRequestHandler<PresignSupportScreenshotCommand, SupportScreenshotUploadResponse>
{
    public async Task<SupportScreenshotUploadResponse> Handle(PresignSupportScreenshotCommand command, CancellationToken ct)
    {
        screenshots.RequireSwitchedOn(isGuest: command.Guest is not null);
        DateTime now = clock.GetUtcNow().UtcDateTime;
        // A visitor can attach a picture to a request without a chat before it, so this may be where their session starts.
        (SupportCaller caller, string? newToken) = await SupportSessions.KnownOrNewAsync(db, SupportCaller.Of(command.Guest, user, tenant), now, ct);

        string key = $"{SupportScreenshots.Folder}/{Guid.NewGuid():N}.{SupportScreenshots.ExtensionsByContentType[command.Request.ContentType]}";
        (string uploadUrl, string reference) = await r2.GeneratePresignedUploadUrlAsync(key, command.Request.ContentType, command.Request.SizeBytes, ct);

        SupportScreenshot screenshot = SupportScreenshot.Create(caller.UserId, caller.GuestSessionHash, reference, now);
        db.SupportScreenshots.Add(screenshot);
        await db.SaveChangesAsync(ct);
        return new SupportScreenshotUploadResponse(screenshot.Id, uploadUrl, newToken ?? command.Guest?.SessionToken);
    }
}
