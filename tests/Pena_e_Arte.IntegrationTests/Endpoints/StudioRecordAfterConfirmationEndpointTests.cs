using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using FluentAssertions;
using FluentAssertions.Execution;
using FluentValidation;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NSubstitute;
using Pena_e_Arte.API.Endpoints;
using Pena_e_Arte.API.Extensions;
using Pena_e_Arte.API.Middleware;
using Pena_e_Arte.Application.Common.Behaviors;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Infrastructure.Services;
using Pena_e_Arte.IntegrationTests.Infrastructure;
using Pena_e_Arte.Tests.Shared;
using StackExchange.Redis;

namespace Pena_e_Arte.IntegrationTests.Endpoints;

/// <summary>
/// 23 Dec 2026: a studio enters a client with a booking and forms; later someone signs up there with that email. What the
/// studio keeps joins the account when the email is confirmed. Over HTTP, with the real account service, JWT setup and
/// MySQL, for every address a signed-in client may read.
/// </summary>
[Collection("Database")]
public class StudioRecordAfterConfirmationEndpointTests(DatabaseFixture fixture)
{
    private const string Password = "Password1!";
    private const string Kept = "kept-by-the-studio";

    /// <summary>An address that answers with the client's own data. <c>Shows</c>: whether the seeded record is in it
    /// once it is theirs; the others have nothing seeded and only must not show the record before.</summary>
    private sealed record Own(string Route, bool Shows = false);

    private static readonly Own[] OwnData =
    [
        new("/api/v1/appointments/mine", Shows: true),
        new("/api/v1/appointments/mine/{id:guid}", Shows: true),
        new("/api/v1/appointments/{id:guid}/calendar.ics"),
        new("/api/v1/appointments/{id:guid}/cancellation-preview"),
        new("/api/v1/appointments/{id:guid}/reschedule-preview"),
        new("/api/v1/auth/join-invites"),
        new("/api/v1/auth/my-studios"),
        new("/api/v1/auth/my-studios/{studioId:guid}/notification-preferences"),
        new("/api/v1/auth/sessions"),
        new("/api/v1/booking-drafts/mine"),
        new("/api/v1/clients/me", Shows: true),
        new("/api/v1/clients/me/export", Shows: true),
        new("/api/v1/clients/me/profile", Shows: true),
        new("/api/v1/clients/me/referrals/rewards"),
        new("/api/v1/clients/me/tattoos", Shows: true),
        new("/api/v1/consent-forms/", Shows: true),
        new("/api/v1/consent-forms/{id:guid}", Shows: true),
        new("/api/v1/conversations/"),
        new("/api/v1/conversations/contacts"),
        new("/api/v1/conversations/unread-count"),
        new("/api/v1/conversations/{id:guid}/messages"),
        new("/api/v1/designs/", Shows: true),
        new("/api/v1/designs/{id:guid}", Shows: true),
        new("/api/v1/designs/{id:guid}/revisions", Shows: true),
        new("/api/v1/intake-forms/", Shows: true),
        new("/api/v1/intake-forms/{id:guid}", Shows: true),
        new("/api/v1/notifications/"),
        new("/api/v1/notifications/unread-count"),
        new("/api/v1/packages/purchases/mine"),
        new("/api/v1/payments/appointment/{appointmentId:guid}", Shows: true),
        new("/api/v1/payments/{id:guid}/client-token"),
        new("/api/v1/payments/{id:guid}/invoice"),
        new("/api/v1/public/artists/{slug}/reports/reportable-appointments", Shows: true),
        new("/api/v1/public/artists/{slug}/reviews/eligible-appointments"),
        new("/api/v1/public/studios/{slug}/reports/reportable-appointments", Shows: true),
        new("/api/v1/public/studios/{slug}/reviews/eligible-appointments"),
        new("/api/v1/saved-payment-methods/"),
        new("/api/v1/waitlist/mine"),
    ];

