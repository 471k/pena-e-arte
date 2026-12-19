using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using FluentAssertions;
using FluentValidation;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NSubstitute;
using Pena_e_Arte.API.Endpoints;
using Pena_e_Arte.API.Middleware;
using Pena_e_Arte.Application.Common.Behaviors;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Infrastructure.Services;
using Pena_e_Arte.IntegrationTests.Infrastructure;
using StackExchange.Redis;

namespace Pena_e_Arte.IntegrationTests.Endpoints;

// DISCOVER-FIXES D6: GET /api/v1/public/portfolio/feed through the real endpoint, validator and MySQL. No Authorization
// header is ever sent. Every test uses a style of its own, so nothing else in the shared test database can match.
[Collection("Database")]
public class PortfolioFeedEndpointTests(DatabaseFixture fixture)
{
    private const string Url = "/api/v1/public/portfolio/feed";
    private static readonly DateTime Day = new(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task The_body_is_still_an_array_and_the_header_has_the_total_of_every_page()
    {
        string style = NewStyle();
        await SeedAsync(style, 41.33, 19.82, hours: [0, 1, 2]);
        using IHost host = await BuildHost();
        using HttpClient http = host.GetTestServer().CreateClient();

        (List<string> first, string total) = await FeedAsync(http, $"?style={style}&pageSize=2");
        (List<string> second, string secondTotal) = await FeedAsync(http, $"?style={style}&pageSize=2&page=2");
        (List<string> pastEnd, string pastEndTotal) = await FeedAsync(http, $"?style={style}&pageSize=2&page=9");

        first.Should().Equal("2.jpg", "1.jpg");
        second.Should().Equal("0.jpg");
        pastEnd.Should().BeEmpty();
        new[] { total, secondTotal, pastEndTotal }.Should().Equal("3", "3", "3");
    }

    [Fact]
    public async Task An_inactive_studios_images_are_neither_sent_nor_counted()
    {
        string style = NewStyle();
        await SeedAsync(style, 41.33, 19.82, hours: [0, 1]);
        await SeedAsync(style, 41.33, 19.82, hours: [10, 11], isActive: false);
        using IHost host = await BuildHost();
        using HttpClient http = host.GetTestServer().CreateClient();

        (List<string> urls, string total) = await FeedAsync(http, $"?style={style}&pageSize=2");

        urls.Should().Equal("1.jpg", "0.jpg");
        total.Should().Be("2");
    }

    [Fact]
    public async Task Nearest_orders_by_studio_distance_then_newest_and_newest_by_upload()
    {
        string style = NewStyle();
        await SeedAsync(style, 41.32, 19.45, hours: [8, 9]); // Durrës
        await SeedAsync(style, 41.33, 19.82, hours: [0, 1]); // Tirana
        using IHost host = await BuildHost();
        using HttpClient http = host.GetTestServer().CreateClient();
        string near = $"?style={style}&lat=41.33&lng=19.82&radiusKm=50&pageSize=3";

        (List<string> nearest, string total) = await FeedAsync(http, near + "&sort=nearest");
        (List<string> nearestSecond, _) = await FeedAsync(http, near + "&sort=nearest&page=2");
        (List<string> newest, _) = await FeedAsync(http, near + "&sort=newest");

        nearest.Should().Equal("1.jpg", "0.jpg", "9.jpg");
        nearestSecond.Should().Equal("8.jpg");
        newest.Should().Equal("9.jpg", "8.jpg", "1.jpg");
        total.Should().Be("4");
    }

    [Theory]
    [InlineData("?sort=nearest")]
    [InlineData("?sort=nearest&lat=41.33")]
    [InlineData("?sort=sideways")]
    public async Task A_sort_that_cant_be_done_is_the_validation_error(string query)
    {
        using IHost host = await BuildHost();
        using HttpClient http = host.GetTestServer().CreateClient();

        HttpResponseMessage response = await http.GetAsync(Url + query);

        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await response.Content.ReadAsStringAsync()).Should().NotContain("sideways");
    }

