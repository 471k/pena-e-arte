using MediatR;
using Pena_e_Arte.Application.ExternalApi.Commands;
using Pena_e_Arte.Application.ExternalApi.Queries;
using Pena_e_Arte.Application.PayModel;
using Pena_e_Arte.Application.Studios.Commands;
using Pena_e_Arte.Application.Studios.Queries;
using Pena_e_Arte.Application.Studios.StudioJoinInvites;
using Pena_e_Arte.Application.Webhooks.Commands;
using Pena_e_Arte.Application.Webhooks.Queries;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Interfaces;
using Microsoft.AspNetCore.Mvc;

namespace Pena_e_Arte.API.Endpoints;

public static class StudioEndpoints
{
    public static void MapStudioEndpoints(this IEndpointRouteBuilder app)
    {
        RouteGroupBuilder group = app.MapGroup("/api/v1/studios");

        group.MapGet("/map", GetStudioMap).AllowAnonymous().RequireRateLimiting("public-read");
        group.MapGet("{id:guid}/qr", GetQrCode).AllowAnonymous().RequireRateLimiting("public-read");

        // All authenticated users can read their own studio (clients need it for booking context)
        group.MapGet("/me", GetMyStudio).RequireAuthorization("ClientAndAbove");
        group.MapPut("/me", UpdateMyStudio).RequireAuthorization("OwnerOnly");
        group.MapPut("/me/currency", UpdateMyStudioCurrency).RequireAuthorization("OwnerOnly").RequireRateLimiting("billing");
        // Owner: listed on Discover, the Studio Map and the sitemap, or reachable by direct link only
        group.MapPut("/me/discover-listing", UpdateMyStudioDiscoverListing).RequireAuthorization("OwnerOnly");
        // Owner: the public page's logo, cover photo and description
        group.MapGet("/me/public-page", GetMyStudioPublicPage).RequireAuthorization("OwnerOnly");
        group.MapPut("/me/public-page", UpdateMyStudioPublicPage).RequireAuthorization("OwnerOnly");
        group.MapGet("/me/audit-log", GetMyStudioAuditLog).RequireAuthorization("OwnerOnly");
        // Owner: booking settings — how far apart the slot list's start times are (C03 follow-up)
        group.MapGet("/me/booking-settings", GetMyBookingSettings).RequireAuthorization("OwnerOnly");
        group.MapPut("/me/booking-settings", UpdateMyBookingSettings).RequireAuthorization("OwnerOnly");

        // Owner: invite an independent solo artist to dissolve their solo studio and join here
        group.MapPost("/me/join-invites", InviteSoloArtistToJoin).RequireAuthorization("OwnerOnly");

        // Owner: external API key management — see docs/claude/architecture.md's
        // "External API Access" entry for what this unlocks and why it's plan-gated.
        group.MapGet("/me/api-key", GetApiKeyStatus).RequireAuthorization("OwnerOnly");
        group.MapPost("/me/api-key", GenerateApiKey).RequireAuthorization("OwnerOnly");
        group.MapDelete("/me/api-key", RevokeApiKey).RequireAuthorization("OwnerOnly");

        // Owner: outbound webhook configuration — the write-side pair to the read-only
        // external API above; see docs/claude/architecture.md's "Webhooks" entry.
        group.MapGet("/me/webhook", GetWebhookStatus).RequireAuthorization("OwnerOnly");
        group.MapPost("/me/webhook", UpsertWebhook).RequireAuthorization("OwnerOnly");
        group.MapDelete("/me/webhook", DeleteWebhook).RequireAuthorization("OwnerOnly");
        group.MapPost("/me/webhook/test", SendTestWebhookEvent).RequireAuthorization("OwnerOnly");
        group.MapGet("/me/webhook/deliveries", GetWebhookDeliveries).RequireAuthorization("OwnerOnly");

        // Owner: manage branding and slug for their studio
        group.MapPatch("{id:guid}/branding", UpdateBranding).RequireAuthorization("OwnerOnly");
        group.MapPatch("{id:guid}/slug", UpdateSlug).RequireAuthorization("OwnerOnly");

        // Owner: studio-wide closures (holidays, renovation, etc.)
        group.MapGet("{id:guid}/closures", GetClosures).RequireAuthorization("ClientAndAbove");
        group.MapPost("{id:guid}/closures", AddClosure).RequireAuthorization("OwnerOnly");
        group.MapDelete("{id:guid}/closures/{closureId:guid}", DeleteClosure).RequireAuthorization("OwnerOnly");

        // Owner: weekly studio hours (hard-gates bookable slots — see ArtistAvailabilityExtensions)
        group.MapGet("{id:guid}/hours", GetHours).RequireAuthorization("ClientAndAbove");
        group.MapPut("{id:guid}/hours", UpsertHours).RequireAuthorization("OwnerOnly");

        // E05a (O02): where each setup area stands, and confirming the hours registration set.
        group.MapGet("/me/setup-readiness", GetSetupReadiness).RequireAuthorization("OwnerOnly");
        group.MapPost("/me/hours/confirm", ConfirmHours).RequireAuthorization("OwnerOnly");
        // OWNER-DASHBOARD (21 Dec 2026): the setup checklist's "Share your booking page" step is done.
        group.MapPost("/me/booking-page-shared", MarkBookingPageShared).RequireAuthorization("OwnerOnly");

        // A07a: how the studio's artists are paid by default.
        group.MapGet("/me/pay-model", GetPayModel).RequireAuthorization("OwnerOnly");
        group.MapPut("/me/pay-model", UpdatePayModel).RequireAuthorization("OwnerOnly");

        // Admin: one studio + suspension controls. There is deliberately no "every studio" read here any more:
        // the admin list is GET /api/v1/platform/studios (paged in SQL) and the dropdowns use
        // GET /api/v1/platform/studios/options (D08, 29 Nov 2026).
        group.MapGet("{id:guid}", GetStudioById).RequireAuthorization("AdminOnly");
        group.MapPatch("{id:guid}/suspend", SuspendStudio).RequireAuthorization("AdminOnly");
        group.MapPatch("{id:guid}/unsuspend", UnsuspendStudio).RequireAuthorization("AdminOnly");
    }