    /// <summary>What any signed-in client may read: the studio's own information, the app's, or their own clicks.</summary>
    private static readonly string[] NotAboutAStudiosRecord =
    [
        "/api/v1/appointments/available-slots",
        "/api/v1/appointments/check-slot",
        "/api/v1/artists/",
        "/api/v1/artists/{id:guid}",
        "/api/v1/artists/{id:guid}/schedule",
        // Whether this account has two-step sign-in, and since when (AUTH-SECOND-STEP): about the login, not a studio's record.
        "/api/v1/auth/two-step",
        "/api/v1/consent-forms/active-template",
        "/api/v1/conversations/settings",
        "/api/v1/deposit-rules/",
        "/api/v1/deposit-rules/defaults",
        "/api/v1/deposit-rules/{id:guid}",
        "/api/v1/feedback/mine",
        "/api/v1/feedback/{id:guid}/messages",
        "/api/v1/intake-forms/active-template",
        "/api/v1/onboarding/tour-status",
        "/api/v1/packages/",
        "/api/v1/payments/capabilities",
        "/api/v1/policy-notice/",
        "/api/v1/saved-images/",
        "/api/v1/saved-images/ids",
        "/api/v1/services/",
        "/api/v1/services/{id:guid}",
        "/api/v1/studios/me",
        "/api/v1/studios/{id:guid}/closures",
        "/api/v1/studios/{id:guid}/hours",
        "/api/v1/support/config",
        // How many of the caller's own support requests have a new answer: a number (17.1).
        "/api/v1/support/requests/new-answers",
    ];

    [Fact]
    public async Task EveryAddressAClientMayRead_IsInOneOfTheTwoLists()
    {
        using IHost host = await StartHostAsync();

        (await RoutesAClientMayReadAsync(host)).Should().BeEquivalentTo(
            OwnData.Select(o => o.Route).Concat(NotAboutAStudiosRecord),
            "a new address belongs in OwnData when it answers with something a studio may keep for the client");
    }

