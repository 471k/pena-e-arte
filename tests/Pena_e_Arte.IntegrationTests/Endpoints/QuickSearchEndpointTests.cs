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
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Tokens;
using NSubstitute;
using Pena_e_Arte.API.Endpoints;
using Pena_e_Arte.API.Extensions;
using Pena_e_Arte.API.Middleware;
using Pena_e_Arte.Application.Clients.Queries;
using Pena_e_Arte.Application.Common.Behaviors;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Infrastructure.Services;
using Pena_e_Arte.IntegrationTests.Infrastructure;

namespace Pena_e_Arte.IntegrationTests.Endpoints;

// PB4: GET /api/v1/search?q= through the real authorization pipeline, the tenant middleware and MySQL.
// What matters most here is what the search must NOT return: another studio's people, another artist's
// sessions, full contact details.
[Collection("Database")]
public class QuickSearchEndpointTests(DatabaseFixture fixture)
{
    private const string SigningKeyValue = "quick-search-endpoint-test-key-32-bytes-min!";

    [Fact]
    public async Task NoToken_Returns401()
    {
        using IHost host = await BuildHost();
        using HttpClient http = host.GetTestServer().CreateClient();

        HttpResponseMessage response = await http.GetAsync("/api/v1/search?q=zeqiri");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Client_Returns403()
    {
        Seeded s = await SeedAsync();
        using IHost host = await BuildHost();
        using HttpClient http = host.GetTestServer().CreateClient();

        HttpResponseMessage response = await Get(http, BuildToken(s.StudioId, "client", Guid.NewGuid()), $"/api/v1/search?q={s.Marker}");

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Theory]
    [InlineData("")]
    [InlineData("?q=")]
    [InlineData("?q=a")]
    [InlineData("?q=%20a%20")]
    public async Task TooShort_Returns422(string queryString)
    {
        Seeded s = await SeedAsync();
        using IHost host = await BuildHost();
        using HttpClient http = host.GetTestServer().CreateClient();

        HttpResponseMessage response = await Get(http, BuildToken(s.StudioId, "owner", Guid.NewGuid()), "/api/v1/search" + queryString);

        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
    }

    [Fact]
    public async Task TooLong_Returns422()
    {
        Seeded s = await SeedAsync();
        using IHost host = await BuildHost();
        using HttpClient http = host.GetTestServer().CreateClient();

        HttpResponseMessage response = await Get(http, BuildToken(s.StudioId, "owner", Guid.NewGuid()), "/api/v1/search?q=" + new string('a', 65));

        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
    }

    [Fact]
    public async Task Owner_FindsTheStudiosClientsByName_WithContactDetailsShortened()
    {
        Seeded s = await SeedAsync();
        using IHost host = await BuildHost();
        using HttpClient http = host.GetTestServer().CreateClient();

        HttpResponseMessage response = await Get(http, BuildToken(s.StudioId, "owner", Guid.NewGuid()), $"/api/v1/search?q={s.Marker}");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        string body = await response.Content.ReadAsStringAsync();
        QuickSearchResponse result = (await response.Content.ReadFromJsonAsync<QuickSearchResponse>())!;
        result.Clients.Select(c => c.Id).Should().BeEquivalentTo([s.MineClientId, s.OtherArtistsClientId]);
        QuickSearchClientResponse mine = result.Clients.Single(c => c.Id == s.MineClientId);
        mine.Name.Should().Be($"Ana {s.Marker}");
        mine.PhoneLast4.Should().Be("4567");
        mine.MaskedEmail.Should().Be($"a\u2022\u2022\u2022@{s.Marker}.test");
        // Nothing but the shortened forms leaves the server.
        body.Should().NotContain(s.PhoneDigits).And.NotContain($"ana.private@{s.Marker}.test");
    }

    [Fact]
    public async Task FindsAClient_ByFullName_ByEmail_AndByPhoneDigits()
    {
        Seeded s = await SeedAsync();
        using IHost host = await BuildHost();
        using HttpClient http = host.GetTestServer().CreateClient();
        string token = BuildToken(s.StudioId, "owner", Guid.NewGuid());

        (await Search(http, token, $"ana {s.Marker}")).Clients.Select(c => c.Id).Should().Equal(s.MineClientId);
        (await Search(http, token, $"ANA.PRIVATE@{s.Marker}")).Clients.Select(c => c.Id).Should().Equal(s.MineClientId);
        (await Search(http, token, s.PhoneDigits)).Clients.Select(c => c.Id).Should().Equal(s.MineClientId);
        // Typed the way people write a number: spaces don't matter.
        (await Search(http, token, $"{s.PhoneDigits[..3]} {s.PhoneDigits[3..]}")).Clients.Select(c => c.Id).Should().Equal(s.MineClientId);
    }

    [Fact]
    public async Task NeverReturnsAnotherStudiosClientsOrAppointments()
    {
        Seeded mine = await SeedAsync();
        Seeded theirs = await SeedAsync();
        using IHost host = await BuildHost();
        using HttpClient http = host.GetTestServer().CreateClient();

        QuickSearchResponse result = await Search(http, BuildToken(mine.StudioId, "owner", Guid.NewGuid()), theirs.Marker);

        result.Clients.Should().BeEmpty();
        result.Appointments.Should().BeEmpty();
    }

    [Fact]
    public async Task ArchivedClients_AreLeftOut_AsOnTheClientList()
    {
        Seeded s = await SeedAsync();
        using IHost host = await BuildHost();
        using HttpClient http = host.GetTestServer().CreateClient();

        QuickSearchResponse result = await Search(http, BuildToken(s.StudioId, "owner", Guid.NewGuid()), s.Marker);

        result.Clients.Select(c => c.Id).Should().NotContain(s.ArchivedClientId);
    }

    [Fact]
    public async Task Owner_SeesEveryArtistsUpcomingAppointments_SoonestFirst_NotPastOrCancelled()
    {
        Seeded s = await SeedAsync();
        using IHost host = await BuildHost();
        using HttpClient http = host.GetTestServer().CreateClient();

        QuickSearchResponse result = await Search(http, BuildToken(s.StudioId, "owner", Guid.NewGuid()), s.Marker);

        result.Appointments.Select(a => a.Id).Should().Equal(s.MineUpcomingId, s.OtherArtistsUpcomingId);
        QuickSearchAppointmentResponse first = result.Appointments[0];
        first.ClientName.Should().Be($"Ana {s.Marker}");
        first.ServiceName.Should().Be("Linework");
    }

    [Fact]
    public async Task Artist_SeesOnlyTheirOwnAppointments_ButTheStudiosClients_AsOnTheirLists()
    {
        Seeded s = await SeedAsync();
        using IHost host = await BuildHost();
        using HttpClient http = host.GetTestServer().CreateClient();

        QuickSearchResponse result = await Search(http, BuildToken(s.StudioId, "artist", s.ArtistUserId), s.Marker);

        result.Appointments.Select(a => a.Id).Should().Equal(s.MineUpcomingId);
        result.Clients.Select(c => c.Id).Should().BeEquivalentTo([s.MineClientId, s.OtherArtistsClientId]);
    }

    [Fact]
    public async Task ArtistAccountWithoutAProfile_SeesNoAppointments()
    {
        Seeded s = await SeedAsync();
        using IHost host = await BuildHost();
        using HttpClient http = host.GetTestServer().CreateClient();

        QuickSearchResponse result = await Search(http, BuildToken(s.StudioId, "artist", Guid.NewGuid()), s.Marker);

        result.Appointments.Should().BeEmpty();
    }

    [Fact]
    public async Task PlatformAdminOutsideAStudio_FindsNothing()
    {
        Seeded s = await SeedAsync();
        using IHost host = await BuildHost();
        using HttpClient http = host.GetTestServer().CreateClient();

        QuickSearchResponse result = await Search(http, BuildToken(null, "admin", Guid.NewGuid()), s.Marker);

        result.Clients.Should().BeEmpty();
        result.Appointments.Should().BeEmpty();
    }

    [Fact]
    public async Task AtMostFivePerGroup()
    {
        Seeded s = await SeedAsync(extraClients: 7);
        using IHost host = await BuildHost();
        using HttpClient http = host.GetTestServer().CreateClient();

        QuickSearchResponse result = await Search(http, BuildToken(s.StudioId, "owner", Guid.NewGuid()), s.Marker);

        result.Clients.Should().HaveCount(5);
        result.Appointments.Should().HaveCount(5);
        result.Appointments.Select(a => a.Date).Should().BeInAscendingOrder();
    }

    // "See all N clients": the total behind the five rows.

    [Fact]
    public async Task ClientTotal_CountsEveryMatch_NotOnlyTheFiveReturned_AndLeavesArchivedOut()
    {
        Seeded s = await SeedAsync(extraClients: 7);
        using IHost host = await BuildHost();
        using HttpClient http = host.GetTestServer().CreateClient();

        QuickSearchResponse result = await Search(http, BuildToken(s.StudioId, "owner", Guid.NewGuid()), s.Marker);

        // Ana, Besa and the seven extras. "Gone" is archived: not listed, so not counted.
        result.Clients.Should().HaveCount(5);
        result.ClientTotal.Should().Be(9);
    }

    [Fact]
    public async Task ClientTotal_IsTheNumberReturned_WhenFiveOrFewerMatch()
    {
        Seeded s = await SeedAsync();
        using IHost host = await BuildHost();
        using HttpClient http = host.GetTestServer().CreateClient();
        string token = BuildToken(s.StudioId, "owner", Guid.NewGuid());

        (await Search(http, token, s.Marker)).ClientTotal.Should().Be(2);
        (await Search(http, token, Guid.NewGuid().ToString("N"))).ClientTotal.Should().Be(0);
    }

    [Fact]
    public async Task ClientTotal_ExactlyFiveMatches_IsFive()
    {
        Seeded s = await SeedAsync(extraClients: 3);
        using IHost host = await BuildHost();
        using HttpClient http = host.GetTestServer().CreateClient();

        QuickSearchResponse result = await Search(http, BuildToken(s.StudioId, "owner", Guid.NewGuid()), s.Marker);

        result.Clients.Should().HaveCount(5);
        result.ClientTotal.Should().Be(5);
    }

    [Fact]
    public async Task ClientTotal_NeverCountsAnotherStudiosClients()
    {
        // Two studios whose clients share one last name: each studio's total is its own, never the sum.
        string sharedMarker = "q" + Guid.NewGuid().ToString("N")[..12];
        Seeded mine = await SeedAsync(extraClients: 7, marker: sharedMarker);
        Seeded theirs = await SeedAsync(extraClients: 4, marker: sharedMarker);
        using IHost host = await BuildHost();
        using HttpClient http = host.GetTestServer().CreateClient();

        QuickSearchResponse forMine = await Search(http, BuildToken(mine.StudioId, "owner", Guid.NewGuid()), sharedMarker);
        QuickSearchResponse forTheirs = await Search(http, BuildToken(theirs.StudioId, "owner", Guid.NewGuid()), sharedMarker);

        forMine.ClientTotal.Should().Be(9);
        forTheirs.ClientTotal.Should().Be(6);
    }

    [Fact]
    public async Task ClientTotal_ForAnArtist_IsTheWholeStudios_AsOnTheirClientList()
    {
        Seeded s = await SeedAsync(extraClients: 7);
        using IHost host = await BuildHost();
        using HttpClient http = host.GetTestServer().CreateClient();

        QuickSearchResponse result = await Search(http, BuildToken(s.StudioId, "artist", s.ArtistUserId), s.Marker);

        result.ClientTotal.Should().Be(9);
    }

    [Fact]
    public async Task ClientTotal_PlatformAdminOutsideAStudio_IsZero()
    {
        Seeded s = await SeedAsync(extraClients: 7);
        using IHost host = await BuildHost();
        using HttpClient http = host.GetTestServer().CreateClient();

        QuickSearchResponse result = await Search(http, BuildToken(null, "admin", Guid.NewGuid()), s.Marker);

        result.ClientTotal.Should().Be(0);
    }

    [Fact]
    public async Task ClientTotal_IsWhatTheClientListFinds_ForTheSameText()
    {
        // "See all N clients" opens the client list with the text that was searched: the list must hold N rows,
        // for a last name, a full name, an email and a phone number alike.
        Seeded s = await SeedAsync(extraClients: 7);
        using IHost host = await BuildHost();
        using HttpClient http = host.GetTestServer().CreateClient();
        string token = BuildToken(s.StudioId, "owner", Guid.NewGuid());

        string[] texts =
        [
            s.Marker, $"ana {s.Marker}", $"extra3 {s.Marker}", $"ANA.PRIVATE@{s.Marker}",
            s.PhoneDigits, $"{s.PhoneDigits[..3]} {s.PhoneDigits[3..]}",
        ];
        foreach (string text in texts)
        {
            QuickSearchResponse found = await Search(http, token, text);
            await using AppDbContext ctx = fixture.CreateDbContext(s.StudioId);
            List<ClientResponse> listed = await new GetClientsHandler(ctx).Handle(new GetClientsQuery(text), default);

            found.ClientTotal.Should().BeGreaterThan(0, "the text is one that matches someone");
            listed.Should().HaveCount(found.ClientTotal, "the client list is where \"See all\" lands");
        }
    }

    [Fact]
    public async Task NoMatch_ReturnsEmptyGroups()
    {
        Seeded s = await SeedAsync();
        using IHost host = await BuildHost();
        using HttpClient http = host.GetTestServer().CreateClient();

        QuickSearchResponse result = await Search(http, BuildToken(s.StudioId, "owner", Guid.NewGuid()), Guid.NewGuid().ToString("N"));

        result.Clients.Should().BeEmpty();
        result.Appointments.Should().BeEmpty();
    }

    // ── Seed ────────────────────────────────────────────────────────────────────────────────────────────────────────

    private sealed record Seeded(
        Guid StudioId, string Marker, string PhoneDigits, Guid ArtistUserId,
        Guid MineClientId, Guid OtherArtistsClientId, Guid ArchivedClientId,
        Guid MineUpcomingId, Guid OtherArtistsUpcomingId);

    /// <summary>
    /// One studio with two artists. Every client's last name is a marker unique to this call, so a search for it
    /// can only match this seed, whatever else the shared test database holds. Pass a marker to give two studios
    /// clients of the same name.
    /// </summary>
    private async Task<Seeded> SeedAsync(int extraClients = 0, string? marker = null)
    {
        Guid studioId = Guid.NewGuid();
        Guid artistUserId = Guid.NewGuid();
        marker ??= "q" + Guid.NewGuid().ToString("N")[..12];
        // Nine digits unique to this seed (hex letters mapped to digits), so the phone search can't match another's.
        string phoneDigits = new(Guid.NewGuid().ToString("N")[..9].Select(c => char.IsAsciiDigit(c) ? c : (char)('0' + (c - 'a'))).ToArray());

        await using AppDbContext ctx = fixture.CreateDbContext(studioId);
        ctx.Studios.Add(new Studio { Id = studioId, Name = "Search", Slug = studioId.ToString("N")[..8], CountryCode = "AL", Currency = "EUR" });
        Artist me = new() { StudioId = studioId, UserId = artistUserId, FirstName = "Me", LastName = "Artist", Email = $"{Guid.NewGuid():N}@a.test", IsActive = true };
        Artist other = new() { StudioId = studioId, UserId = Guid.NewGuid(), FirstName = "Other", LastName = "Artist", Email = $"{Guid.NewGuid():N}@a.test", IsActive = true };
        Service service = new() { StudioId = studioId, Name = "Linework", DurationMinutes = 60, IsActive = true };
        Client mine = new() { StudioId = studioId, FirstName = "Ana", LastName = marker, Email = $"ana.private@{marker}.test", Phone = $"+355 {phoneDigits[..3]} {phoneDigits[3..]}4567" };
        Client othersClient = new() { StudioId = studioId, FirstName = "Besa", LastName = marker, Email = $"{Guid.NewGuid():N}@c.test" };
        Client archived = new() { StudioId = studioId, FirstName = "Gone", LastName = marker, Email = $"{Guid.NewGuid():N}@c.test", ArchivedAt = DateTime.UtcNow };
        ctx.AddRange(me, other, service, mine, othersClient, archived);
        List<Client> extras = Enumerable.Range(0, extraClients)
            .Select(i => new Client { StudioId = studioId, FirstName = $"Extra{i}", LastName = marker, Email = $"{Guid.NewGuid():N}@c.test" })
            .ToList();
        ctx.AddRange(extras);
        await ctx.SaveChangesAsync();

        DateTime now = DateTime.UtcNow;
        Appointment mineUpcoming = Appt(studioId, me.Id, mine.Id, service.Id, now.AddDays(2), AppointmentStatus.Confirmed);
        Appointment othersUpcoming = Appt(studioId, other.Id, othersClient.Id, null, now.AddDays(3), AppointmentStatus.Pending);
        ctx.AddRange(
            mineUpcoming,
            othersUpcoming,
            Appt(studioId, me.Id, mine.Id, service.Id, now.AddDays(-5), AppointmentStatus.Completed),
            Appt(studioId, me.Id, mine.Id, service.Id, now.AddDays(4), AppointmentStatus.Cancelled));
        ctx.AddRange(extras.Select((c, i) => Appt(studioId, me.Id, c.Id, service.Id, now.AddDays(10 + i), AppointmentStatus.Confirmed)));
        await ctx.SaveChangesAsync();

        return new Seeded(studioId, marker, phoneDigits, artistUserId,
            mine.Id, othersClient.Id, archived.Id, mineUpcoming.Id, othersUpcoming.Id);
    }

    private static Appointment Appt(Guid studioId, Guid artistId, Guid clientId, Guid? serviceId, DateTime start, AppointmentStatus status) =>
        new()
        {
            StudioId = studioId,
            ArtistId = artistId,
            ClientId = clientId,
            ServiceId = serviceId,
            Date = start,
            EndDate = start.AddHours(1),
            DurationMinutes = 60,
            Status = status,
        };

    // ── Host ────────────────────────────────────────────────────────────────────────────────────────────────────────

    private static async Task<QuickSearchResponse> Search(HttpClient http, string token, string q)
    {
        HttpResponseMessage response = await Get(http, token, "/api/v1/search?q=" + Uri.EscapeDataString(q));
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<QuickSearchResponse>())!;
    }