    private static async Task<IResult> GetStudioMap(
        ISender mediator,
        CancellationToken ct)
    {
        List<StudioMapItemResponse> result = await mediator.Send(new GetStudioMapQuery(), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> GetMyStudio(
        ISender mediator,
        CancellationToken ct)
    {
        StudioResponse result = await mediator.Send(new GetMyStudioQuery(), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> UpdateMyStudio(
        UpdateStudioRequest request,
        ISender mediator,
        CancellationToken ct)
    {
        StudioResponse result = await mediator.Send(new UpdateMyStudioCommand(request), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> UpdateMyStudioCurrency(
        UpdateStudioCurrencyRequest request,
        ICurrentTenant tenant,
        ISender mediator,
        CancellationToken ct)
    {
        StudioResponse result = await mediator.Send(
            new UpdateStudioCurrencyCommand(tenant.StudioId, request.Currency), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> UpdateMyStudioDiscoverListing(
        UpdateStudioDiscoverListingRequest request,
        ICurrentTenant tenant,
        ISender mediator,
        CancellationToken ct)
    {
        StudioResponse result = await mediator.Send(
            new UpdateStudioDiscoverListingCommand(tenant.StudioId, request.ListedOnDiscover), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> GetMyStudioPublicPage(ISender mediator, CancellationToken ct)
    {
        StudioPublicPageResponse result = await mediator.Send(new GetStudioPublicPageQuery(), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> UpdateMyStudioPublicPage(
        UpdateStudioPublicPageRequest request,
        ICurrentTenant tenant,
        ISender mediator,
        CancellationToken ct)
    {
        StudioPublicPageResponse result = await mediator.Send(
            new UpdateStudioPublicPageCommand(tenant.StudioId, request.Description, request.CoverImageUrl, request.LogoUrl), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> UpdateSlug(
        Guid id,
        UpdateStudioSlugRequest request,
        ISender mediator,
        CancellationToken ct)
    {
        await mediator.Send(new UpdateStudioSlugCommand(id, request.NewSlug), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> UpdateBranding(
        Guid id,
        UpdateStudioBrandingRequest request,
        ISender mediator,
        CancellationToken ct)
    {
        StudioResponse result = await mediator.Send(
            new UpdateStudioBrandingCommand(id, request.ShowPlatformBranding), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> GetStudioById(
        Guid id,
        ISender mediator,
        CancellationToken ct)
    {
        StudioResponse result = await mediator.Send(new GetStudioByIdQuery(id), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> SuspendStudio(
        Guid id,
        ISender mediator,
        CancellationToken ct)
    {
        SuspendStudioResponse result = await mediator.Send(new SuspendStudioCommand(id), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> UnsuspendStudio(
        Guid id,
        ISender mediator,
        CancellationToken ct)
    {
        await mediator.Send(new UnsuspendStudioCommand(id), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> GetClosures(
        Guid id,
        ISender mediator,
        CancellationToken ct)
    {
        List<StudioClosureResponse> result = await mediator.Send(new GetStudioClosuresQuery(id), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> AddClosure(
        Guid id,
        AddStudioClosureRequest body,
        ISender mediator,
        CancellationToken ct)
    {
        Guid closureId = await mediator.Send(
            new AddStudioClosureCommand(id, body.StartDate, body.EndDate, body.Reason), ct);
        return Results.Created($"/api/v1/studios/{id}/closures/{closureId}", new { id = closureId });
    }

    private static async Task<IResult> DeleteClosure(
        Guid id,
        Guid closureId,
        ISender mediator,
        CancellationToken ct)
    {
        await mediator.Send(new DeleteStudioClosureCommand(id, closureId), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> GetHours(
        Guid id,
        ISender mediator,
        CancellationToken ct)
    {
        List<StudioHoursEntryResponse> result = await mediator.Send(new GetStudioHoursQuery(id), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> GetSetupReadiness(ISender mediator, CancellationToken ct)
    {
        SetupReadinessResponse result = await mediator.Send(new GetSetupReadinessQuery(), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> ConfirmHours(ISender mediator, CancellationToken ct)
    {
        await mediator.Send(new ConfirmStudioHoursCommand(), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> MarkBookingPageShared(ISender mediator, CancellationToken ct)
    {
        await mediator.Send(new MarkBookingPageSharedCommand(), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> GetPayModel(ISender mediator, CancellationToken ct)
    {
        StudioPayModelResponse result = await mediator.Send(new GetStudioPayModelQuery(), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> UpdatePayModel(UpdateStudioPayModelRequest request, ISender mediator, CancellationToken ct)
    {
        StudioPayModelResponse result = await mediator.Send(new UpdateStudioPayModelCommand(request), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> UpsertHours(
        Guid id,
        UpsertStudioHoursRequest body,
        ISender mediator,
        CancellationToken ct)
    {
        List<StudioHoursEntryDto> entries = body.Entries
            .Select(e => new StudioHoursEntryDto(e.DayOfWeek, e.StartTime, e.EndTime, e.IsOpen))
            .ToList();
        await mediator.Send(new UpsertStudioHoursCommand(entries), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> GetQrCode(
        Guid id,
        ISender mediator,
        CancellationToken ct,
        [FromQuery] string? format = "png")
    {
        string fmt = format?.ToLowerInvariant() ?? "png";
        QrCodeResponse result = await mediator.Send(new GetStudioQrCodeQuery(id, fmt), ct);
        return Results.File(result.Data, result.ContentType, $"{result.Slug}-qr.{fmt}");
    }

    private static async Task<IResult> InviteSoloArtistToJoin(
        CreateArtistRequest request,
        ISender mediator,
        CancellationToken ct)
    {
        StudioJoinInviteResponse result = await mediator.Send(new InviteSoloArtistToJoinCommand(request), ct);
        return Results.Created($"/api/v1/studios/me/join-invites/{result.Id}", result);
    }

    private static async Task<IResult> GetMyBookingSettings(ISender mediator, CancellationToken ct)
    {
        BookingSettingsResponse result = await mediator.Send(new GetMyBookingSettingsQuery(), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> UpdateMyBookingSettings(
        UpdateBookingSettingsRequest request,
        ISender mediator,
        CancellationToken ct)
    {
        BookingSettingsResponse result = await mediator.Send(new UpdateMyBookingSettingsCommand(request), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> GetMyStudioAuditLog(
        ISender mediator,
        CancellationToken ct,
        string? action = null,
        DateTime? from = null,
        DateTime? to = null,
        int page = 1,
        int pageSize = 20)
    {
        AuditLogPageResponse result = await mediator.Send(
            new GetMyStudioAuditLogQuery(action, from, to, page, pageSize), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> GetApiKeyStatus(ISender mediator, CancellationToken ct)
    {
        StudioApiKeyStatusResponse result = await mediator.Send(new GetStudioApiKeyStatusQuery(), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> GenerateApiKey(ISender mediator, CancellationToken ct)
    {
        GenerateApiKeyResponse result = await mediator.Send(new GenerateStudioApiKeyCommand(), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> RevokeApiKey(ISender mediator, CancellationToken ct)
    {
        await mediator.Send(new RevokeStudioApiKeyCommand(), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> GetWebhookStatus(ISender mediator, CancellationToken ct)
    {
        WebhookEndpointStatusResponse result = await mediator.Send(new GetWebhookEndpointStatusQuery(), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> UpsertWebhook(
        ISender mediator, [FromBody] UpsertWebhookEndpointRequest request, CancellationToken ct)
    {
        GenerateWebhookSecretResponse result = await mediator.Send(
            new UpsertWebhookEndpointCommand(request.Url), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> DeleteWebhook(ISender mediator, CancellationToken ct)
    {
        await mediator.Send(new DeleteWebhookEndpointCommand(), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> SendTestWebhookEvent(ISender mediator, CancellationToken ct)
    {
        await mediator.Send(new SendTestWebhookEventCommand(), ct);
        return Results.Accepted();
    }

    private static async Task<IResult> GetWebhookDeliveries(
        ISender mediator, CancellationToken ct, int page = 1, int pageSize = 20)
    {
        List<WebhookDeliveryResponse> result =
            await mediator.Send(new GetWebhookDeliveriesQuery(page, pageSize), ct);
        return Results.Ok(result);
    }
}