    [Fact]
    public async Task WhatTheStudioKeeps_ShowsOnceTheEmailIsConfirmed_NotBefore()
    {
        Seeded seeded = await SeedAsync();
        using IHost host = await StartHostAsync();
        HttpClient http = host.GetTestClient();
        HttpResponseMessage signUp = await http.PostAsJsonAsync("/api/v1/auth/register",
            new { email = seeded.Email, password = Password, role = "client", studioId = seeded.StudioId, firstName = "Ana" });
        signUp.StatusCode.Should().Be(HttpStatusCode.NoContent, await signUp.Content.ReadAsStringAsync());

        AuthResponse unconfirmed = await ReadAsync<AuthResponse>(
            await http.PostAsJsonAsync("/api/v1/auth/login", new { email = seeded.Email, password = Password }));
        using (new AssertionScope())
        {
            foreach (Own own in OwnData)
            {
                (HttpStatusCode status, string body) = await GetAsync(http, unconfirmed.AccessToken, seeded.Fill(own.Route));
                // Some say "not found", one (a payment's client token) "not yours". A refusal may repeat the id that was asked for.
                status.Should().BeOneOf(
                    [HttpStatusCode.OK, HttpStatusCode.NoContent, HttpStatusCode.NotFound, HttpStatusCode.Unauthorized], own.Route);
                body.Should().NotContain(Kept, own.Route);
                if (status != HttpStatusCode.OK) continue;
                foreach (Guid id in seeded.Ids) body.Should().NotContain(id.ToString(), own.Route);
            }
        }
        HttpResponseMessage booking = await BookAsync(http, unconfirmed.AccessToken, seeded);
        booking.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        JsonDocument.Parse(await booking.Content.ReadAsStringAsync()).RootElement.GetProperty("code").GetString()
            .Should().Be("EMAIL_NOT_CONFIRMED");

        await ConfirmAsync(host, http, seeded.Email);
        AuthResponse confirmed = await ReadAsync<AuthResponse>(
            await http.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken = unconfirmed.RefreshToken }));

        using (new AssertionScope())
        {
            foreach (Own own in OwnData)
            {
                (HttpStatusCode status, string body) = await GetAsync(http, confirmed.AccessToken, seeded.Fill(own.Route));
                if (!own.Shows) continue;
                status.Should().Be(HttpStatusCode.OK, own.Route);
                (body.Contains(Kept) || seeded.Ids.Any(id => body.Contains(id.ToString()))).Should().BeTrue(own.Route);
            }
        }
        await using AppDbContext db = fixture.CreateDbContext(seeded.StudioId);
        (await db.Clients.CountAsync(c => c.Email == seeded.Email)).Should().Be(1);
    }

    /// <summary>The link in the confirmation email. The email itself goes to a stand-in, so its token is made again here.</summary>
    private static async Task ConfirmAsync(IHost host, HttpClient http, string email)
    {
        using IServiceScope scope = host.Services.CreateScope();
        IIdentityService identity = scope.ServiceProvider.GetRequiredService<IIdentityService>();
        Guid userId = (await identity.GetUserIdByEmailAsync(email, default))!.Value;
        string token = await identity.GenerateEmailConfirmationTokenAsync(userId);
        HttpResponseMessage response = await http.GetAsync($"/api/v1/auth/verify-email?userId={userId}&token={Uri.EscapeDataString(token)}");
        response.StatusCode.Should().Be(HttpStatusCode.Redirect, await response.Content.ReadAsStringAsync()); // to the sign-in page
    }

    private static async Task<HttpResponseMessage> BookAsync(HttpClient http, string token, Seeded seeded)
    {
        HttpRequestMessage request = new(HttpMethod.Post, "/api/v1/appointments")
        {
            Content = JsonContent.Create(new CreateAppointmentRequest(
                // Any id: a signed-in client books for themselves, whatever the request says.
                seeded.ArtistId, Guid.NewGuid(), DateTime.UtcNow.Date.AddDays(21).AddHours(10), 60, null, "A small swallow",
                DesiredPlacementLocations: ["left-forearm"])),
        };
        request.Headers.Authorization = new("Bearer", token);
        return await http.SendAsync(request);
    }

    private static async Task<(HttpStatusCode Status, string Body)> GetAsync(HttpClient http, string token, string path)
    {
        HttpRequestMessage request = new(HttpMethod.Get, path);
        request.Headers.Authorization = new("Bearer", token);
        HttpResponseMessage response = await http.SendAsync(request);
        return (response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    /// <summary>Asks the app's own policies, so an address counts whichever policy lets a client in.</summary>
    private static async Task<List<string>> RoutesAClientMayReadAsync(IHost host)
    {
        IAuthorizationPolicyProvider policies = host.Services.GetRequiredService<IAuthorizationPolicyProvider>();
        IAuthorizationService authorization = host.Services.GetRequiredService<IAuthorizationService>();
        ClaimsPrincipal client = new(new ClaimsIdentity([new Claim(ClaimTypes.Role, "client")], "test"));
        List<string> routes = [];
        foreach (RouteEndpoint endpoint in host.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>())
        {
            if (endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods.Contains("GET") != true) continue;
            if (endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null) continue;
            AuthorizationPolicy? policy = await AuthorizationPolicy.CombineAsync(policies, endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>());
            if (policy is not null && (await authorization.AuthorizeAsync(client, null, policy)).Succeeded)
                routes.Add(endpoint.RoutePattern.RawText!);
        }
        return routes;
    }

    private sealed record Seeded(
        string Email, string StudioSlug, string ArtistSlug, Guid StudioId, Guid ArtistId, Guid ClientId, Guid AppointmentId, Guid ConsentFormId, Guid IntakeFormId,
        Guid DesignId, Guid PaymentId, Guid TattooId)
    {
        public Guid[] Ids => [ClientId, AppointmentId, ConsentFormId, IntakeFormId, DesignId, PaymentId, TattooId];

        /// <summary>The route with this record's own ids, as someone who knew them would ask.</summary>
        public string Fill(string route)
        {
            Guid id = route switch
            {
                _ when route.Contains("/appointments/") => AppointmentId,
                _ when route.Contains("/consent-forms/") => ConsentFormId,
                _ when route.Contains("/intake-forms/") => IntakeFormId,
                _ when route.Contains("/designs/") => DesignId,
                _ when route.Contains("/payments/") => PaymentId,
                _ => Guid.NewGuid(),
            };
            return route.Replace("{id:guid}", id.ToString())
                .Replace("{appointmentId:guid}", AppointmentId.ToString())
                .Replace("{studioId:guid}", StudioId.ToString())
                .Replace("{slug}", route.Contains("/public/artists/") ? ArtistSlug : StudioSlug);
        }
    }

    private async Task<Seeded> SeedAsync()
    {
        string email = $"walk-in-{Guid.NewGuid():N}@example.com";
        Studio studio = new()
        {
            Name = "Record Studio",
            Slug = ("r-" + Guid.NewGuid().ToString("N"))[..20],
            City = "Tirana",
            OwnerEmail = $"owner-{Guid.NewGuid():N}@example.com",
            CountryCode = "AL",
            Currency = "ALL",
            IsActive = true,
        };
        Guid at = studio.Id;
        Artist artist = new() { StudioId = at, FirstName = "Mira", LastName = "Hoxha", Email = $"{Guid.NewGuid():N}@example.com" };
        artist.SetSlug("a-" + studio.Slug);
        Client client = new() { StudioId = at, FirstName = "Walk", LastName = Kept, Email = email };
        DateTime date = DateTime.UtcNow.Date.AddDays(14).AddHours(10);
        Appointment appointment = new()
        {
            StudioId = at,
            ArtistId = artist.Id,
            ClientId = client.Id,
            Date = date,
            EndDate = date.AddHours(1),
            DurationMinutes = 60,
            Status = AppointmentStatus.Confirmed,
            DepositAmount = 1000m,
            Notes = Kept,
        };
        ConsentForm consent = new()
        {
            StudioId = at,
            ClientId = client.Id,
            AppointmentId = appointment.Id,
            SignedAt = DateTime.UtcNow,
            SignatureData = Kept,
            ConsentTextSnapshot = Kept,
        };
        IntakeForm intake = new() { StudioId = at, ClientId = client.Id, AppointmentId = appointment.Id, FormData = Kept, SubmittedAt = DateTime.UtcNow };
        Design design = new() { StudioId = at, ClientId = client.Id, ArtistId = artist.Id, Title = Kept, Description = Kept };
        Payment payment = new()
        {
            StudioId = at,
            ClientId = client.Id,
            AppointmentId = appointment.Id,
            Amount = 1000m,
            Currency = "ALL",
            Method = ClientPaymentMethod.Cash,
            Status = PaymentStatus.Paid,
            PaidAt = DateTime.UtcNow,
            CashNote = Kept,
        };
        TattooRecord tattoo = new()
        {
            StudioId = at,
            ClientId = client.Id,
            ArtistId = artist.Id,
            Description = Kept,
            BodyLocation = "left-forearm",
            CompletedAt = DateTime.UtcNow.AddMonths(-2),
        };
        await using AppDbContext db = fixture.CreateDbContext(at);
        db.AddRange(studio, artist, client, appointment, consent, intake, design, payment, tattoo);
        db.Add(new DesignRevision { StudioId = at, DesignId = design.Id, VersionNumber = 1, FileUrl = "designs/one.png", Notes = Kept });
        db.Add(new ClientProfile { StudioId = at, ClientId = client.Id, MedicalNotes = Kept, Allergies = Kept });
        await db.SaveChangesAsync();
        return new Seeded(email, studio.Slug, artist.Slug!, at, artist.Id, client.Id, appointment.Id, consent.Id, intake.Id, design.Id, payment.Id, tattoo.Id);
    }

    private async Task<IHost> StartHostAsync()
    {
        ISubscriptionAccessService subscriptions = Substitute.For<ISubscriptionAccessService>();
        subscriptions.IsStudioActiveAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(true);
        subscriptions.GetSnapshotAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(new SubscriptionSnapshot(SubscriptionStatus.Active, null, DateTime.MinValue));
        Assembly api = typeof(AuthEndpoints).Assembly;

        IHost host = await new HostBuilder()
            .UseDefaultServiceProvider(options =>
            {
                options.ValidateOnBuild = false;
                options.ValidateScopes = false;
            })
            .ConfigureAppConfiguration(config => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:SecretKey"] = "studio-record-endpoint-test-signing-key-32b!",
                ["Jwt:Issuer"] = "test-issuer",
                ["Jwt:Audience"] = "test-audience",
                ["Jwt:AccessTokenExpiryMinutes"] = "15",
            }))
            .ConfigureWebHost(webBuilder =>
            {
                webBuilder.UseTestServer();
                webBuilder.ConfigureServices((context, services) =>
                {
                    services.AddRouting();
                    services.AddHttpContextAccessor();
                    services.AddScoped<ICurrentTenant, CurrentTenantService>();
                    services.AddScoped<ICurrentUser, CurrentUserService>();
                    services.AddScoped<IRequestSessionContext, RequestSessionContext>();
                    services.AddScoped<IIdentityService, IdentityService>();
                    services.AddSingleton<ISessionRevocationStore, InMemorySessionRevocationStore>();
                    services.AddSingleton(subscriptions);
                    services.AddSingleton(Substitute.For<IConnectionMultiplexer>());
                    services.AddSingleton(TwoStepOff.Create());

                    services.AddDbContext<AppDbContext>(options => options.UseTestMySql(fixture.ConnectionString));
                    services.AddScoped<IAppDbContext>(sp => sp.GetRequiredService<AppDbContext>());
                    services.AddDataProtection();
                    services.AddIdentityCore<IdentityUser>(options => options.Password.RequireNonAlphanumeric = false)
                        .AddRoles<IdentityRole>()
                        .AddEntityFrameworkStores<AppDbContext>()
                        .AddDefaultTokenProviders();

                    Assembly application = typeof(ValidationBehavior<,>).Assembly;
                    services.AddMediatR(cfg => cfg.RegisterServicesFromAssembly(application));
                    services.AddValidatorsFromAssembly(application);
                    services.AddTransient(typeof(IPipelineBehavior<,>), typeof(ValidationBehavior<,>));
                    services.AddApiAuthentication(context.Configuration);
                    services.AddApiAuthorization();
                    services.AddStandInsForTheRest(api);
                });
                webBuilder.Configure(app =>
                {
                    app.UseMiddleware<ExceptionMiddleware>();
                    app.UseRouting();
                    app.UseAuthentication();
                    app.UseMiddleware<TenantMiddleware>();
                    app.UseAuthorization();
                    // Every endpoint file, found by itself, so an address added later is in the list above on purpose.
                    app.UseEndpoints(endpoints =>
                    {
                        foreach (MethodInfo map in api.GetTypes().Where(t => t.Namespace == typeof(AuthEndpoints).Namespace)
                            .SelectMany(t => t.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.DeclaredOnly))
                            .Where(m => m.Name.StartsWith("Map", StringComparison.Ordinal) && m.GetParameters() is [{ } only]
                                && only.ParameterType == typeof(IEndpointRouteBuilder)))
                            map.Invoke(null, [endpoints]);
                    });
                });
            })
            .StartAsync();

        using IServiceScope scope = host.Services.CreateScope();
        RoleManager<IdentityRole> roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        // Another test class may create the same role at the same moment: a lost race is fine.
        if (!await roles.RoleExistsAsync("client"))
        {
            try { await roles.CreateAsync(new IdentityRole("client")); }
            catch (DbUpdateException) { }
        }
        return host;
    }
}
