using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Security.Claims;
using System.Text;
using FluentAssertions;
using FluentValidation;
using MediatR;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Tokens;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Pena_e_Arte.API.Endpoints;
using Pena_e_Arte.API.Extensions;
using Pena_e_Arte.API.Middleware;
using Pena_e_Arte.Application.Appointments.ClientImages;
using Pena_e_Arte.Application.Common.Behaviors;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Infrastructure.Services;
using Pena_e_Arte.IntegrationTests.Infrastructure;

namespace Pena_e_Arte.IntegrationTests.Endpoints;

// PB1: POST /api/v1/appointments/mine/{id}/attachments/presign and POST .../attachments through the real
// authorization pipeline ("ClientAndAbove"), validators, tenant filter and MySQL. The owning client uploads and
// attaches; anyone else (no token, another client, staff, a client of another studio) cannot, and the answer for
// them is 404, never 403.
[Collection("Database")]
public class ClientAppointmentImagesEndpointTests(DatabaseFixture fixture)
{
    private const string SigningKeyValue = "client-appointment-images-test-key-32b!!!";
    private const string Cdn = "https://cdn.test/";

    private readonly IRealtimeNotifier _realtime = Substitute.For<IRealtimeNotifier>();

    [Fact]
    public async Task NoToken_Returns401_OnBothRoutes()
    {
        Seeded s = await SeedAsync();
        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();

        (await client.PostAsJsonAsync(PresignUrl(s.AppointmentId), new PresignMyAppointmentImageRequest("image/jpeg", 1024)))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await client.PostAsJsonAsync(AttachUrl(s.AppointmentId), new AddMyAppointmentImagesRequest(["https://cdn.test/x.jpg"])))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task OwningClient_UploadsAndAttaches_TheArtistIsTold_AndReadinessFlips()
    {
        Seeded s = await SeedAsync();
        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();
        string token = BuildToken(s.TenantId, "client", s.ClientUserId);

        HttpResponseMessage presign = await Post(client, token, PresignUrl(s.AppointmentId), new PresignMyAppointmentImageRequest("image/png", 1024));
        presign.StatusCode.Should().Be(HttpStatusCode.OK);
        PresignUploadResponse url = (await presign.Content.ReadFromJsonAsync<PresignUploadResponse>())!;
        url.PublicUrl.Should().StartWith($"{Cdn}{MyAppointmentImageRules.KeyPrefix(s.TenantId, s.AppointmentId)}").And.EndWith(".png");

        HttpResponseMessage attach = await Post(client, token, AttachUrl(s.AppointmentId), new AddMyAppointmentImagesRequest([url.PublicUrl]));
        attach.StatusCode.Should().Be(HttpStatusCode.OK);
        (await attach.Content.ReadFromJsonAsync<List<AppointmentAttachmentResponse>>())
            .Should().Equal(new AppointmentAttachmentResponse(url.PublicUrl, "Reference"));

        await using AppDbContext db = fixture.CreateDbContext(s.TenantId);
        AppointmentAttachment row = await db.AppointmentAttachments.SingleAsync(x => x.AppointmentId == s.AppointmentId);
        row.Category.Should().Be(AppointmentAttachmentCategory.Reference);
        row.ImageUrl.Should().Be(url.PublicUrl);
        NotificationLog notice = await db.NotificationLogs.SingleAsync(n => n.AppointmentId == s.AppointmentId);
        notice.RecipientType.Should().Be(NotificationRecipientType.Artist);
        notice.RecipientId.Should().Be(s.ArtistId);
        notice.Channel.Should().Be(NotificationChannel.InApp);
        notice.Subject.Should().Be(AddMyAppointmentImagesHandler.NotificationSubject);
        notice.Body.Should().NotContain(ClientFirstName).And.NotContain(ClientLastName);
        await _realtime.Received(1).NotifyStudioAsync(
            s.TenantId, "NotificationReceived", Arg.Any<object>(), Arg.Any<CancellationToken>());

        HttpRequestMessage get = new(HttpMethod.Get, $"/api/v1/appointments/mine/{s.AppointmentId}");
        get.Headers.Add("Authorization", $"Bearer {token}");
        ClientAppointmentDetailResponse page = (await (await client.SendAsync(get)).Content.ReadFromJsonAsync<ClientAppointmentDetailResponse>())!;
        page.Readiness.Single(r => r.Key == "ReferenceImage").Satisfied.Should().BeTrue();
        page.Appointment.Attachments.Should().ContainSingle(a => a.Url == url.PublicUrl);
    }

