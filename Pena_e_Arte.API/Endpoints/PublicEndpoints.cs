using System.Globalization;
using System.Security.Claims;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Appointments.Queries;
using Pena_e_Arte.Application.Common;
using Pena_e_Arte.Application.ConductReports.Commands;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Application.Public;
using Pena_e_Arte.Application.Public.Commands;
using Pena_e_Arte.Application.Public.Queries;
using Pena_e_Arte.Application.Reviews.Commands;
using Pena_e_Arte.Application.Traffic.Commands;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Contracts.Responses.Public;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using StackExchange.Redis;

namespace Pena_e_Arte.API.Endpoints;

public static class PublicEndpoints
{
    private const string SiteBaseUrl = "https://tattooos.co";

    public static void MapPublicEndpoints(this IEndpointRouteBuilder app)
    {
        // Root-level, not under /api/v1 — search engines expect /sitemap.xml at the site root.
        app.MapGet("/sitemap.xml", GetSitemap).AllowAnonymous().RequireRateLimiting("public-read");

        RouteGroupBuilder group = app.MapGroup("/api/v1/public");

        group.MapGet("/countries/{countryCode}/default-currency", GetCountryDefaultCurrency)
             .AllowAnonymous().RequireRateLimiting("public-read");
        group.MapGet("/geo/visitor", GetVisitorGeo).AllowAnonymous().RequireRateLimiting("public-read");
        group.MapGet("/exchange-rates/eur-all", GetLatestEurAllRate).AllowAnonymous().RequireRateLimiting("public-read");
        group.MapGet("/studios/{slug}", GetPublicStudio).AllowAnonymous().RequireRateLimiting("public-read");
        group.MapGet("/artists/{slug}", GetPublicArtist).AllowAnonymous().RequireRateLimiting("public-read");
        // Crawler-facing HTML shell for link-preview bots and crawlers that read only the raw HTML
        // (search-visibility Phase 5) — nginx routes matching User-Agents here instead of the SPA.
        group.MapGet("/seo/studios/{slug}", GetStudioSeoShell).AllowAnonymous().RequireRateLimiting("public-read");
        group.MapGet("/seo/artists/{slug}", GetArtistSeoShell).AllowAnonymous().RequireRateLimiting("public-read");
        group.MapGet("/studios/nearby", GetNearbyStudios).AllowAnonymous().RequireRateLimiting("public-read");
        group.MapGet("/studios/{slug}/reviews", GetStudioReviews).AllowAnonymous().RequireRateLimiting("public-read");
        group.MapGet("/artists/{slug}/reviews", GetArtistReviews).AllowAnonymous().RequireRateLimiting("public-read");
        group.MapPost("/studios/{slug}/reviews", CreateStudioReview)
             .RequireAuthorization("ClientAndAbove").RequireRateLimiting("public-write");
        group.MapPost("/artists/{slug}/reviews", CreateArtistReview)
             .RequireAuthorization("ClientAndAbove").RequireRateLimiting("public-write");
        group.MapGet("/studios/{slug}/reviews/eligible-appointments", GetReviewableStudioAppointments)
             .RequireAuthorization("ClientAndAbove").RequireRateLimiting("public-read");
        group.MapGet("/artists/{slug}/reviews/eligible-appointments", GetReviewableArtistAppointments)
             .RequireAuthorization("ClientAndAbove").RequireRateLimiting("public-read");
        group.MapPost("/artists/{slug}/reports", FileArtistConductReport)
             .RequireAuthorization("ClientOnly").RequireRateLimiting("public-write");
        group.MapPost("/studios/{slug}/reports", FileStudioConductReport)
             .RequireAuthorization("ClientOnly").RequireRateLimiting("public-write");
        group.MapGet("/artists/{slug}/reports/reportable-appointments", GetReportableArtistAppointments)
             .RequireAuthorization("ClientOnly").RequireRateLimiting("public-read");
        group.MapGet("/studios/{slug}/reports/reportable-appointments", GetReportableStudioAppointments)
             .RequireAuthorization("ClientOnly").RequireRateLimiting("public-read");
        group.MapPost("/artists/{slug}/view", RecordArtistView)
             .AllowAnonymous().RequireRateLimiting("public-write");
        group.MapGet("/portfolio/feed", GetPortfolioFeed).AllowAnonymous().RequireRateLimiting("public-read");
        // REDESIGN-INK P2: the search field's artist suggestions (architecture.md "AllowAnonymous Exceptions").
        group.MapGet("/search/suggestions", GetSearchSuggestions).AllowAnonymous().RequireRateLimiting("public-read");
        group.MapGet("/studios/{slug}/design-catalog", GetDesignCatalog).AllowAnonymous().RequireRateLimiting("public-read");
        group.MapGet("/plans", GetPublicPlans).AllowAnonymous().RequireRateLimiting("public-read");
        group.MapGet("/portfolio/{imageId:guid}/reviews", GetPortfolioImageReviews).AllowAnonymous().RequireRateLimiting("public-read");
        group.MapPost("/portfolio/{imageId:guid}/reviews", CreatePortfolioImageReview)
             .RequireAuthorization("ClientAndAbove").RequireRateLimiting("public-write");
        group.MapGet("/artists/{slug}/instagram-posts", GetArtistInstagramPosts)
             .AllowAnonymous().RequireRateLimiting("public-read");
        group.MapPost("/traffic/beacon", RecordTrafficBeacon)
             .AllowAnonymous().RequireRateLimiting("public-write");

        group.MapPost("/studios/{slug}/book", CreateGuestAppointment)
             .AllowAnonymous().RequireRateLimiting("public-booking");
        group.MapGet("/studios/{slug}/booking/artists", GetPublicBookingArtists)
             .AllowAnonymous().RequireRateLimiting("public-read");
        group.MapGet("/studios/{slug}/booking/availability", CheckPublicSlotAvailability)
             .AllowAnonymous().RequireRateLimiting("public-read");
        // C03 (slice 7): the slot list, same policy and rate limit as its yes/no sibling above.
        group.MapGet("/studios/{slug}/booking/available-slots", GetPublicAvailableSlots)
             .AllowAnonymous().RequireRateLimiting("public-read");
        group.MapGet("/studios/{slug}/booking/deposit-rule", GetPublicDepositRule)
             .AllowAnonymous().RequireRateLimiting("public-read");
        group.MapGet("/studios/{slug}/booking/services", GetPublicServices)
             .AllowAnonymous().RequireRateLimiting("public-read");
        group.MapPost("/studios/{slug}/booking/presign", GetPresignedGuestUploadUrl)
             .AllowAnonymous().RequireRateLimiting("public-booking");
    }

