using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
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
using Pena_e_Arte.Application.Common.Behaviors;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Infrastructure.Services;
using Pena_e_Arte.IntegrationTests.Infrastructure;
using StackExchange.Redis;

namespace Pena_e_Arte.IntegrationTests.Endpoints;

/// <summary>
/// STUDIO-ARTIST-BOOK (23 Dec 2026): a studio is bookable, and shown to people who browse, once it has an artist. The
/// owner's and the public endpoints together, over HTTP against real MySQL, so the SQL is the SQL production runs.
/// </summary>
[Collection("Database")]
public class BookableStudioEndpointTests(DatabaseFixture fixture)
{
    private const string SigningKeyValue = "bookable-studio-endpoint-test-key-32-bytes!!";

    [Fact]
    public async Task ANewStudio_IsNowhere_UntilItsOwnerAddsThemselves_AndCanThenBeBookedAtOnce()
    {
        Seeded mine = await SeedStudioAsync(hoursReviewed: true);
        // Another studio with a working artist: it must never make this one bookable.
        Seeded other = await SeedStudioAsync(hoursReviewed: true);
        await SeedArtistAsync(other.StudioId, withSchedule: true);
        using IHost host = await BuildHost();
        using HttpClient http = host.GetTestServer().CreateClient();

        (await ShownAsync(http, mine)).Should().Be(new Shown(Nearby: false, Map: false, Sitemap: false));
        JsonElement empty = await PageAsync(http, $"studios/{mine.Slug}");
        empty.GetProperty("showBookingCta").GetBoolean().Should().BeFalse();
        empty.GetProperty("name").GetString().Should().Be("Bookable", "the page itself still opens by its link");

        HttpResponseMessage created = await Post(http, "/api/v1/artists/me", BuildToken(mine.StudioId, "owner"),
            new { firstName = "Any", lastName = $"Artist {mine.Slug}" });
        created.IsSuccessStatusCode.Should().BeTrue(await created.Content.ReadAsStringAsync());
        string artistSlug = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("slug").GetString()!;

        (await ShownAsync(http, mine)).Should().Be(new Shown(Nearby: true, Map: true, Sitemap: true));
        (await PageAsync(http, $"studios/{mine.Slug}")).GetProperty("showBookingCta").GetBoolean().Should().BeTrue();
        JsonElement artistPage = await PageAsync(http, $"artists/{artistSlug}");
        artistPage.GetProperty("showBookingCta").GetBoolean().Should().BeTrue();
        artistPage.GetProperty("studioCity").GetString().Should().Be("Nowhere");
        artistPage.GetProperty("studioTimezone").GetString().Should().Be("Europe/Tirane");

        // What the new artist started with: the open days of their own studio, saved together with the artist.
        await using AppDbContext db = fixture.CreateDbContext(mine.StudioId);
        List<ArtistSchedule> days = await db.ArtistSchedules.AsNoTracking().ToListAsync();
        ArtistSchedule day = days.Should().ContainSingle("Sunday is closed").Subject;
        day.DayOfWeek.Should().Be(DayOfWeek.Monday);
        day.StartTime.Should().Be(new TimeSpan(10, 0, 0));
        day.EndTime.Should().Be(new TimeSpan(19, 0, 0));
        day.IsAvailable.Should().BeTrue();
    }

    [Fact]
    public async Task AnArtistWithoutWorkingHours_PutsTheStudioOnDiscover_ButNobodyCanBeBooked()
    {
        Seeded s = await SeedStudioAsync(hoursReviewed: true);
        string artistSlug = await SeedArtistAsync(s.StudioId, withSchedule: false);
        using IHost host = await BuildHost();
        using HttpClient http = host.GetTestServer().CreateClient();

        (await ShownAsync(http, s)).Should().Be(new Shown(Nearby: true, Map: true, Sitemap: true));
        (await PageAsync(http, $"studios/{s.Slug}")).GetProperty("showBookingCta").GetBoolean().Should().BeFalse();
        (await PageAsync(http, $"artists/{artistSlug}")).GetProperty("showBookingCta").GetBoolean().Should().BeFalse();
    }

    [Fact]
    public async Task Hours_ReachThePublicPage_OnlyOnceTheOwnerKeepsThem()
    {
        Seeded s = await SeedStudioAsync(hoursReviewed: false);
        using IHost host = await BuildHost();
        using HttpClient http = host.GetTestServer().CreateClient();

        (await PageAsync(http, $"studios/{s.Slug}")).GetProperty("hours").GetArrayLength().Should().Be(0);

        HttpResponseMessage kept = await Post(http, "/api/v1/studios/me/hours/confirm", BuildToken(s.StudioId, "owner"), null);
        kept.IsSuccessStatusCode.Should().BeTrue($"{(int)kept.StatusCode} {await kept.Content.ReadAsStringAsync()}");

        (await PageAsync(http, $"studios/{s.Slug}")).GetProperty("hours").GetArrayLength().Should().Be(2);
    }

    // ── Helpers ───────────────────────────────────────────────────────────────────────────────────────────

    private sealed record Seeded(Guid StudioId, string Slug, double Lat, double Lng);