    [Fact]
    public async Task BeforeAnyImage_ThePageOffersTheImageAsAnAction()
    {
        Seeded s = await SeedAsync();
        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();

        HttpRequestMessage get = new(HttpMethod.Get, $"/api/v1/appointments/mine/{s.AppointmentId}");
        get.Headers.Add("Authorization", $"Bearer {BuildToken(s.TenantId, "client", s.ClientUserId)}");
        ClientAppointmentDetailResponse page = (await (await client.SendAsync(get)).Content.ReadFromJsonAsync<ClientAppointmentDetailResponse>())!;

        AppointmentReadinessItemResponse item = page.Readiness.Single(r => r.Key == "ReferenceImage");
        item.Available.Should().BeTrue();
        item.Destination.Should().Be($"/my-appointments/{s.AppointmentId}#reference-images");
    }

    [Theory]
    [InlineData("another client of the studio")]
    [InlineData("the studio's artist")]
    [InlineData("the studio's owner")]
    [InlineData("a client of another studio")]
    public async Task AnyoneElse_Gets404_OnBothRoutes_AndNothingIsWritten(string who)
    {
        Seeded s = await SeedAsync();
        Seeded other = await SeedAsync();
        string token = who switch
        {
            "another client of the studio" => BuildToken(s.TenantId, "client", s.SecondClientUserId),
            "the studio's artist" => BuildToken(s.TenantId, "artist", s.ArtistUserId),
            "the studio's owner" => BuildToken(s.TenantId, "owner", Guid.NewGuid()),
            _ => BuildToken(other.TenantId, "client", other.ClientUserId),
        };
        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();
        string ownFolderUrl = $"{Cdn}{MyAppointmentImageRules.KeyPrefix(s.TenantId, s.AppointmentId)}a.jpg";

        (await Post(client, token, PresignUrl(s.AppointmentId), new PresignMyAppointmentImageRequest("image/jpeg", 1024)))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await Post(client, token, AttachUrl(s.AppointmentId), new AddMyAppointmentImagesRequest([ownFolderUrl])))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);

        await using AppDbContext db = fixture.CreateDbContext(s.TenantId);
        (await db.AppointmentAttachments.CountAsync(x => x.AppointmentId == s.AppointmentId)).Should().Be(0);
        (await db.NotificationLogs.CountAsync(n => n.AppointmentId == s.AppointmentId)).Should().Be(0);
    }

    [Theory]
    [InlineData(AppointmentStatus.Cancelled, 7)]
    [InlineData(AppointmentStatus.Completed, 7)]
    [InlineData(AppointmentStatus.Confirmed, -1)]
    public async Task TheOwnersCancelledCompletedOrPastAppointment_Is404(AppointmentStatus status, int daysAhead)
    {
        Seeded s = await SeedAsync(status, daysAhead);
        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();
        string token = BuildToken(s.TenantId, "client", s.ClientUserId);

        (await Post(client, token, PresignUrl(s.AppointmentId), new PresignMyAppointmentImageRequest("image/jpeg", 1024)))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await Post(client, token, AttachUrl(s.AppointmentId),
                new AddMyAppointmentImagesRequest([$"{Cdn}{MyAppointmentImageRules.KeyPrefix(s.TenantId, s.AppointmentId)}a.jpg"])))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task AnImageOverTheSizeLimit_Is422_WithTheMessage_AndOneOfExactlyTheLimitGetsItsUrl()
    {
        Seeded s = await SeedAsync();
        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();
        string token = BuildToken(s.TenantId, "client", s.ClientUserId);
        const long limit = Pena_e_Arte.Application.Files.UploadLimits.MaxFileBytes;

        HttpResponseMessage tooLarge = await Post(
            client, token, PresignUrl(s.AppointmentId), new PresignMyAppointmentImageRequest("image/jpeg", limit + 1));
        tooLarge.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await tooLarge.Content.ReadAsStringAsync()).Should().Contain("This file is too large. Files can be up to 25 MB.");

        // A browser tab still running the app from before sizes were sent states none. Validation lets it
        // through; the storage service refuses it only where sizes are signed into the URL (R2ServiceTests).
        HttpResponseMessage noSize = await Post(
            client, token, PresignUrl(s.AppointmentId), new { contentType = "image/jpeg" });
        noSize.StatusCode.Should().Be(HttpStatusCode.OK);

        HttpResponseMessage zero = await Post(
            client, token, PresignUrl(s.AppointmentId), new PresignMyAppointmentImageRequest("image/jpeg", 0));
        zero.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        (await Post(client, token, PresignUrl(s.AppointmentId), new PresignMyAppointmentImageRequest("image/jpeg", limit)))
            .StatusCode.Should().Be(HttpStatusCode.OK);
    }

    // E9 gap 1 (9 Dec 2026): over the studio's storage limit the client still gets the upload URL (and the owner notice
    // is enqueued), while the 25 MB per-file limit still refuses.
    [Fact]
    public async Task OverTheStorageLimit_TheClientStillGetsTheUrl_ButTheSizeLimitStillRefuses()
    {
        Seeded s = await SeedAsync();
        IPlanLimitService full = Substitute.For<IPlanLimitService>();
        full.EnsureWithinLimitAsync(Arg.Any<Guid>(), QuotaType.StorageBytes, Arg.Any<CancellationToken>())
            .ThrowsAsync(new PlanLimitExceededException("This studio's plan allows up to 1 GB of storage. Upgrade the plan to continue."));
        using IHost host = await BuildHost(full);
        using HttpClient client = host.GetTestServer().CreateClient();
        string token = BuildToken(s.TenantId, "client", s.ClientUserId);
        const long limit = Pena_e_Arte.Application.Files.UploadLimits.MaxFileBytes;

        (await Post(client, token, PresignUrl(s.AppointmentId), new PresignMyAppointmentImageRequest("image/jpeg", 1024)))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        host.Services.GetRequiredService<IJobScheduler>().Received(1).EnqueueStorageCapNotice(s.TenantId);

        HttpResponseMessage tooLarge = await Post(
            client, token, PresignUrl(s.AppointmentId), new PresignMyAppointmentImageRequest("image/jpeg", limit + 1));
        tooLarge.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await tooLarge.Content.ReadAsStringAsync()).Should().Contain("This file is too large. Files can be up to 25 MB.");
    }

    [Fact]
    public async Task BadInput_Is422_APdf_AnEmptyList_AnImageFromAnotherFolder()
    {
        Seeded s = await SeedAsync();
        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();
        string token = BuildToken(s.TenantId, "client", s.ClientUserId);

        (await Post(client, token, PresignUrl(s.AppointmentId), new PresignMyAppointmentImageRequest("application/pdf", 1024)))
            .StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await Post(client, token, AttachUrl(s.AppointmentId), new AddMyAppointmentImagesRequest([])))
            .StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await Post(client, token, AttachUrl(s.AppointmentId), new AddMyAppointmentImagesRequest(["https://elsewhere.test/a.jpg"])))
            .StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await Post(client, token, AttachUrl(s.AppointmentId),
                new AddMyAppointmentImagesRequest([$"{Cdn}{s.TenantId}/appointments/pending/x/reference/a.jpg"])))
            .StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        await using AppDbContext db = fixture.CreateDbContext(s.TenantId);
        (await db.AppointmentAttachments.CountAsync(x => x.AppointmentId == s.AppointmentId)).Should().Be(0);
    }

    private const string ClientFirstName = "Zamira";
    private const string ClientLastName = "Hoxhaj";

    private static string PresignUrl(Guid id) => $"/api/v1/appointments/mine/{id}/attachments/presign";

    private static string AttachUrl(Guid id) => $"/api/v1/appointments/mine/{id}/attachments";

    private static async Task<HttpResponseMessage> Post<T>(HttpClient client, string token, string url, T body)
    {
        HttpRequestMessage request = new(HttpMethod.Post, url) { Content = JsonContent.Create(body) };
        request.Headers.Add("Authorization", $"Bearer {token}");
        return await client.SendAsync(request);
    }

    private sealed record Seeded(
        Guid TenantId, Guid AppointmentId, Guid ClientUserId, Guid SecondClientUserId, Guid ArtistId, Guid ArtistUserId);

    private async Task<Seeded> SeedAsync(AppointmentStatus status = AppointmentStatus.Confirmed, int daysAhead = 7)
    {
        Guid tenantId = Guid.NewGuid();
        Guid clientUserId = Guid.NewGuid();
        Guid secondClientUserId = Guid.NewGuid();
        Guid artistUserId = Guid.NewGuid();
        await using AppDbContext ctx = fixture.CreateDbContext(tenantId);
        ctx.Studios.Add(new Studio { Id = tenantId, Name = "Mine", Slug = tenantId.ToString("N")[..8], CountryCode = "AL", Currency = "EUR" });
        Artist artist = new() { StudioId = tenantId, UserId = artistUserId, FirstName = "A", LastName = "B", Email = $"{Guid.NewGuid():N}@a.test" };
        Client client = new() { StudioId = tenantId, UserId = clientUserId, FirstName = ClientFirstName, LastName = ClientLastName, Email = $"{Guid.NewGuid():N}@c.test" };
        Client second = new() { StudioId = tenantId, UserId = secondClientUserId, FirstName = "E", LastName = "F", Email = $"{Guid.NewGuid():N}@c.test" };
        Service service = new() { StudioId = tenantId, Name = "Session", DurationMinutes = 60, IsActive = true, RequiresReferenceImage = true };
        ctx.Artists.Add(artist);
        ctx.Clients.AddRange(client, second);
        ctx.Services.Add(service);
        await ctx.SaveChangesAsync();
        DateTime start = DateTime.UtcNow.AddDays(daysAhead);
        Appointment appointment = new()
        {
            StudioId = tenantId,
            ArtistId = artist.Id,
            ClientId = client.Id,
            ServiceId = service.Id,
            Date = start,
            EndDate = start.AddHours(1),
            DurationMinutes = 60,
            Status = status,
            DepositStatus = DepositStatus.Paid,
            DepositAmount = 0m,
        };
        ctx.Appointments.Add(appointment);
        await ctx.SaveChangesAsync();
        return new Seeded(tenantId, appointment.Id, clientUserId, secondClientUserId, artist.Id, artistUserId);
    }

    private async Task<IHost> BuildHost(IPlanLimitService? planLimitsOverride = null)
    {
        ISubscriptionAccessService subscriptions = Substitute.For<ISubscriptionAccessService>();
        subscriptions.IsStudioActiveAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(true);
        subscriptions.GetSnapshotAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(new SubscriptionSnapshot(SubscriptionStatus.Active, null, DateTime.MinValue));
        IPlanLimitService planLimits = planLimitsOverride ?? Substitute.For<IPlanLimitService>();
        ISlotLocker slotLocker = Substitute.For<ISlotLocker>();
        slotLocker.TryAcquireLockAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(true);
        IRealtimeNotifier realtime = _realtime;
        IJobScheduler jobs = Substitute.For<IJobScheduler>();
        jobs.ScheduleAppointmentReminder(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<DateTimeOffset>())
            .Returns("hangfire-job-1");
        IEmailRenderer emailRenderer = Substitute.For<IEmailRenderer>();
        INotificationService notifications = Substitute.For<INotificationService>();
        INotificationPreferenceService prefs = Substitute.For<INotificationPreferenceService>();
        prefs.IsEnabledAsync(Arg.Any<Guid>(), Arg.Any<NotificationType>(), Arg.Any<NotificationChannel>(), Arg.Any<CancellationToken>())
            .Returns(false);
        IR2Service r2 = Substitute.For<IR2Service>();
        r2.IsR2Url(Arg.Any<string>()).Returns(call => call.Arg<string>().StartsWith(Cdn, StringComparison.Ordinal));
        r2.TryGetObjectKey(Arg.Any<string>()).Returns(call =>
            call.Arg<string>().StartsWith(Cdn, StringComparison.Ordinal) ? call.Arg<string>()[Cdn.Length..] : null);
        r2.GeneratePresignedUploadUrlAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<long?>(), Arg.Any<CancellationToken>())
            .Returns(call => ($"https://upload.test/{call.ArgAt<string>(0)}", $"{Cdn}{call.ArgAt<string>(0)}"));

        IHostBuilder builder = new HostBuilder()
            .UseDefaultServiceProvider(options =>
            {
                options.ValidateOnBuild = false;
                options.ValidateScopes = false;
            })
            .ConfigureWebHost(webBuilder =>
            {
                webBuilder.UseTestServer();
                webBuilder.ConfigureServices(services =>
                {
                    services.AddRouting();
                    services.AddHttpContextAccessor();
                    services.AddScoped<ICurrentTenant, CurrentTenantService>();
                    services.AddScoped<ICurrentUser, CurrentUserService>();
                    services.AddSingleton(subscriptions);
                    services.AddSingleton(planLimits);
                    services.AddSingleton(slotLocker);
                    services.AddSingleton(realtime);
                    services.AddSingleton(jobs);
                    services.AddSingleton(emailRenderer);
                    services.AddSingleton(notifications);
                    services.AddSingleton(prefs);
                    services.AddSingleton(r2);
                    services.AddSingleton(Substitute.For<IIdentityService>());

                    services.AddSingleton(TimeProvider.System);

                    // The fixture builds the context (one place configures the provider); the request's tenant is
                    // the scoped CurrentTenantService TenantMiddleware fills in.
                    services.AddScoped<AppDbContext>(sp =>
                        fixture.CreateDbContext((CurrentTenantService)sp.GetRequiredService<ICurrentTenant>()));
                    services.AddScoped<IAppDbContext>(sp => sp.GetRequiredService<AppDbContext>());

                    Assembly applicationAssembly = typeof(ValidationBehavior<,>).Assembly;
                    services.AddMediatR(cfg => cfg.RegisterServicesFromAssembly(applicationAssembly));
                    services.AddValidatorsFromAssembly(applicationAssembly);
                    services.AddTransient(typeof(IPipelineBehavior<,>), typeof(ValidationBehavior<,>));
                    services.AddTransient(typeof(IPipelineBehavior<,>), typeof(PlanLimitBehavior<,>));
                    services.AddTransient(typeof(IPipelineBehavior<,>), typeof(AuditLogBehavior<,>));

                    services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
                        .AddJwtBearer(o =>
                        {
                            o.TokenValidationParameters = new TokenValidationParameters
                            {
                                ValidIssuer = "iss",
                                ValidAudience = "aud",
                                IssuerSigningKey = new SymmetricSecurityKey(
                                    Encoding.UTF8.GetBytes(SigningKeyValue)),
                                ClockSkew = TimeSpan.Zero,
                            };
                        });
                    services.AddApiAuthorization();
                });
                webBuilder.Configure(app =>
                {
                    app.UseMiddleware<ExceptionMiddleware>();
                    app.UseRouting();
                    app.UseAuthentication();
                    app.UseMiddleware<TenantMiddleware>();
                    app.UseAuthorization();
                    app.UseEndpoints(endpoints => endpoints.MapAppointmentEndpoints());
                });
            });

        return await builder.StartAsync();
    }

    private static string BuildToken(Guid tenantId, string role, Guid userId) =>
        new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
            issuer: "iss", audience: "aud",
            claims:
            [
                new Claim(ClaimTypes.NameIdentifier, userId.ToString()),
                new Claim(ClaimTypes.Role, role),
                new Claim("tenant_id", tenantId.ToString()),
            ],
            expires: DateTime.UtcNow.AddMinutes(5),
            signingCredentials: new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(SigningKeyValue)),
                SecurityAlgorithms.HmacSha256)));
}
