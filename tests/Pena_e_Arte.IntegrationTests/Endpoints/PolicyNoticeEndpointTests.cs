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
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Tokens;
using NSubstitute;
using Pena_e_Arte.API.Endpoints;
using Pena_e_Arte.API.Extensions;
using Pena_e_Arte.API.Middleware;
using Pena_e_Arte.Application.Common.Behaviors;
using Pena_e_Arte.Application.Legal;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Infrastructure.Services;
using Pena_e_Arte.Infrastructure.Services.Legal;
using Pena_e_Arte.IntegrationTests.Infrastructure;

namespace Pena_e_Arte.IntegrationTests.Endpoints;

/// <summary>
/// PRIVACY-NOTICE §5.5 to §5.7 through the real pipeline: every signed-in person sees and closes their own notice, whatever
/// the state of their studio, and only the admin reads the counts.
/// </summary>
[Collection("Database")]
public class PolicyNoticeEndpointTests(DatabaseFixture fixture)
{
    private const string SigningKeyValue = "policy-notice-endpoint-test-key-32-bytes!!";
    private const string Mine = "/api/v1/policy-notice";
    private const string Dismiss = "/api/v1/policy-notice/dismiss";
    private const string Progress = "/api/v1/platform/policy-notices";
    private const string SendAgain = "/api/v1/platform/policy-notices/send-again";
    private const string OtherRoute = "/api/v1/other";
    private const string FarDate = "2099-01-20";

    public enum Problem { None, Suspended, Expired, PastDue, NoSubscription, ReadOnlyGrace }

    [Theory]
    [InlineData(Problem.None)]
    [InlineData(Problem.Suspended)]
    [InlineData(Problem.Expired)]
    [InlineData(Problem.PastDue)]
    [InlineData(Problem.NoSubscription)]
    [InlineData(Problem.ReadOnlyGrace)]
    public async Task WhateverTheStudiosPlan_ItsPeopleSeeTheNotice_AndCanCloseIt(Problem problem)
    {
        using IHost host = await BuildHostAsync(problem);
        using HttpClient client = Client(host, Guid.NewGuid(), Guid.NewGuid(), "client");

        PolicyNoticeResponse? notice = await client.GetFromJsonAsync<PolicyNoticeResponse>(Mine);
        notice.Should().Be(new PolicyNoticeResponse(PolicyNotices.Key, new DateOnly(2099, 1, 20), PolicyNotices.InApp(new DateOnly(2099, 1, 20))));

        (await client.PostAsJsonAsync(Dismiss, new DismissPolicyNoticeRequest(notice!.Key))).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await client.GetAsync(Mine)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        HttpStatusCode elsewhere = (await client.PostAsync(OtherRoute, null)).StatusCode;
        elsewhere.Should().Be(problem switch
        {
            Problem.None => HttpStatusCode.OK,
            Problem.Suspended => HttpStatusCode.Forbidden,
            _ => HttpStatusCode.PaymentRequired,
        });
    }