    [Theory]
    [InlineData("20000", HttpStatusCode.OK)]
    [InlineData("20001", HttpStatusCode.BadRequest)]
    [InlineData("0", HttpStatusCode.BadRequest)]
    public async Task The_nearby_list_takes_anywhere_and_nothing_wider(string radiusKm, HttpStatusCode expected)
    {
        using IHost host = await BuildHost();
        using HttpClient http = host.GetTestServer().CreateClient();

        HttpResponseMessage response = await http.GetAsync($"/api/v1/public/studios/nearby?lat=41.33&lng=19.82&radiusKm={radiusKm}");

        response.StatusCode.Should().Be(expected);
    }

    [Fact]
    public async Task Anywhere_reaches_a_studio_beyond_500_km()
    {
        // About 1,100 km from the visitor, so 500 km leaves it out.
        string style = NewStyle();
        await SeedAsync(style, 0, 170, hours: []);
        using IHost host = await BuildHost();
        using HttpClient http = host.GetTestServer().CreateClient();

        // The middle of the Pacific: no other test seeds a studio there, so the 40 nearest include this one.
        List<JsonElement> anywhere = await http.GetFromJsonAsync<List<JsonElement>>(
            "/api/v1/public/studios/nearby?lat=0&lng=180&radiusKm=20000") ?? [];
        List<JsonElement> within500 = await http.GetFromJsonAsync<List<JsonElement>>(
            "/api/v1/public/studios/nearby?lat=0&lng=180&radiusKm=500") ?? [];

        anywhere.Select(s => s.GetProperty("name").GetString()).Should().Contain("Ink " + style);
        within500.Select(s => s.GetProperty("name").GetString()).Should().NotContain("Ink " + style);
    }

    // ── Helpers ───────────────────────────────────────────────────────────────────────────────────────────

    private static string NewStyle() => "s" + Guid.NewGuid().ToString("N")[..15];

    private static async Task<(List<string> Urls, string Total)> FeedAsync(HttpClient http, string query)
    {
        HttpResponseMessage response = await http.GetAsync(Url + query);
        response.StatusCode.Should().Be(HttpStatusCode.OK, query);
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>();
        body.ValueKind.Should().Be(JsonValueKind.Array);
        return (body.EnumerateArray().Select(i => i.GetProperty("imageUrl").GetString()!).ToList(),
            response.Headers.GetValues("X-Total-Count").Single());
    }

    /// <summary>One studio with one artist and one image per hour after <see cref="Day"/>, named after its hour.</summary>
    private async Task SeedAsync(string style, double lat, double lng, int[] hours, bool isActive = true)
    {
        Guid studioId = Guid.NewGuid();
        await using AppDbContext ctx = fixture.CreateDbContext(studioId);
        ctx.Studios.Add(new Studio
        {
            Id = studioId,
            Name = "Ink " + style,
            Slug = "s-" + studioId.ToString("N")[..12],
            City = "Tirana",
            CountryCode = "AL",
            Currency = "EUR",
            Latitude = lat,
            Longitude = lng,
            IsActive = isActive,
            IsPublished = true,
            ListedOnDiscover = true,
        });
        Artist artist = new()
        {
            StudioId = studioId,
            UserId = Guid.NewGuid(),
            FirstName = "Ana",
            LastName = style,
            Email = $"{Guid.NewGuid():N}@a.test",
            IsActive = true,
        };
        artist.SetSlug($"a-{Guid.NewGuid():N}"[..20]);
        ctx.Artists.Add(artist);
        foreach (int hour in hours)
        {
            ctx.PortfolioImages.Add(new PortfolioImage
            {
                StudioId = studioId,
                ArtistId = artist.Id,
                ImageUrl = $"{hour}.jpg",
                Style = style,
                CreatedAt = Day.AddHours(hour),
            });
        }
        await ctx.SaveChangesAsync();
    }

    /// <summary>The anonymous public endpoints, as SearchSuggestionsEndpointTests hosts them.</summary>
    private async Task<IHost> BuildHost()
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
}
