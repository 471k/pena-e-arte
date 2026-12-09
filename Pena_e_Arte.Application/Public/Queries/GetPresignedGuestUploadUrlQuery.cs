using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Common;
using Pena_e_Arte.Application.Files;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Public.Queries;

public record GetPresignedGuestUploadUrlQuery(string StudioSlug, PresignGuestUploadRequest Request)
    : IRequest<PresignUploadResponse>;

// Deliberately NOT IQuotaCheckedCommand: PlanLimitBehavior's marker-interface pipeline
// checks against ICurrentTenant.StudioId, which is never set for an anonymous caller
// (TenantMiddleware only sets it from a JWT "tenant_id" claim) — by the time this handler
// resolves the real studio from the route slug, the pipeline behavior has already run (and
// would have no-opped against Guid.Empty). IPlanLimitService's explicit-studioId overload
// exists exactly for this "no ambient tenant" shape (see its doc comment: "do not force-fit
// this overload into the IQuotaCheckedCommand pipeline") — called directly below instead.
// E9 gap 1 (9 Dec 2026): a guest is never refused for the studio's storage limit; over it the URL is still issued and
// the owner is told (ClientUploadStorageCap). The 25 MB per-file limit (validator) and the guest rate limits still apply.
public class GetPresignedGuestUploadUrlHandler(
    IAppDbContext db,
    IR2Service r2,
    IPlanLimitService planLimits,
    IJobScheduler jobs,
    ILogger<GetPresignedGuestUploadUrlHandler> logger)
    : IRequestHandler<GetPresignedGuestUploadUrlQuery, PresignUploadResponse>
{
    // Image types only — no application/pdf (Decision #10). A narrower subset of the existing
    // authenticated presign endpoint's ExtensionsByContentType, deliberately not shared with it —
    // that endpoint's latitude (PDF, free-ish prefix) must never reach an anonymous caller.
    private static readonly Dictionary<string, string> ExtensionsByContentType = new()
    {
        ["image/jpeg"] = "jpg",
        ["image/png"] = "png",
        ["image/webp"] = "webp",
    };

    public async Task<PresignUploadResponse> Handle(GetPresignedGuestUploadUrlQuery query, CancellationToken ct)
    {
        // Approved: public/anonymous studio-slug resolution — shared via PublicStudioLookupExtensions.
        // Deliberately leaks no more than that handler already does (404 either way).
        Studio studio = await db.GetPublishedStudioBySlugAsync(query.StudioSlug, ct)
            ?? throw new NotFoundException(nameof(Studio), query.StudioSlug);

        await ClientUploadStorageCap.CheckAsync(planLimits, jobs, logger, studio.Id, ct);

        // Category is normalized to lowercase "area"/"reference" by the request; the R2 key uses
        // that lowercase form directly (validator enforces the closed set).
        string category = query.Request.Category;
        string extension = ExtensionsByContentType[query.Request.ContentType];

        // Entire key is server-constructed — the request carries no key/prefix material at all,
        // unlike the existing authenticated presign endpoint's "trust the folder prefix" split
        // (Decision #10). GuestPendingUploadCleanupJob sweeps this exact prefix for orphans.
        string objectKey = $"appointments/guest-pending/{studio.Id}/{category}/{Guid.NewGuid():N}.{extension}";

        (string uploadUrl, string publicUrl) =
            await r2.GeneratePresignedUploadUrlAsync(
                objectKey, query.Request.ContentType, query.Request.SizeBytes, ct);
        return new PresignUploadResponse(uploadUrl, publicUrl);
    }
}
