using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Threading.RateLimiting;
using FluentAssertions;
using FluentValidation;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NSubstitute;
using Pena_e_Arte.API.Endpoints;
using Pena_e_Arte.API.Extensions;
using Pena_e_Arte.API.Middleware;
using Pena_e_Arte.Application.Common.Behaviors;
using Pena_e_Arte.Application.Payments;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Infrastructure.Services;
using Pena_e_Arte.IntegrationTests.Infrastructure;

namespace Pena_e_Arte.IntegrationTests.Endpoints;

// C-3 (a): POST /api/v1/gift-cards is anonymous, and one pending gift card locks a studio's currency for good. While
// gift cards aren't sold online the server itself refuses, through the real route, MediatR + validators and a real
// MySQL DbContext. The studio is set up as in production: published, POK connected, card payments and saved cards on.
[Collection("Database")]
public class GiftCardPurchaseEndpointTests(DatabaseFixture fixture)
{
    private readonly IPaymentProvider _provider = Substitute.For<IPaymentProvider>();

    [Fact]
    public async Task Anonymous_purchase_answers_422_and_leaves_no_order_and_no_row()
    {
        (Guid studioId, string slug) = await SeedConnectedStudioAsync();
        _provider.Capabilities.Returns(new PaymentProviderCapabilities(
            SupportsAuthCapture: true, SupportsHoldExpiry: true, SupportedCurrencies: ["ALL", "EUR"],
            Environment: "production", SavedCardsEnabled: true));
        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();

        HttpResponseMessage response = await client.PostAsJsonAsync("/api/v1/gift-cards",
            new PurchaseGiftCardRequest(slug, 50m, "buyer@example.com", null));

        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        // The message holds an apostrophe, which System.Text.Json escapes, so read the JSON instead of its text.
        ErrorBody? body = await response.Content.ReadFromJsonAsync<ErrorBody>();
        body!.Message.Should().Be(GiftCardAndPackageSalesGuard.NotOnSaleMessage);
        await _provider.DidNotReceive().CreatePaymentHoldAsync(Arg.Any<PaymentHoldRequest>(), Arg.Any<CancellationToken>());
        await using AppDbContext db = fixture.CreateDbContext(studioId);
        (await db.GiftCards.IgnoreQueryFilters().AnyAsync(g => g.StudioId == studioId)).Should().BeFalse();
    }

    private sealed record ErrorBody(string Message);

    private async Task<(Guid StudioId, string Slug)> SeedConnectedStudioAsync()
    {
        Guid studioId = Guid.NewGuid();
        string slug = $"studio-{studioId:N}";
        await using AppDbContext ctx = fixture.CreateDbContext(Guid.Empty);
        ctx.Studios.Add(new Studio
        {
            Id = studioId,
            Name = "Test Studio",
            Slug = slug,
            CountryCode = "AL",
            Currency = "EUR",
            IsActive = true,
            IsPublished = true,
            PokMerchantId = "merchant-test",
        });
        await ctx.SaveChangesAsync();
        return (studioId, slug);
    }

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
                    services.AddLogging();
                    services.AddHttpContextAccessor();
                    services.AddScoped<ICurrentTenant, CurrentTenantService>();
                    services.AddScoped<ICurrentUser, CurrentUserService>();
                    services.AddSingleton(Substitute.For<IPlanLimitService>());
                    services.AddSingleton(_provider);
                    services.AddSingleton(Substitute.For<IReferenceAmountSnapshotter>());

                    services.AddDbContext<AppDbContext>(options => options.UseTestMySql(fixture.ConnectionString));
                    services.AddScoped<IAppDbContext>(sp => sp.GetRequiredService<AppDbContext>());

                    Assembly applicationAssembly = typeof(ValidationBehavior<,>).Assembly;
                    services.AddMediatR(cfg => cfg.RegisterServicesFromAssembly(applicationAssembly));
                    services.AddValidatorsFromAssembly(applicationAssembly);
                    services.AddTransient(typeof(IPipelineBehavior<,>), typeof(ValidationBehavior<,>));

                    // The real policies need Redis; this test is about the refusal, so they are no-ops here.
                    services.AddRateLimiter(o =>
                    {
                        o.AddPolicy("public-booking", _ => RateLimitPartition.GetNoLimiter("test"));
                        o.AddPolicy("public-read", _ => RateLimitPartition.GetNoLimiter("test"));
                    });

                    services.AddAuthentication();
                    services.AddApiAuthorization();
                });
                webBuilder.Configure(app =>
                {
                    app.UseMiddleware<ExceptionMiddleware>();
                    app.UseRouting();
                    app.UseAuthentication();
                    app.UseRateLimiter();
                    app.UseAuthorization();
                    app.UseEndpoints(endpoints => endpoints.MapGiftCardEndpoints());
                });
            });

        return await builder.StartAsync();
    }
}