    [Theory]
    [InlineData("client")]
    [InlineData("artist")]
    [InlineData("owner")]
    [InlineData("admin")]
    public async Task AllFourRoles_HaveIt_WithOrWithoutAStudio(string role)
    {
        using IHost host = await BuildHostAsync();
        using HttpClient client = Client(host, studioId: null, Guid.NewGuid(), role);

        (await client.GetAsync(Mine)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await client.PostAsJsonAsync(Dismiss, new DismissPolicyNoticeRequest(PolicyNotices.Key))).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await client.GetAsync(Mine)).StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task ClosingMine_LeavesEverybodyElses_InTheSameStudioToo()
    {
        Guid studioId = Guid.NewGuid();
        using IHost host = await BuildHostAsync();
        using HttpClient mine = Client(host, studioId, Guid.NewGuid(), "owner");
        using HttpClient theirs = Client(host, studioId, Guid.NewGuid(), "owner");

        (await mine.PostAsJsonAsync(Dismiss, new DismissPolicyNoticeRequest(PolicyNotices.Key))).EnsureSuccessStatusCode();

        (await mine.GetAsync(Mine)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await theirs.GetAsync(Mine)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task ClosingItOnOneDevice_ClosesItOnAnother()
    {
        Guid person = Guid.NewGuid();
        using IHost host = await BuildHostAsync();
        using HttpClient phone = Client(host, Guid.NewGuid(), person, "client");
        using HttpClient computer = Client(host, Guid.NewGuid(), person, "client");

        (await phone.PostAsJsonAsync(Dismiss, new DismissPolicyNoticeRequest(PolicyNotices.Key))).EnsureSuccessStatusCode();

        (await computer.GetAsync(Mine)).StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task SwitchedOff_ThereIsNone_ForAnyone()
    {
        using IHost host = await BuildHostAsync(date: null);
        using HttpClient client = Client(host, Guid.NewGuid(), Guid.NewGuid(), "owner");

        (await client.GetAsync(Mine)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await client.PostAsJsonAsync(Dismiss, new DismissPolicyNoticeRequest(PolicyNotices.Key))).StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task AnotherKey_IsRefused()
    {
        using IHost host = await BuildHostAsync();
        using HttpClient client = Client(host, Guid.NewGuid(), Guid.NewGuid(), "owner");

        (await client.PostAsJsonAsync(Dismiss, new DismissPolicyNoticeRequest("made-up"))).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await client.PostAsJsonAsync(Dismiss, new { })).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
    }

    [Fact]
    public async Task SignedOut_Is401_AndTheCountsAreForTheAdminOnly()
    {
        using IHost host = await BuildHostAsync(date: null);
        using HttpClient nobody = host.GetTestServer().CreateClient();
        (await nobody.GetAsync(Mine)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await nobody.PostAsJsonAsync(Dismiss, new DismissPolicyNoticeRequest(PolicyNotices.Key))).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await nobody.GetAsync(Progress)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        foreach (string role in new[] { "client", "artist", "owner" })
        {
            using HttpClient someone = Client(host, Guid.NewGuid(), Guid.NewGuid(), role);
            (await someone.GetAsync(Progress)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }

        using HttpClient admin = Client(host, studioId: null, Guid.NewGuid(), "admin");
        PolicyNoticeProgressResponse? counts = await admin.GetFromJsonAsync<PolicyNoticeProgressResponse>(Progress);
        counts.Should().Match<PolicyNoticeProgressResponse>(c => c.State == "Off" && c.OpenAccounts == 2 && c.EffectiveDate == null);
    }

    // NOTICE-SEND-AGAIN
    [Fact]
    public async Task SendAgain_IsForTheAdminOnly_AndGivesUsedUpAccountsTheirTriesBack()
    {
        Guid person = Guid.NewGuid();
        using IHost host = await BuildHostAsync(emails: true, openAccounts: [person]);
        await using (AsyncServiceScope scope = host.Services.CreateAsyncScope())
        {
            AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            PolicyNoticeReceipt receipt = PolicyNoticeReceipt.Create(PolicyNotices.Key, person, needsEmail: true, DateTime.UtcNow.AddDays(-1));
            for (int i = 0; i < PolicyNoticeReceipt.MaxAttempts; i++) receipt.StartSending(DateTime.UtcNow.AddHours(-2));
            receipt.MarkFailed(DateTime.UtcNow.AddHours(-2));
            db.PolicyNoticeReceipts.Add(receipt);
            await db.SaveChangesAsync();
        }

        using HttpClient nobody = host.GetTestServer().CreateClient();
        (await nobody.PostAsync(SendAgain, null)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        foreach (string role in new[] { "client", "artist", "owner" })
        {
            using HttpClient someone = Client(host, Guid.NewGuid(), Guid.NewGuid(), role);
            (await someone.PostAsync(SendAgain, null)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }

        using HttpClient admin = Client(host, studioId: null, Guid.NewGuid(), "admin");
        (await admin.GetFromJsonAsync<PolicyNoticeProgressResponse>(Progress))!.GivenUp.Should().Be(1);
        HttpResponseMessage first = await admin.PostAsync(SendAgain, null);
        first.StatusCode.Should().Be(HttpStatusCode.OK);
        (await first.Content.ReadFromJsonAsync<PolicyNoticeSentAgainResponse>()).Should().Be(new PolicyNoticeSentAgainResponse(1));
        (await admin.GetFromJsonAsync<PolicyNoticeProgressResponse>(Progress))!.GivenUp.Should().Be(0);
        (await (await admin.PostAsync(SendAgain, null)).Content.ReadFromJsonAsync<PolicyNoticeSentAgainResponse>())
            .Should().Be(new PolicyNoticeSentAgainResponse(0));
    }

    [Fact]
    public async Task SendAgain_WhileTheNoticeIsOff_IsRefusedWithASentence()
    {
        using IHost host = await BuildHostAsync(date: null);
        using HttpClient admin = Client(host, studioId: null, Guid.NewGuid(), "admin");

        HttpResponseMessage answer = await admin.PostAsync(SendAgain, null);

        answer.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await answer.Content.ReadAsStringAsync()).Should().MatchRegex(@"The notice isn('|\\u0027)t switched on\.");
    }

    private static HttpClient Client(IHost host, Guid? studioId, Guid userId, string role)
    {
        HttpClient client = host.GetTestServer().CreateClient();
        client.DefaultRequestHeaders.Add("Authorization", $"Bearer {BuildToken(studioId, userId, role)}");
        return client;
    }

    private static ISubscriptionAccessService SubscriptionWith(Problem problem)
    {
        ISubscriptionAccessService subscriptions = Substitute.For<ISubscriptionAccessService>();
        subscriptions.IsStudioActiveAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(problem != Problem.Suspended);
        SubscriptionSnapshot? snapshot = problem switch
        {
            Problem.None => new SubscriptionSnapshot(SubscriptionStatus.Active, null, DateTime.MaxValue),
            Problem.Expired => new SubscriptionSnapshot(SubscriptionStatus.Cancelled, null, DateTime.MinValue),
            Problem.PastDue => new SubscriptionSnapshot(SubscriptionStatus.PastDue, null, DateTime.MinValue),
            Problem.ReadOnlyGrace => new SubscriptionSnapshot(SubscriptionStatus.GracePeriod, null, DateTime.MaxValue),
            _ => null,
        };
        subscriptions.GetSnapshotAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(snapshot);
        return subscriptions;
    }

    private async Task<IHost> BuildHostAsync(
        Problem problem = Problem.None, string? date = FarDate, bool emails = false, Guid[]? openAccounts = null)
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["PolicyNotice:EffectiveDate"] = date,
                ["PolicyNotice:EmailsEnabled"] = emails.ToString(),
            }).Build();
        IIdentityService identity = Substitute.For<IIdentityService>();
        identity.GetOpenAccountIdsAsync(Arg.Any<CancellationToken>()).Returns(openAccounts ?? [Guid.NewGuid(), Guid.NewGuid()]);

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
                    services.AddSingleton(TimeProvider.System);
                    services.AddScoped<ICurrentTenant, CurrentTenantService>();
                    services.AddScoped<ICurrentUser, CurrentUserService>();
                    services.AddSingleton(identity);
                    services.AddSingleton(SubscriptionWith(problem));
                    services.AddPolicyNotice(configuration);

                    services.AddDbContext<AppDbContext>(options => options.UseTestMySql(fixture.ConnectionString));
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
                        endpoints.MapPolicyNoticeEndpoints();
                        endpoints.MapPlatformEndpoints();
                        endpoints.MapPost(OtherRoute, () => Results.Ok()).RequireAuthorization("ClientAndAbove");
                    });
                });
            });

        return await builder.StartAsync();
    }

    private static string BuildToken(Guid? tenantId, Guid userId, string role) =>
        new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
            issuer: "iss", audience: "aud",
            claims:
            [
                new Claim(ClaimTypes.NameIdentifier, userId.ToString()),
                new Claim(ClaimTypes.Role, role),
                .. tenantId is null ? Array.Empty<Claim>() : [new Claim("tenant_id", tenantId.Value.ToString())],
            ],
            expires: DateTime.UtcNow.AddMinutes(5),
            signingCredentials: new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(SigningKeyValue)),
                SecurityAlgorithms.HmacSha256)));
}
