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

// REDESIGN-INK P2: GET /api/v1/public/search/suggestions through the real endpoint, validator and MySQL. Anonymous on
// purpose (architecture.md "AllowAnonymous Exceptions"): no Authorization header is ever sent. Every test searches for
// a marker of its own, so nothing else in the shared test database can match.
[Collection("Database")]
public class SearchSuggestionsEndpointTests(DatabaseFixture fixture)
{
    private const string Url = "/api/v1/public/search/suggestions";

    [Fact]
    public async Task A_listed_artist_is_suggested_with_public_fields_only()
    {
        string marker = NewMarker();
        await SeedStudioAsync(marker, "Ink " + marker, "Durrës", artists: [("Ana", marker, ["fineline", "blackwork"])]);
        using IHost host = await BuildHost();
        using HttpClient http = host.GetTestServer().CreateClient();

        HttpResponseMessage response = await http.GetAsync($"{Url}?q={marker}");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>();
        body.EnumerateObject().Select(p => p.Name).Should().Equal("artists");
        JsonElement artist = body.GetProperty("artists").EnumerateArray().Should().ContainSingle().Subject;
        // Exactly the fields the public artist page shows: no id, no email, no user or studio id.
        artist.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo("name", "slug", "studioName", "city", "specializations");
        artist.GetProperty("name").GetString().Should().Be($"Ana {marker}");
        artist.GetProperty("slug").GetString().Should().Be($"a-{marker}-0");
        artist.GetProperty("studioName").GetString().Should().Be("Ink " + marker);
        artist.GetProperty("city").GetString().Should().Be("Durrës");
        artist.GetProperty("specializations").EnumerateArray().Select(s => s.GetString()).Should().Equal("fineline", "blackwork");
    }

    [Fact]
    public async Task Every_word_must_match_and_accents_are_ignored()
    {
        string marker = NewMarker();
        await SeedStudioAsync(marker, "Ink " + marker, "Tiranë", artists:
        [
            ("Çela", marker, ["japanese"]),
            ("Bora", marker, ["realism"]),
        ]);
        using IHost host = await BuildHost();
        using HttpClient http = host.GetTestServer().CreateClient();

        (await NamesAsync(http, $"cela {marker}")).Should().Equal($"Çela {marker}");
        (await NamesAsync(http, $"{marker} JAPANESE")).Should().Equal($"Çela {marker}");
        (await NamesAsync(http, $"{marker} realism")).Should().Equal($"Bora {marker}");
        (await NamesAsync(http, $"{marker} watercolor")).Should().BeEmpty();
    }

    [Fact]
    public async Task Unlisted_unpublished_inactive_studios_and_deleted_or_slugless_artists_are_never_suggested()
    {
        string marker = NewMarker();
        await SeedStudioAsync(marker, "Listed", "Vlorë", artists: [("Listed", marker, [])]);
        await SeedStudioAsync(marker, "Unlisted", "Vlorë", artists: [("Unlisted", marker, [])], listedOnDiscover: false);
        await SeedStudioAsync(marker, "Unpublished", "Vlorë", artists: [("Unpublished", marker, [])], isPublished: false);
        await SeedStudioAsync(marker, "Inactive", "Vlorë", artists: [("Inactive", marker, [])], isActive: false);
        await SeedStudioAsync(marker, "Gone", "Vlorë", artists: [("Deleted", marker, [])], artistDeleted: true);
        await SeedStudioAsync(marker, "Slugless", "Vlorë", artists: [("Slugless", marker, [])], artistSlug: false);
        using IHost host = await BuildHost();
        using HttpClient http = host.GetTestServer().CreateClient();

        (await NamesAsync(http, marker)).Should().Equal($"Listed {marker}");
    }

    [Fact]
    public async Task At_most_five_artists_come_back_in_name_order()
    {
        string marker = NewMarker();
        string[] firstNames = ["Gjon", "Arta", "Fatos", "Besa", "Hana", "Dita", "Erion"];
        await SeedStudioAsync(marker, "Many", "Fier", artists:
            firstNames.Select(n => (n, marker, new List<string>())).ToList());
        using IHost host = await BuildHost();
        using HttpClient http = host.GetTestServer().CreateClient();

        (await NamesAsync(http, marker)).Should().Equal(
            $"Arta {marker}", $"Besa {marker}", $"Dita {marker}", $"Erion {marker}", $"Fatos {marker}");
    }

    [Theory]
    [InlineData("?q=t")]
    [InlineData("?q=%20%20t%20%20")]
    [InlineData("?q=")]
    [InlineData("")]
    public async Task Fewer_than_two_characters_or_no_q_is_the_validation_error(string query)
    {
        using IHost host = await BuildHost();
        using HttpClient http = host.GetTestServer().CreateClient();

        HttpResponseMessage response = await http.GetAsync(Url + query);

        // The API's one answer for a FluentValidation failure (ExceptionMiddleware).
        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
    }

    [Fact]
    public async Task Sixty_one_characters_is_the_validation_error_and_the_answer_never_repeats_the_text()
    {
        string text = "zq" + new string('x', 59);
        using IHost host = await BuildHost();
        using HttpClient http = host.GetTestServer().CreateClient();

        HttpResponseMessage response = await http.GetAsync($"{Url}?q={text}");

        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await response.Content.ReadAsStringAsync()).Should().NotContain("zqxxx");
    }

    // ── Helpers ───────────────────────────────────────────────────────────────────────────────────────────

    private static string NewMarker() => "q" + Guid.NewGuid().ToString("N")[..11];

    private static async Task<List<string>> NamesAsync(HttpClient http, string q)
    {
        HttpResponseMessage response = await http.GetAsync($"{Url}?q={Uri.EscapeDataString(q)}");
        response.StatusCode.Should().Be(HttpStatusCode.OK, q);
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("artists").EnumerateArray().Select(a => a.GetProperty("name").GetString()!).ToList();
    }

    private async Task SeedStudioAsync(
        string marker,
        string name,
        string city,
        List<(string First, string Last, List<string> Specializations)> artists,
        bool listedOnDiscover = true,
        bool isPublished = true,
        bool isActive = true,
        bool artistDeleted = false,
        bool artistSlug = true)
    {
        Guid studioId = Guid.NewGuid();
        string slug = "s-" + studioId.ToString("N")[..12];
        await using AppDbContext ctx = fixture.CreateDbContext(studioId);
        ctx.Studios.Add(new Studio
        {
            Id = studioId,
            Name = name,
            Slug = slug,
            City = city,
            CountryCode = "AL",
            Currency = "EUR",
            IsActive = isActive,
            IsPublished = isPublished,
            ListedOnDiscover = listedOnDiscover,
        });
        for (int i = 0; i < artists.Count; i++)
        {
            (string first, string last, List<string> specializations) = artists[i];
            Artist artist = new()
            {
                StudioId = studioId,
                UserId = Guid.NewGuid(),
                FirstName = first,
                LastName = last,
                Email = $"{Guid.NewGuid():N}@a.test",
                IsActive = true,
                Specializations = specializations,
                DeletedAt = artistDeleted ? DateTime.UtcNow : null,
            };
            if (artistSlug) artist.SetSlug(listedOnDiscover && isPublished && isActive && !artistDeleted
                ? $"a-{marker}-{i}"
                : $"a-{Guid.NewGuid():N}"[..20]);
            ctx.Artists.Add(artist);
        }
        await ctx.SaveChangesAsync();
    }

    /// <summary>The anonymous public endpoints, as StudioDiscoverListingEndpointTests hosts them.</summary>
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