    private sealed record Shown(bool Nearby, bool Map, bool Sitemap);

    /// <summary>A listed studio, open on Monday and closed on Sunday, at a spot of its own in the middle of an ocean.</summary>
    private async Task<Seeded> SeedStudioAsync(bool hoursReviewed)
    {
        Guid id = Guid.NewGuid();
        Seeded s = new(id, "b-" + id.ToString("N")[..12], -40 - Random.Shared.NextDouble() * 10, -110 - Random.Shared.NextDouble() * 20);
        await using AppDbContext ctx = fixture.CreateDbContext(id);
        ctx.Studios.Add(new Studio
        {
            Id = id,
            Name = "Bookable",
            Slug = s.Slug,
            City = "Nowhere",
            CountryCode = "AL",
            Currency = "EUR",
            Timezone = "Europe/Tirane",
            Latitude = s.Lat,
            Longitude = s.Lng,
            HoursReviewedAt = hoursReviewed ? DateTime.UtcNow : null,
        });
        ctx.StudioHours.Add(new StudioHours { StudioId = id, DayOfWeek = DayOfWeek.Monday, StartTime = new TimeSpan(10, 0, 0), EndTime = new TimeSpan(19, 0, 0), IsOpen = true });
        ctx.StudioHours.Add(new StudioHours { StudioId = id, DayOfWeek = DayOfWeek.Sunday, StartTime = new TimeSpan(9, 0, 0), EndTime = new TimeSpan(18, 0, 0), IsOpen = false });
        await ctx.SaveChangesAsync();
        return s;
    }

    private async Task<string> SeedArtistAsync(Guid studioId, bool withSchedule)
    {
        await using AppDbContext ctx = fixture.CreateDbContext(studioId);
        Artist artist = new() { StudioId = studioId, UserId = Guid.NewGuid(), FirstName = "Any", LastName = "Artist", Email = $"{Guid.NewGuid():N}@a.test" };
        artist.SetSlug("a-" + artist.Id.ToString("N")[..12]);
        ctx.Artists.Add(artist);
        if (withSchedule)
            ctx.ArtistSchedules.Add(new ArtistSchedule { StudioId = studioId, ArtistId = artist.Id, DayOfWeek = DayOfWeek.Tuesday, StartTime = new TimeSpan(9, 0, 0), EndTime = new TimeSpan(18, 0, 0), IsAvailable = true });
        await ctx.SaveChangesAsync();
        return artist.Slug!;
    }

    private static async Task<Shown> ShownAsync(HttpClient http, Seeded s)
    {
        FormattableString nearbyUrl = $"/api/v1/public/studios/nearby?lat={s.Lat}&lng={s.Lng}&radiusKm=5";
        JsonElement nearby = await http.GetFromJsonAsync<JsonElement>(FormattableString.Invariant(nearbyUrl));
        JsonElement map = await http.GetFromJsonAsync<JsonElement>("/api/v1/studios/map");
        string sitemap = await http.GetStringAsync("/sitemap.xml");
        bool Has(JsonElement list, string idProperty) => list.EnumerateArray().Any(x => x.GetProperty(idProperty).GetGuid() == s.StudioId);
        return new Shown(Has(nearby, "studioId"), Has(map, "id"), sitemap.Contains($"/s/{s.Slug}<", StringComparison.Ordinal));
    }

    private static async Task<JsonElement> PageAsync(HttpClient http, string path)
    {
        HttpResponseMessage response = await http.GetAsync($"/api/v1/public/{path}");
        response.StatusCode.Should().Be(HttpStatusCode.OK, path);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static Task<HttpResponseMessage> Post(HttpClient http, string url, string token, object? body)
    {
        HttpRequestMessage request = new(HttpMethod.Post, url);
        if (body is not null) request.Content = JsonContent.Create(body);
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
                    services.AddSingleton(Substitute.For<IPlanLimitService>());
                    // Other endpoints inject these; only their presence matters here.
                    services.AddSingleton(Substitute.For<IConnectionMultiplexer>());
                    services.AddSingleton(Substitute.For<IGeoIpService>());
                    services.AddSingleton(Substitute.For<IUserAgentParser>());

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
                                IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(SigningKeyValue)),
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
                    app.UseEndpoints(endpoints =>
                    {
                        endpoints.MapPublicEndpoints();
                        endpoints.MapStudioEndpoints();
                        endpoints.MapArtistEndpoints();
                    });
                });
            });

        return await builder.StartAsync();
    }

    private static string BuildToken(Guid tenantId, string role)
    {
        List<Claim> claims =
        [
            new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString()),
            new Claim(ClaimTypes.Email, $"{Guid.NewGuid():N}@owner.test"),
            new Claim(ClaimTypes.Role, role),
            new Claim("tenant_id", tenantId.ToString()),
        ];

        return new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
            issuer: "iss", audience: "aud",
            claims: claims,
            expires: DateTime.UtcNow.AddMinutes(5),
            signingCredentials: new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(SigningKeyValue)),
                SecurityAlgorithms.HmacSha256)));
    }
}
