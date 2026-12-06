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
using Pena_e_Arte.Application.Common.Behaviors;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Application.Reports.OwnerMonthly;
using Pena_e_Arte.Infrastructure.Services;
using Pena_e_Arte.IntegrationTests.Infrastructure;

namespace Pena_e_Arte.IntegrationTests.Endpoints;

// W6: the owner's monthly summaries and the admin re-run through the real pipeline (policies, tenant middleware and
// filters, validators, the audit behaviour) on real MySQL (the migration, the unique studio+month index).
[Collection("Database")]
public class OwnerMonthlyReportEndpointTests(DatabaseFixture fixture)
{
    private const string SigningKeyValue = "owner-monthly-report-endpoint-test-key-32b!!";

    [Theory]
    [InlineData("GET", "/api/v1/reports/monthly-summaries")]
    [InlineData("POST", "/api/v1/platform/reports/owner-monthly/2026-11/rerun")]
    public async Task Without_a_token_both_endpoints_return_401(string method, string path)
    {
        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();

        HttpResponseMessage response = await client.SendAsync(new HttpRequestMessage(new HttpMethod(method), path));

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task An_artist_cannot_read_the_summaries_and_an_owner_cannot_rerun()
    {
        Guid studioId = await SeedStudioAsync();
        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();

        HttpResponseMessage artist = await client.SendAsync(WithToken("GET", "/api/v1/reports/monthly-summaries", BuildToken("artist", studioId)));
        HttpResponseMessage owner = await client.SendAsync(
            WithToken("POST", "/api/v1/platform/reports/owner-monthly/2026-11/rerun", BuildToken("owner", studioId)));

        artist.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        owner.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task An_owner_reads_only_their_own_studios_summaries_newest_first()
    {
        Guid mine = await SeedStudioAsync();
        Guid other = await SeedStudioAsync();
        await using (AppDbContext db = fixture.CreateDbContext(Guid.Empty))
        {
            db.OwnerMonthlyReports.Add(Report(mine, new DateOnly(2026, 10, 1), kept: 1));
            db.OwnerMonthlyReports.Add(Report(mine, new DateOnly(2026, 11, 1), kept: 2));
            db.OwnerMonthlyReports.Add(Report(other, new DateOnly(2026, 11, 1), kept: 9));
            await db.SaveChangesAsync();
        }

        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();
        HttpResponseMessage response = await client.SendAsync(WithToken("GET", "/api/v1/reports/monthly-summaries", BuildToken("owner", mine)));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        List<OwnerMonthlySummaryResponse> rows = (await response.Content.ReadFromJsonAsync<List<OwnerMonthlySummaryResponse>>())!;
        rows.Select(r => r.Month).Should().Equal("2026-11", "2026-10");
        rows.Select(r => r.DepositsKeptCount).Should().Equal(2, 1);
    }

    [Fact]
    public async Task The_same_studio_and_month_cannot_be_stored_twice()
    {
        Guid studioId = await SeedStudioAsync();
        await using (AppDbContext db = fixture.CreateDbContext(Guid.Empty))
        {
            db.OwnerMonthlyReports.Add(Report(studioId, new DateOnly(2026, 11, 1), kept: 1));
            await db.SaveChangesAsync();
        }

        await using AppDbContext second = fixture.CreateDbContext(Guid.Empty);
        second.OwnerMonthlyReports.Add(Report(studioId, new DateOnly(2026, 11, 1), kept: 1));
        Func<Task> act = () => second.SaveChangesAsync();

        await act.Should().ThrowAsync<DbUpdateException>();
    }

    [Fact]
    public async Task An_admin_rerun_validates_the_month_stores_the_numbers_is_idempotent_and_is_audited()
    {
        DateOnly month = OwnerMonthlyReportGenerator.PreviousMonth(DateTime.UtcNow);
        Guid studioId = await SeedStudioAsync();
        await SeedForfeitedAppointmentAsync(studioId, month);

        using IHost host = await BuildHost();
        using HttpClient client = host.GetTestServer().CreateClient();
        string admin = BuildToken("admin", null);
        string path = $"/api/v1/platform/reports/owner-monthly/{month:yyyy-MM}/rerun";

        HttpResponseMessage invalid = await client.SendAsync(WithToken("POST", "/api/v1/platform/reports/owner-monthly/2026-13/rerun", admin));
        invalid.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        HttpResponseMessage first = await client.SendAsync(WithToken("POST", path, admin));
        HttpResponseMessage second = await client.SendAsync(WithToken("POST", path, admin));
        first.StatusCode.Should().Be(HttpStatusCode.OK);
        second.StatusCode.Should().Be(HttpStatusCode.OK);

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        List<OwnerMonthlyReport> stored = await db.OwnerMonthlyReports.IgnoreQueryFilters()
            .Where(r => r.StudioId == studioId).ToListAsync();
        stored.Should().ContainSingle();
        stored[0].Month.Should().Be(month);
        stored[0].DepositsKeptCount.Should().Be(1);
        stored[0].DepositsKeptAmount.Should().Be(40m);
        stored[0].EmailedAt.Should().BeNull(); // a re-run never emails

        List<AuditLogEntry> audits = await db.AuditLogEntries
            .Where(a => a.Action == "Platform.OwnerMonthlyReportsRerun")
            .OrderByDescending(a => a.CreatedAt)
            .Take(2)
            .ToListAsync();
        audits.Should().HaveCount(2);
        audits.Should().OnlyContain(a => a.TargetType == "Platform" && a.TargetId == Guid.Empty && a.StudioId == null);
        using System.Text.Json.JsonDocument latest = System.Text.Json.JsonDocument.Parse(audits[0].Metadata);
        latest.RootElement.GetProperty("month").GetString().Should().Be(month.ToString("yyyy-MM"));
        latest.RootElement.GetProperty("created").GetInt32().Should().Be(0);
    }

    private static OwnerMonthlyReport Report(Guid studioId, DateOnly month, int kept) => new()
    {
        StudioId = studioId,
        Month = month,
        DepositsKeptCount = kept,
        DepositsKeptAmount = kept * 10m,
        Currency = "EUR",
        GeneratedAt = DateTime.UtcNow,
    };

    private async Task<Guid> SeedStudioAsync()
    {
        Guid studioId = Guid.NewGuid();
        await using AppDbContext db = fixture.CreateDbContext(studioId);
        db.Studios.Add(new Studio
        {
            Id = studioId,
            Name = $"Monthly {studioId:N}"[..20],
            Slug = $"monthly-{studioId:N}"[..28],
            Currency = "EUR",
            IsActive = true,
            TrialExpiresAt = DateTime.UtcNow.AddDays(30),
            CreatedAt = DateTime.UtcNow.AddYears(-1),
        });
        await db.SaveChangesAsync();
        return studioId;
    }

    private async Task SeedForfeitedAppointmentAsync(Guid studioId, DateOnly month)
    {
        await using AppDbContext db = fixture.CreateDbContext(studioId);
        Client client = new() { StudioId = studioId, FirstName = "A", LastName = "B", Email = $"{Guid.NewGuid():N}@example.test" };
        db.Clients.Add(client);
        DateTime date = new(month.Year, month.Month, 10, 10, 0, 0, DateTimeKind.Utc);
        Appointment appointment = new()
        {
            StudioId = studioId,
            ClientId = client.Id,
            Date = date,
            EndDate = date.AddHours(1),
            DurationMinutes = 60,
            Status = AppointmentStatus.NoShow,
            DepositStatus = DepositStatus.Forfeited,
            DepositAmount = 40m,
        };
        db.Appointments.Add(appointment);
        db.Payments.Add(new Payment
        {
            StudioId = studioId,
            AppointmentId = appointment.Id,
            ClientId = client.Id,
            Amount = 40m,
            Status = PaymentStatus.Paid,
            Currency = "EUR",
            Provider = "Cash",
            PaidAt = date.AddDays(-2),
        });
        await db.SaveChangesAsync();
    }

    private static HttpRequestMessage WithToken(string method, string path, string token)
    {
        HttpRequestMessage request = new(new HttpMethod(method), path);
        request.Headers.Add("Authorization", $"Bearer {token}");
        return request;
    }

    private async Task<IHost> BuildHost()
    {
        ISubscriptionAccessService subscriptions = Substitute.For<ISubscriptionAccessService>();
        subscriptions.IsStudioActiveAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(true);
        subscriptions.GetSnapshotAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(new SubscriptionSnapshot(SubscriptionStatus.Active, null, DateTime.MinValue));
        IPlanLimitService planLimits = Substitute.For<IPlanLimitService>();
        IIdentityService identity = Substitute.For<IIdentityService>();
        INotificationService notifications = Substitute.For<INotificationService>();
        INotificationPreferenceService prefs = Substitute.For<INotificationPreferenceService>();
        IAppSettings settings = Substitute.For<IAppSettings>();
        settings.BaseUrl.Returns("https://app.example.test");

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
                    services.AddSingleton(identity);
                    services.AddSingleton(notifications);
                    services.AddSingleton(prefs);
                    services.AddSingleton(settings);
                    services.AddSingleton(TimeProvider.System);
                    services.AddScoped<OwnerMonthlyReportGenerator>();

                    services.AddDbContext<AppDbContext>(options =>
                        options.UseMySql(fixture.ConnectionString, DatabaseServerVersion.MySql));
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
                        endpoints.MapPlatformEndpoints();
                        endpoints.MapReportEndpoints();
                    });
                });
            });

        return await builder.StartAsync();
    }

    private static string BuildToken(string role, Guid? tenantId)
    {
        List<Claim> claims =
        [
            new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString()),
            new Claim(ClaimTypes.Role, role),
        ];
        if (tenantId is Guid id)
            claims.Add(new Claim("tenant_id", id.ToString()));
        return new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
            issuer: "iss", audience: "aud", claims: claims,
            expires: DateTime.UtcNow.AddMinutes(5),
            signingCredentials: new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(SigningKeyValue)),
                SecurityAlgorithms.HmacSha256)));
    }
}