    private static Task<HttpResponseMessage> Get(HttpClient http, string token, string url)
    {
        HttpRequestMessage request = new(HttpMethod.Get, url);
        request.Headers.Add("Authorization", $"Bearer {token}");
        return http.SendAsync(request);
    }

    private async Task<IHost> BuildHost()
    {
        ISubscriptionAccessService subscriptions = Substitute.For<ISubscriptionAccessService>();
        subscriptions.IsStudioActiveAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(true);
        subscriptions.GetSnapshotAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(new SubscriptionSnapshot(SubscriptionStatus.Active, null, DateTime.MinValue));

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
                    services.AddSingleton(TimeProvider.System);

                    services.AddDbContext<AppDbContext>(options =>
                        options.UseTestMySql(fixture.ConnectionString));
                    services.AddScoped<IAppDbContext>(sp => sp.GetRequiredService<AppDbContext>());

                    Assembly applicationAssembly = typeof(ValidationBehavior<,>).Assembly;
                    services.AddMediatR(cfg => cfg.RegisterServicesFromAssembly(applicationAssembly));
                    services.AddValidatorsFromAssembly(applicationAssembly);
                    services.AddTransient(typeof(IPipelineBehavior<,>), typeof(ValidationBehavior<,>));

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
                    app.UseEndpoints(endpoints => endpoints.MapSearchEndpoints());
                });
            });

        return await builder.StartAsync();
    }

    private static string BuildToken(Guid? tenantId, string role, Guid userId)
    {
        List<Claim> claims =
        [
            new Claim(ClaimTypes.NameIdentifier, userId.ToString()),
            new Claim(ClaimTypes.Role, role),
        ];
        if (tenantId is Guid id) claims.Add(new Claim("tenant_id", id.ToString()));

        return new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
            issuer: "iss", audience: "aud",
            claims: claims,
            expires: DateTime.UtcNow.AddMinutes(5),
            signingCredentials: new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(SigningKeyValue)),
                SecurityAlgorithms.HmacSha256)));
    }
}