    private static async Task<IResult> GetSitemap(
        HttpContext http,
        ISender mediator,
        CancellationToken ct)
    {
        List<SitemapUrlEntry> urls = await mediator.Send(new GetSitemapUrlsQuery(), ct);

        http.Response.Headers.CacheControl = "public, max-age=3600";
        return Results.Text(SitemapXmlWriter.Build(urls, SiteBaseUrl), "application/xml");
    }

    private static async Task<IResult> GetCountryDefaultCurrency(
        string countryCode,
        ISender mediator,
        CancellationToken ct)
    {
        CountryDefaultCurrencyResponse result = await mediator.Send(
            new GetCountryDefaultCurrencyQuery(countryCode), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> GetVisitorGeo(
        HttpContext http,
        ISender mediator,
        CancellationToken ct)
    {
        // The answer depends on who is asking, so no shared cache (CDN/proxy) may store it.
        http.Response.Headers.CacheControl = "private, no-store";
        VisitorGeoResponse result = await mediator.Send(
            new GetVisitorGeoQuery(http.Connection.RemoteIpAddress), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> GetLatestEurAllRate(
        HttpContext http,
        ISender mediator,
        CancellationToken ct)
    {
        ExchangeRateResponse? result = await mediator.Send(new GetLatestEurAllRateQuery(), ct);
        if (result is null) return Results.NotFound();

        // The same public central-bank rate for everyone, published at most once per business day.
        http.Response.Headers.CacheControl = "public, max-age=600";
        return Results.Ok(result);
    }

    private static async Task<IResult> GetPublicStudio(
        string slug,
        ISender mediator,
        CancellationToken ct)
    {
        PublicStudioResponse? result = await mediator.Send(new GetPublicStudioQuery(slug), ct);
        return result is null ? Results.NotFound() : Results.Ok(result);
    }

    private static async Task<IResult> GetPublicArtist(
        string slug,
        ISender mediator,
        ClaimsPrincipal user,
        CancellationToken ct)
    {
        Guid? currentUserId = user.Identity?.IsAuthenticated == true
            ? Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out Guid id) ? id : null
            : null;

        PublicArtistResponse? result =
            await mediator.Send(new GetPublicArtistQuery(slug, currentUserId), ct);
        return result is null ? Results.NotFound() : Results.Ok(result);
    }

    private static async Task<IResult> GetStudioSeoShell(
        string slug,
        HttpContext http,
        ISender mediator,
        CancellationToken ct)
    {
        PublicStudioResponse? result = await mediator.Send(new GetPublicStudioQuery(slug), ct);
        if (result is null) return Results.NotFound();

        http.Response.Headers.CacheControl = "public, max-age=300";
        // Taken off Discover by its owner: reachable by link, not offered to search engines (the shell's meta says the same).
        if (!result.ListedOnDiscover) http.Response.Headers["X-Robots-Tag"] = "noindex";
        return Results.Text(SeoShellHtmlWriter.BuildStudioShell(result, SiteBaseUrl), "text/html; charset=utf-8");
    }

    private static async Task<IResult> GetArtistSeoShell(
        string slug,
        HttpContext http,
        ISender mediator,
        CancellationToken ct)
    {
        PublicArtistResponse? result = await mediator.Send(new GetPublicArtistQuery(slug, null), ct);
        if (result is null) return Results.NotFound();

        http.Response.Headers.CacheControl = "public, max-age=300";
        if (!result.ListedOnDiscover) http.Response.Headers["X-Robots-Tag"] = "noindex";
        return Results.Text(SeoShellHtmlWriter.BuildArtistShell(result, SiteBaseUrl), "text/html; charset=utf-8");
    }

    /// <summary>
    /// The widest radius the nearby list takes: about half the Earth's circumference, so it reaches every studio.
    /// Discover's "Anywhere" sends it (DISCOVER-FIXES D5). Anything above is a mistake, not a search.
    /// </summary>
    private const double MaxNearbyRadiusKm = 20_000;

    private static async Task<IResult> GetNearbyStudios(
        double lat,
        double lng,
        double radiusKm,
        ISender mediator,
        CancellationToken ct)
    {
        if (lat is < -90 or > 90 || lng is < -180 or > 180 || radiusKm is <= 0 or > MaxNearbyRadiusKm)
            return Results.BadRequest("Invalid lat/lng/radiusKm.");

        List<NearbyStudioResponse> result =
            await mediator.Send(new GetNearbyStudiosQuery(lat, lng, radiusKm), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> GetStudioReviews(
        string slug,
        ISender mediator,
        CancellationToken ct)
    {
        ReviewListResponse result =
            await mediator.Send(new GetStudioReviewsQuery(slug), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> GetArtistReviews(
        string slug,
        ISender mediator,
        CancellationToken ct)
    {
        ReviewListResponse result =
            await mediator.Send(new GetArtistReviewsQuery(slug), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> CreateStudioReview(
        string slug,
        CreateReviewRequest body,
        ClaimsPrincipal user,
        ISender mediator,
        CancellationToken ct)
    {
        Guid authorId = Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!);
        string authorName = user.FindFirstValue(ClaimTypes.Name)
                         ?? user.FindFirstValue(ClaimTypes.GivenName)
                         ?? "Anonymous";

        await mediator.Send(
            new CreateStudioReviewCommand(
                slug, body.AppointmentId ?? Guid.Empty, authorId, authorName, body.Rating, body.Body),
            ct);
        return Results.NoContent();
    }

    private static async Task<IResult> CreateArtistReview(
        string slug,
        CreateReviewRequest body,
        ClaimsPrincipal user,
        ISender mediator,
        CancellationToken ct)
    {
        Guid authorId = Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!);
        string authorName = user.FindFirstValue(ClaimTypes.Name)
                         ?? user.FindFirstValue(ClaimTypes.GivenName)
                         ?? "Anonymous";

        await mediator.Send(
            new CreateArtistReviewCommand(
                slug, body.AppointmentId ?? Guid.Empty, authorId, authorName, body.Rating, body.Body),
            ct);
        return Results.NoContent();
    }

    private static async Task<IResult> GetReviewableStudioAppointments(
        string slug,
        ClaimsPrincipal user,
        ISender mediator,
        CancellationToken ct)
    {
        Guid authorId = Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!);
        List<ReviewableAppointmentResponse> result =
            await mediator.Send(new GetReviewableStudioAppointmentsQuery(slug, authorId), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> GetReviewableArtistAppointments(
        string slug,
        ClaimsPrincipal user,
        ISender mediator,
        CancellationToken ct)
    {
        Guid authorId = Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!);
        List<ReviewableAppointmentResponse> result =
            await mediator.Send(new GetReviewableArtistAppointmentsQuery(slug, authorId), ct);
        return Results.Ok(result);
    }

    private static bool TryParseReportCategory(string raw, out ReportCategory category) =>
        Enum.TryParse(raw, ignoreCase: true, out category) && Enum.IsDefined(category);

    private static async Task<IResult> FileArtistConductReport(
        string slug,
        FileArtistConductReportRequest body,
        ClaimsPrincipal user,
        ISender mediator,
        CancellationToken ct)
    {
        if (!TryParseReportCategory(body.Category, out ReportCategory category))
            return Results.BadRequest("Unrecognized category.");

        Guid reporterId = Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!);
        string reporterName = user.FindFirstValue(ClaimTypes.Name)
                           ?? user.FindFirstValue(ClaimTypes.GivenName)
                           ?? "Anonymous";

        await mediator.Send(
            new FileArtistConductReportCommand(
                slug, body.AppointmentId, reporterId, reporterName, category, body.Reason,
                body.AttachmentUrls),
            ct);
        return Results.NoContent();
    }

    private static async Task<IResult> FileStudioConductReport(
        string slug,
        FileStudioConductReportRequest body,
        ClaimsPrincipal user,
        ISender mediator,
        CancellationToken ct)
    {
        if (!TryParseReportCategory(body.Category, out ReportCategory category))
            return Results.BadRequest("Unrecognized category.");

        Guid reporterId = Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!);
        string reporterName = user.FindFirstValue(ClaimTypes.Name)
                           ?? user.FindFirstValue(ClaimTypes.GivenName)
                           ?? "Anonymous";

        await mediator.Send(
            new FileStudioConductReportCommand(
                slug, body.AppointmentId, reporterId, reporterName, category, body.Reason,
                body.AttachmentUrls),
            ct);
        return Results.NoContent();
    }

    private static async Task<IResult> GetReportableArtistAppointments(
        string slug,
        ClaimsPrincipal user,
        ISender mediator,
        CancellationToken ct)
    {
        Guid reporterId = Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!);
        List<ReportableAppointmentResponse> result =
            await mediator.Send(new GetReportableArtistAppointmentsQuery(slug, reporterId), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> GetReportableStudioAppointments(
        string slug,
        ClaimsPrincipal user,
        ISender mediator,
        CancellationToken ct)
    {
        Guid reporterId = Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!);
        List<ReportableAppointmentResponse> result =
            await mediator.Send(new GetReportableStudioAppointmentsQuery(slug, reporterId), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> RecordArtistView(
        string slug,
        IAppDbContext db,
        IConnectionMultiplexer redis,
        CancellationToken ct)
    {
        // Fire-and-forget view counter. No MediatR needed — no domain invariants.
        // Approved: public, anonymous, write-only to Redis — not business data.
        Guid? artistId = await db.Artists
            .IgnoreQueryFilters()
            .Where(a => a.Slug == slug && a.DeletedAt == null)
            .Select(a => (Guid?)a.Id)
            .FirstOrDefaultAsync(ct);

        if (artistId is null) return Results.NotFound();

        try
        {
            IDatabase redisDb = redis.GetDatabase();
            await redisDb.StringIncrementAsync($"portfolio:views:{artistId}");
        }
        catch
        {
            // Redis unavailable — view count not recorded; non-critical.
        }
        return Results.NoContent();
    }

    /// <summary>How many items a paged public list holds in all, beside a body that stays a plain array.</summary>
    private const string TotalCountHeader = "X-Total-Count";

    private static async Task<IResult> GetPortfolioFeed(
        double? lat,
        double? lng,
        HttpContext http,
        ISender mediator,
        CancellationToken ct,
        double radiusKm = 50,
        int page = 1,
        int pageSize = 24,
        string? style = null,
        string? category = null,
        string? search = null,
        string? sort = null)
    {
        if (pageSize is < 1 or > 100) pageSize = 24;
        if (!string.IsNullOrWhiteSpace(search) && search.Length > 100) search = search[..100];

        PortfolioFeedPage result = await mediator.Send(
            new GetPortfolioFeedQuery(lat, lng, radiusKm, page, pageSize, style, category, search, sort), ct);
        http.Response.Headers[TotalCountHeader] = result.Total.ToString(CultureInfo.InvariantCulture);
        return Results.Ok(result.Items);
    }

    // q is optional here so that a missing one is the validator's 422, like a too-short one, not a binding 400.
    private static async Task<IResult> GetSearchSuggestions(ISender mediator, CancellationToken ct, string? q = null)
    {
        SearchSuggestionsResponse result = await mediator.Send(new GetSearchSuggestionsQuery(q ?? string.Empty), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> GetDesignCatalog(
        string slug,
        ISender mediator,
        CancellationToken ct)
    {
        List<DesignCatalogItemResponse> result = await mediator.Send(new GetDesignCatalogQuery(slug), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> GetPublicPlans(
        ISender mediator,
        CancellationToken ct)
    {
        List<PublicPlanResponse> result = await mediator.Send(new GetPublicPlansQuery(), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> GetPortfolioImageReviews(
        Guid imageId,
        ISender mediator,
        CancellationToken ct)
    {
        ReviewListResponse result =
            await mediator.Send(new GetPortfolioImageReviewsQuery(imageId), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> CreatePortfolioImageReview(
        Guid imageId,
        CreateReviewRequest body,
        ClaimsPrincipal user,
        ISender mediator,
        CancellationToken ct)
    {
        Guid authorId = Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!);
        string authorName = user.FindFirstValue(ClaimTypes.Name)
                         ?? user.FindFirstValue(ClaimTypes.GivenName)
                         ?? "Anonymous";

        await mediator.Send(
            new CreatePortfolioImageReviewCommand(imageId, authorId, authorName, body.Rating, body.Body),
            ct);
        return Results.NoContent();
    }

    private static async Task<IResult> GetArtistInstagramPosts(
        string slug,
        ISender mediator,
        CancellationToken ct)
    {
        List<InstagramPostResponse> result =
            await mediator.Send(new GetPublicArtistInstagramPostsQuery(slug), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> RecordTrafficBeacon(
        RecordTrafficBeaconRequest request,
        IValidator<RecordTrafficBeaconRequest> validator,
        ClaimsPrincipal user,
        HttpContext http,
        IConnectionMultiplexer redis,
        IGeoIpService geoIp,
        IUserAgentParser uaParser,
        ISender mediator,
        IConfiguration config,
        CancellationToken ct)
    {
        FluentValidation.Results.ValidationResult validation = await validator.ValidateAsync(request, ct);
        if (!validation.IsValid) throw new ValidationException(validation.Errors);

        Guid? userId = user.Identity?.IsAuthenticated == true
            ? Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out Guid uid) ? uid : null
            : null;
        string? role = user.Identity?.IsAuthenticated == true ? user.FindFirstValue(ClaimTypes.Role) : null;
        Guid? studioId = Guid.TryParse(user.FindFirstValue("tenant_id"), out Guid sid) ? sid : null;

        // Visitor id comes from the client-generated anonymous identifier, sent as a header
        // (not the request body — keeps the DTO free of anything resembling a tracking id
        // a reviewer might mistake for a required business field).
        if (!Guid.TryParse(http.Request.Headers["X-Visitor-Id"], out Guid visitorId))
            return Results.BadRequest();

        System.Net.IPAddress? ip = http.Connection.RemoteIpAddress;

        // GeoIP lookup and UA parsing only run on navigation events. A visitor's device/browser/
        // OS/location cannot change between beacons within the same presence window, so the 20s
        // heartbeats (IsNavigation: false) skip this work entirely and just refresh the
        // zset score / TTL — this is one of the highest-traffic endpoints in the app.
        GeoIpResult? geo = null;
        string? deviceType = null, browser = null, os = null;
        string? ipHash = null;
        if (request.IsNavigation)
        {
            geo = ip is not null ? geoIp.Lookup(ip) : null;
            (deviceType, browser, os) = uaParser.Parse(http.Request.Headers.UserAgent);
            ipHash = ip is not null ? HashIp(ip, config["GeoIp:IpHashPepper"]) : null;
        }

        try
        {
            IDatabase db = redis.GetDatabase();
            long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            string detailKey = $"traffic:presence:detail:{visitorId}";

            // Pipelined into one round-trip via IBatch (matches TrafficPresenceService's own
            // batching pattern on the read side) rather than four sequential awaited calls.
            IBatch batch = db.CreateBatch();
            List<Task> batchTasks =
            [
                batch.SortedSetAddAsync("traffic:presence:zset", visitorId.ToString(), nowMs),
                batch.KeyExpireAsync(detailKey, TimeSpan.FromSeconds(60)),
            ];

            if (request.IsNavigation)
            {
                batchTasks.Add(batch.HashSetAsync(detailKey,
                [
                    new HashEntry("userId", userId?.ToString() ?? ""),
                    new HashEntry("role", role ?? ""),
                    new HashEntry("studioId", studioId?.ToString() ?? ""),
                    new HashEntry("path", request.Path),
                    new HashEntry("countryCode", geo?.CountryCode ?? ""),
                    new HashEntry("city", geo?.City ?? ""),
                    // Only lat/long are added here for the live map — postal/timezone/ASN etc.
                    // are deliberately not carried into the hot-path Redis payload, matching this
                    // hash's existing minimalism (it doesn't even carry country/region today).
                    new HashEntry("latitude", geo?.Latitude?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? ""),
                    new HashEntry("longitude", geo?.Longitude?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? ""),
                    new HashEntry("deviceType", deviceType ?? ""),
                    new HashEntry("browser", browser ?? ""),
                ]));
                // HSETNX semantics (When.NotExists): set once on the visitor's first beacon,
                // left untouched by every heartbeat/navigation after that, so "connected since"
                // reflects when they arrived, not when they were last seen.
                batchTasks.Add(batch.HashSetAsync(detailKey, "connectedAt", nowMs, When.NotExists));
            }

            batch.Execute();
            await Task.WhenAll(batchTasks);
        }
        catch
        {
            // Redis unavailable — live presence not recorded; non-critical, matches
            // RecordArtistView's existing degrade-gracefully precedent.
        }

        if (request.IsNavigation)
        {
            try
            {
                await mediator.Send(new RecordTrafficEventCommand(
                    visitorId, userId, role, studioId, request.Path,
                    geo, ipHash, deviceType, browser, os), ct);
            }
            catch
            {
                // Historical persist failed — never break the visitor's page load for this.
            }
        }

        return Results.NoContent();
    }

    private static string HashIp(System.Net.IPAddress ip, string? pepper)
    {
        byte[] bytes = System.Text.Encoding.UTF8.GetBytes(ip.ToString() + (pepper ?? ""));
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
    }

    private static async Task<IResult> CreateGuestAppointment(
        string slug,
        CreateGuestAppointmentRequest request,
        ISender mediator,
        CancellationToken ct)
    {
        // 200, not 201 — the ack is deliberately identical whether a real appointment was
        // created or the email collided with an existing account (enumeration-resistance,
        // 2026-09-01); a Location header pointing at a real-or-not resource would itself leak
        // which case occurred.
        GuestBookingAckResponse result = await mediator.Send(new CreateGuestAppointmentCommand(slug, request), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> GetPublicBookingArtists(
        string slug,
        ISender mediator,
        CancellationToken ct)
    {
        IReadOnlyList<PublicBookingArtistResponse> result =
            await mediator.Send(new GetPublicBookingArtistsQuery(slug), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> CheckPublicSlotAvailability(
        string slug,
        Guid? artistId,
        DateTime date,
        int durationMinutes,
        ISender mediator,
        CancellationToken ct)
    {
        SlotAvailabilityResult result = await mediator.Send(
            new CheckPublicSlotAvailabilityQuery(slug, artistId, date, durationMinutes), ct);
        return Results.Ok(new SlotAvailabilityResponse(result.Available, result.Reason));
    }

    private static async Task<IResult> GetPublicAvailableSlots(
        string slug,
        Guid? artistId,
        DateOnly from,
        DateOnly to,
        int durationMinutes,
        bool? cardDepositExpected,
        ISender mediator,
        CancellationToken ct)
    {
        AvailableSlotsResult result = await mediator.Send(
            new GetPublicAvailableSlotsQuery(slug, artistId, from, to, durationMinutes, cardDepositExpected ?? false), ct);
        return Results.Ok(result.ToResponse());
    }

    private static async Task<IResult> GetPublicDepositRule(
        string slug,
        ISender mediator,
        CancellationToken ct)
    {
        PublicDepositRuleResponse? result = await mediator.Send(new GetPublicDepositRuleQuery(slug), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> GetPublicServices(
        string slug,
        ISender mediator,
        CancellationToken ct)
    {
        List<PublicServiceResponse> result = await mediator.Send(new GetPublicServicesQuery(slug), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> GetPresignedGuestUploadUrl(
        string slug,
        PresignGuestUploadRequest request,
        ISender mediator,
        CancellationToken ct)
    {
        PresignUploadResponse result =
            await mediator.Send(new GetPresignedGuestUploadUrlQuery(slug, request), ct);
        return Results.Ok(result);
    }
}

