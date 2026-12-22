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
using Pena_e_Arte.Application.Public.Queries;
using Pena_e_Arte.Application.Studios.Queries;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Contracts.Responses.Public;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Infrastructure.Services;
using Pena_e_Arte.IntegrationTests.Infrastructure;
using StackExchange.Redis;

namespace Pena_e_Arte.IntegrationTests.Endpoints;

// "Listed on Discover" (7 Dec 2026): PUT /api/v1/studios/me/discover-listing through the real authorization
// pipeline and MySQL, then the discovery queries against the same database, so the SQL they translate to is
// the SQL production runs (the feed's filter is a correlated subquery; the sitemap's sits inside an Any).
[Collection("Database")]
public class StudioDiscoverListingEndpointTests(DatabaseFixture fixture)
{
    private const string SigningKeyValue = "discover-listing-endpoint-test-key-32-bytes!";
    private const string Url = "/api/v1/studios/me/discover-listing";

    [Fact]
    public async Task NoToken_Returns401()
    {
        using IHost host = await BuildHost();
        using HttpClient http = host.GetTestServer().CreateClient();

        HttpResponseMessage response = await http.PutAsJsonAsync(Url, new { listedOnDiscover = false });

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Theory]
    [InlineData("artist")]
    [InlineData("client")]
    public async Task NotTheOwner_Returns403_AndNothingChanges(string role)
    {
        Seeded s = await SeedAsync();
        using IHost host = await BuildHost();
        using HttpClient http = host.GetTestServer().CreateClient();

        HttpResponseMessage response = await Put(http, BuildToken(s.StudioId, role, Guid.NewGuid()), new { listedOnDiscover = false });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await ReadListedAsync(s.StudioId)).Should().BeTrue();
    }

    [Fact]
    public async Task Owner_WithoutTheField_Returns422_AndTheStudioStaysListed()
    {
        // A missing field must never be read as "false": that would unlist a studio by accident.
        Seeded s = await SeedAsync();
        using IHost host = await BuildHost();
        using HttpClient http = host.GetTestServer().CreateClient();

        HttpResponseMessage response = await Put(http, BuildToken(s.StudioId, "owner", Guid.NewGuid()), new { });

        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await ReadListedAsync(s.StudioId)).Should().BeTrue();
    }

    [Fact]
    public async Task Owner_TakesTheStudioOffDiscover_ThenPutsItBack_AndEveryBrowsingSurfaceFollows()
    {
        Seeded s = await SeedAsync();
        using IHost host = await BuildHost();
        using HttpClient http = host.GetTestServer().CreateClient();
        string owner = BuildToken(s.StudioId, "owner", Guid.NewGuid());

        (await SurfacesAsync(s)).Should().Be(new Surfaces(Nearby: true, Map: true, FeedImages: 2, SitemapStudio: true, SitemapArtist: true));

        HttpResponseMessage off = await Put(http, owner, new { listedOnDiscover = false });
        off.StatusCode.Should().Be(HttpStatusCode.OK);
        (await off.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("listedOnDiscover").GetBoolean().Should().BeFalse();
        (await ReadListedAsync(s.StudioId)).Should().BeFalse();
        (await SurfacesAsync(s)).Should().Be(new Surfaces(Nearby: false, Map: false, FeedImages: 0, SitemapStudio: false, SitemapArtist: false));

        // The pages themselves still answer by direct link, and say they are not listed.
        await using (AppDbContext ctx = fixture.CreateDbContext(Guid.Empty))
        {
            PublicStudioResponse? studioPage = await new GetPublicStudioHandler(ctx, TimeProvider.System).Handle(new GetPublicStudioQuery(s.StudioSlug), default);
            PublicArtistResponse? artistPage = await new GetPublicArtistHandler(ctx).Handle(new GetPublicArtistQuery(s.ArtistSlug, null), default);
            studioPage.Should().NotBeNull();
            studioPage!.ListedOnDiscover.Should().BeFalse();
            artistPage.Should().NotBeNull();
            artistPage!.ListedOnDiscover.Should().BeFalse();
        }

        HttpResponseMessage on = await Put(http, owner, new { listedOnDiscover = true });
        on.StatusCode.Should().Be(HttpStatusCode.OK);
        (await on.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("listedOnDiscover").GetBoolean().Should().BeTrue();
        (await SurfacesAsync(s)).Should().Be(new Surfaces(Nearby: true, Map: true, FeedImages: 2, SitemapStudio: true, SitemapArtist: true));
    }

    [Fact]
    public async Task Owner_CannotChangeAnotherStudio_TheirOwnIsTheOneThatChanges()
    {
        // The route has no studio id: it is always the caller's own studio.
        Seeded mine = await SeedAsync();
        Seeded theirs = await SeedAsync();
        using IHost host = await BuildHost();
        using HttpClient http = host.GetTestServer().CreateClient();

        HttpResponseMessage response = await Put(http, BuildToken(mine.StudioId, "owner", Guid.NewGuid()), new { listedOnDiscover = false });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await ReadListedAsync(mine.StudioId)).Should().BeFalse();
        (await ReadListedAsync(theirs.StudioId)).Should().BeTrue();
    }

    [Fact]
    public async Task TheColumnStoresFalse_AndDefaultsToTrue()
    {
        // The column has a database default of true. A studio saved as unlisted must be stored as unlisted
        // (not swallowed by the default), and one saved without touching the property must be listed.
        Guid unlistedId = Guid.NewGuid();
        Guid defaultId = Guid.NewGuid();
        await using (AppDbContext ctx = fixture.CreateDbContext(Guid.Empty))
        {
            ctx.Studios.Add(new Studio { Id = unlistedId, Name = "Unlisted", Slug = unlistedId.ToString("N")[..12], CountryCode = "AL", Currency = "EUR", ListedOnDiscover = false });
            ctx.Studios.Add(new Studio { Id = defaultId, Name = "Default", Slug = defaultId.ToString("N")[..12], CountryCode = "AL", Currency = "EUR" });
            await ctx.SaveChangesAsync();
        }

        (await ReadListedAsync(unlistedId)).Should().BeFalse();
        (await ReadListedAsync(defaultId)).Should().BeTrue();
    }

    [Fact]
    public async Task CrawlerShells_SayNoindexInTheHeaderAndTheMarkup_OnlyWhileTheStudioIsOffDiscover()
    {
        Seeded s = await SeedAsync();
        using IHost host = await BuildPublicHost();
        using HttpClient http = host.GetTestServer().CreateClient();
        string[] shells = [$"/api/v1/public/seo/studios/{s.StudioSlug}", $"/api/v1/public/seo/artists/{s.ArtistSlug}"];

        foreach (string url in shells)
        {
            HttpResponseMessage listed = await http.GetAsync(url);
            listed.StatusCode.Should().Be(HttpStatusCode.OK, url);
            listed.Headers.Contains("X-Robots-Tag").Should().BeFalse(url);
            (await listed.Content.ReadAsStringAsync()).Should().Contain("content=\"index,follow\"");
        }

        await using (AppDbContext ctx = fixture.CreateDbContext(Guid.Empty))
        {
            Studio studio = await ctx.Studios.SingleAsync(st => st.Id == s.StudioId);
            studio.ListedOnDiscover = false;
            await ctx.SaveChangesAsync();
        }

        foreach (string url in shells)
        {
            // Still 200: the page is reachable by link, it only asks not to be listed.
            HttpResponseMessage unlisted = await http.GetAsync(url);
            unlisted.StatusCode.Should().Be(HttpStatusCode.OK, url);
            unlisted.Headers.GetValues("X-Robots-Tag").Should().Equal("noindex");
            string html = await unlisted.Content.ReadAsStringAsync();
            html.Should().Contain("name=\"robots\" content=\"noindex\"").And.NotContain("index,follow");
        }
    }

    // ── Helpers ───────────────────────────────────────────────────────────────────────────────────────────

    private sealed record Seeded(Guid StudioId, string StudioSlug, string ArtistSlug, string Marker, double Lat, double Lng);

    private sealed record Surfaces(bool Nearby, bool Map, int FeedImages, bool SitemapStudio, bool SitemapArtist);

    /// <summary>
    /// One listed, published studio with one artist and two portfolio images, at a spot of its own in the middle
    /// of an ocean and with a marker unique to this call, so nothing else in the shared test database can be
    /// near it or match a search for it.
    /// </summary>
    private async Task<Seeded> SeedAsync()
    {
        Guid studioId = Guid.NewGuid();
        string marker = "d" + Guid.NewGuid().ToString("N")[..12];
        double lat = -40 - Random.Shared.NextDouble() * 10;
        double lng = -110 - Random.Shared.NextDouble() * 20;

        await using AppDbContext ctx = fixture.CreateDbContext(studioId);
        ctx.Studios.Add(new Studio
        {
            Id = studioId,
            Name = "Listing " + marker,
            Slug = "s-" + marker,
            City = "Nowhere",
            CountryCode = "AL",
            Currency = "EUR",
            Latitude = lat,
            Longitude = lng,
            IsActive = true,
            IsPublished = true,
        });
        Artist artist = new() { StudioId = studioId, UserId = Guid.NewGuid(), FirstName = marker, LastName = "Artist", Email = $"{Guid.NewGuid():N}@a.test", IsActive = true };
        artist.SetSlug("a-" + marker);
        ctx.Artists.Add(artist);
        await ctx.SaveChangesAsync();
        ctx.PortfolioImages.Add(new PortfolioImage { ArtistId = artist.Id, StudioId = studioId, ImageUrl = marker + "-1.jpg" });
        ctx.PortfolioImages.Add(new PortfolioImage { ArtistId = artist.Id, StudioId = studioId, ImageUrl = marker + "-2.jpg" });
        await ctx.SaveChangesAsync();

        return new Seeded(studioId, "s-" + marker, "a-" + marker, marker, lat, lng);
    }

    private async Task<bool> ReadListedAsync(Guid studioId)
    {
        await using AppDbContext ctx = fixture.CreateDbContext(Guid.Empty);
        return await ctx.Studios.AsNoTracking().Where(st => st.Id == studioId).Select(st => st.ListedOnDiscover).SingleAsync();
    }

    /// <summary>Where the seeded studio shows up right now, read through the real handlers and MySQL.</summary>
    private async Task<Surfaces> SurfacesAsync(Seeded s)
    {
        await using AppDbContext ctx = fixture.CreateDbContext(Guid.Empty);

        List<NearbyStudioResponse> nearby = await new GetNearbyStudiosHandler(ctx).Handle(new GetNearbyStudiosQuery(s.Lat, s.Lng, 5), default);
        List<StudioMapItemResponse> map = await new GetStudioMapHandler(ctx).Handle(new GetStudioMapQuery(), default);

        IConnectionMultiplexer redis = Substitute.For<IConnectionMultiplexer>();
        IDatabase redisDb = Substitute.For<IDatabase>();
        redis.GetDatabase(Arg.Any<int>(), Arg.Any<object?>()).Returns(redisDb);
        redisDb.StringGetAsync(Arg.Any<RedisKey[]>(), Arg.Any<CommandFlags>()).Returns(Task.FromResult(new RedisValue[100]));
        List<PortfolioImageResponse> feed = (await new GetPortfolioFeedHandler(ctx, redis)
            .Handle(new GetPortfolioFeedQuery(null, null, 50, 1, Search: s.Marker), default)).Items;

        List<string> sitemap = (await new GetSitemapUrlsHandler(ctx).Handle(new GetSitemapUrlsQuery(), default)).Select(u => u.Path).ToList();

        return new Surfaces(
            Nearby: nearby.Any(n => n.StudioId == s.StudioId),
            Map: map.Any(m => m.Id == s.StudioId),
            FeedImages: feed.Count(f => f.ArtistSlug == s.ArtistSlug),
            SitemapStudio: sitemap.Contains("/s/" + s.StudioSlug),
            SitemapArtist: sitemap.Contains("/artist/" + s.ArtistSlug));
    }

    private static Task<HttpResponseMessage> Put(HttpClient http, string token, object body)
    {
        HttpRequestMessage request = new(HttpMethod.Put, Url) { Content = JsonContent.Create(body) };
        request.Headers.Add("Authorization", $"Bearer {token}");
        return http.SendAsync(request);
    }

    /// <summary>The anonymous public endpoints (the crawler shells), as ExchangeRateEndpointTests hosts them.</summary>
    private async Task<IHost> BuildPublicHost()
    {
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
                    // Other public endpoints inject these; only their presence matters here.
                    services.AddSingleton(Substitute.For<IConnectionMultiplexer>());
                    services.AddSingleton(Substitute.For<IGeoIpService>());
                    services.AddSingleton(Substitute.For<IUserAgentParser>());
                    services.AddSingleton(TimeProvider.System);

                    services.AddDbContext<AppDbContext>(options =>
                        options.UseTestMySql(fixture.ConnectionString));
                    services.AddScoped<IAppDbContext>(sp => sp.GetRequiredService<AppDbContext>());

                    Assembly applicationAssembly = typeof(ValidationBehavior<,>).Assembly;
                    services.AddMediatR(cfg => cfg.RegisterServicesFromAssembly(applicationAssembly));
                    services.AddValidatorsFromAssembly(applicationAssembly);
                    services.AddTransient(typeof(IPipelineBehavior<,>), typeof(ValidationBehavior<,>));

                    services.AddAuthentication();
                    services.AddAuthorization();
                });
                webBuilder.Configure(app =>
                {
                    app.UseMiddleware<ExceptionMiddleware>();
                    app.UseRouting();
                    app.UseAuthentication();
                    app.UseAuthorization();
                    app.UseEndpoints(endpoints => endpoints.MapPublicEndpoints());
                });
            });

        return await builder.StartAsync();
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
                    app.UseEndpoints(endpoints => endpoints.MapStudioEndpoints());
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
