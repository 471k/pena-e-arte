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
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Pena_e_Arte.API.Endpoints;
using Pena_e_Arte.API.Middleware;
using Pena_e_Arte.Application.Auth.Commands;
using Pena_e_Arte.Application.Auth.Queries;
using Pena_e_Arte.Application.Common.Behaviors;
using Pena_e_Arte.Application.Notifications;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Application.Public.EmailPreferences;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Infrastructure.Services;
using Pena_e_Arte.Infrastructure.Services.Marketing;
using Pena_e_Arte.IntegrationTests.Infrastructure;

namespace Pena_e_Arte.IntegrationTests.Endpoints;

/// <summary>
/// OPT2: the signed email-preferences link and the RFC 8058 one-click unsubscribe, over HTTP against real MySQL with
/// the real tenant filter, the real token signer, validation and ExceptionMiddleware. All three endpoints are
/// anonymous on purpose (architecture.md "AllowAnonymous Exceptions"): no Authorization header is ever sent here.
/// </summary>
[Collection("Database")]
public class EmailPreferenceLinkEndpointTests(DatabaseFixture fixture)
{
    private const string JwtKey = "integration-test-jwt-signing-key-32-bytes-or-more!!";
    private static readonly DateTimeOffset Now = new(2026, 12, 9, 12, 0, 0, TimeSpan.Zero);

    private readonly TestClock _clock = new(Now);

    // ── The page: read ────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Read_ValidLink_ReturnsTheStudioNameAndTheThreeSwitches_AndNothingElse()
    {
        (Guid studioId, string studioName) = await SeedStudio();
        Client client = await SeedClient(studioId, marketingOptIn: true);
        using IHost host = await BuildHost();
        using HttpClient http = host.GetTestServer().CreateClient();

        HttpResponseMessage response = await http.PostAsJsonAsync(
            "/api/v1/public/email-preferences/read", new EmailPreferencesLinkRequest(Issue(client.Id, studioId)));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        string raw = await response.Content.ReadAsStringAsync();
        raw.Should().NotContain(client.Email).And.NotContain(client.FirstName).And.NotContain(client.Id.ToString());
        using JsonDocument json = JsonDocument.Parse(raw);
        json.RootElement.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo(
            "status", "studioName", "automaticReminderEmails", "studioReminderEmails", "campaignEmails");
        EmailPreferencesByLinkResponse? body = JsonSerializer.Deserialize<EmailPreferencesByLinkResponse>(raw, JsonOptions);
        body.Should().Be(new EmailPreferencesByLinkResponse(
            EmailPreferencesLinkStates.Active, studioName, true, true, true));
    }

    [Fact]
    public async Task Read_ExpiredLink_ReturnsTheStudioNameOnly()
    {
        (Guid studioId, string studioName) = await SeedStudio();
        Client client = await SeedClient(studioId, marketingOptIn: true);
        string token = Issue(client.Id, studioId);
        _clock.UtcNow = Now.AddDays(91);
        using IHost host = await BuildHost();
        using HttpClient http = host.GetTestServer().CreateClient();

        HttpResponseMessage response = await http.PostAsJsonAsync(
            "/api/v1/public/email-preferences/read", new EmailPreferencesLinkRequest(token));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        EmailPreferencesByLinkResponse? body = await response.Content.ReadFromJsonAsync<EmailPreferencesByLinkResponse>();
        body.Should().Be(new EmailPreferencesByLinkResponse(
            EmailPreferencesLinkStates.Expired, studioName, null, null, null));
    }

    [Fact]
    public async Task Read_AnyCharacterOfTheTokenChanged_Is400()
    {
        (Guid studioId, _) = await SeedStudio();
        Client client = await SeedClient(studioId, marketingOptIn: true);
        string token = Issue(client.Id, studioId);
        using IHost host = await BuildHost();
        using HttpClient http = host.GetTestServer().CreateClient();

        for (int i = 0; i < token.Length; i++)
        {
            char replacement = token[i] == 'A' ? 'B' : 'A';
            string tampered = string.Concat(token.AsSpan(0, i), replacement.ToString(), token.AsSpan(i + 1));

            HttpResponseMessage response = await http.PostAsJsonAsync(
                "/api/v1/public/email-preferences/read", new EmailPreferencesLinkRequest(tampered));

            response.StatusCode.Should().Be(HttpStatusCode.BadRequest, "character {0} was changed", i);
        }
    }

    // ── The page: save ────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Save_ClientWithAnAccount_StoresWhereTheSignedInSheetAndTheReminderJobsReadIt()
    {
        (Guid studioId, _) = await SeedStudio();
        Guid userId = Guid.NewGuid();
        Client client = await SeedClient(studioId, marketingOptIn: true, userId: userId);
        using IHost host = await BuildHost();
        using HttpClient http = host.GetTestServer().CreateClient();

        HttpResponseMessage response = await http.PutAsJsonAsync("/api/v1/public/email-preferences",
            new UpdateEmailPreferencesByLinkRequest(Issue(client.Id, studioId), false, true, false));

        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
        await using AppDbContext db = fixture.CreateDbContext(studioId);
        List<ClientNotificationPreference> rows = await db.ClientNotificationPreferences
            .Where(p => p.StudioId == studioId).ToListAsync();
        rows.Should().HaveCount(2).And.OnlyContain(p => p.UserId == userId && p.Channel == NotificationChannel.Email);
        (await ClientReminderEmails.IsOnAsync(db, userId, client.Id, studioId, NotificationType.AppointmentReminder, default))
            .Should().BeFalse();
        (await ClientReminderEmails.IsOnAsync(db, userId, client.Id, studioId, NotificationType.ManualReminder, default))
            .Should().BeTrue();
        (await db.Clients.SingleAsync(c => c.Id == client.Id)).MarketingOptIn.Should().BeFalse();
    }

    [Fact]
    public async Task Save_ClientWithNoAccount_StoresUnderTheClientId_AndTheReadShowsIt()
    {
        (Guid studioId, string studioName) = await SeedStudio();
        Client client = await SeedClient(studioId, marketingOptIn: false);
        string token = Issue(client.Id, studioId);
        using IHost host = await BuildHost();
        using HttpClient http = host.GetTestServer().CreateClient();

        (await http.PutAsJsonAsync("/api/v1/public/email-preferences",
            new UpdateEmailPreferencesByLinkRequest(token, true, false, true))).StatusCode.Should().Be(HttpStatusCode.NoContent);

        await using (AppDbContext db = fixture.CreateDbContext(studioId))
        {
            (await ClientReminderEmails.IsOnAsync(db, null, client.Id, studioId, NotificationType.ManualReminder, default))
                .Should().BeFalse();
            (await db.ClientNotificationPreferences.Where(p => p.StudioId == studioId).ToListAsync())
                .Should().OnlyContain(p => p.UserId == client.Id);
        }

        // Saving again updates the same two rows rather than adding more.
        (await http.PutAsJsonAsync("/api/v1/public/email-preferences",
            new UpdateEmailPreferencesByLinkRequest(token, true, false, true))).StatusCode.Should().Be(HttpStatusCode.NoContent);
        EmailPreferencesByLinkResponse? read = await (await http.PostAsJsonAsync(
                "/api/v1/public/email-preferences/read", new EmailPreferencesLinkRequest(token)))
            .Content.ReadFromJsonAsync<EmailPreferencesByLinkResponse>();
        read.Should().Be(new EmailPreferencesByLinkResponse(EmailPreferencesLinkStates.Active, studioName, true, false, true));
        await using AppDbContext verify = fixture.CreateDbContext(studioId);
        (await verify.ClientNotificationPreferences.CountAsync(p => p.StudioId == studioId)).Should().Be(2);
    }

    [Fact]
    public async Task Save_ExpiredLink_Is410_AndChangesNothing()
    {
        (Guid studioId, _) = await SeedStudio();
        Client client = await SeedClient(studioId, marketingOptIn: true);
        string token = Issue(client.Id, studioId);
        _clock.UtcNow = Now.AddDays(90);
        using IHost host = await BuildHost();
        using HttpClient http = host.GetTestServer().CreateClient();

        HttpResponseMessage response = await http.PutAsJsonAsync("/api/v1/public/email-preferences",
            new UpdateEmailPreferencesByLinkRequest(token, false, false, false));

        response.StatusCode.Should().Be(HttpStatusCode.Gone);
        (await response.Content.ReadAsStringAsync()).Should().Contain("PREFERENCE_LINK_EXPIRED");
        await AssertUntouched(studioId, client.Id, client.Id);
    }

    [Fact]
    public async Task LinkForClientA_CannotTouchClientB_OrClientAAtAnotherStudio()
    {
        (Guid studioId, _) = await SeedStudio();
        (Guid otherStudioId, _) = await SeedStudio();
        Guid userA = Guid.NewGuid();
        Client clientA = await SeedClient(studioId, marketingOptIn: true, userId: userA);
        Client clientB = await SeedClient(studioId, marketingOptIn: true);
        Client clientAElsewhere = await SeedClient(otherStudioId, marketingOptIn: true, userId: userA);
        using IHost host = await BuildHost();
        using HttpClient http = host.GetTestServer().CreateClient();

        (await http.PutAsJsonAsync("/api/v1/public/email-preferences",
                new UpdateEmailPreferencesByLinkRequest(Issue(clientA.Id, studioId), false, false, false)))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        await AssertUntouched(studioId, clientB.Id, clientB.Id);
        await AssertUntouched(otherStudioId, clientAElsewhere.Id, userA);

        // A correctly signed token that pairs client A with the other studio reaches nobody: the tenant filter reads
        // the other studio's clients only.
        string mismatched = Issue(clientA.Id, otherStudioId);
        (await http.PutAsJsonAsync("/api/v1/public/email-preferences",
                new UpdateEmailPreferencesByLinkRequest(mismatched, false, false, false)))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await http.PostAsync($"/api/v1/public/unsubscribe/{mismatched}", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        await AssertUntouched(otherStudioId, clientAElsewhere.Id, userA);
    }

    // ── OPT3: the signed-in sheet and the link show the same thing ───────────────────────────────────

    [Fact]
    public async Task SignedInSheet_ShowsWhatTheLinkSet_AndTheLinkShowsWhatTheSheetSet()
    {
        (Guid studioId, string studioName) = await SeedStudio();
        Guid userId = Guid.NewGuid();
        Client client = await SeedClient(studioId, marketingOptIn: true, userId: userId);
        // A reminder row the client set by link before they had an account, under their client id.
        await using (AppDbContext seed = fixture.CreateDbContext(Guid.Empty))
        {
            seed.ClientNotificationPreferences.Add(new ClientNotificationPreference
            {
                UserId = client.Id,
                StudioId = studioId,
                Type = NotificationType.ManualReminder,
                Channel = NotificationChannel.Email,
                IsEnabled = false,
                UpdatedAt = Now.UtcDateTime.AddDays(-1),
            });
            await seed.SaveChangesAsync();
        }
        using IHost host = await BuildHost();
        using HttpClient http = host.GetTestServer().CreateClient();

        // 1. By link: automatic reminders off, campaigns off.
        (await http.PutAsJsonAsync("/api/v1/public/email-preferences",
                new UpdateEmailPreferencesByLinkRequest(Issue(client.Id, studioId), false, false, false)))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        // 2. Signed in, with another studio as the active tenant: the sheet shows the same.
        ClientNotificationPreferencesResponse sheet = await ReadSheet(userId, studioId);
        sheet.CampaignEmails.Should().BeFalse();
        sheet.Preferences.Single(p => p.Type == nameof(NotificationType.AppointmentReminder)).IsEnabled.Should().BeFalse();
        sheet.Preferences.Single(p => p.Type == nameof(NotificationType.ManualReminder)).IsEnabled.Should().BeFalse();

        // 3. Signed in, the client turns everything back on: the link page shows that.
        _clock.UtcNow = Now.AddMinutes(5);
        await SaveSheet(userId, studioId, on: true);
        HttpResponseMessage read = await http.PostAsJsonAsync(
            "/api/v1/public/email-preferences/read", new EmailPreferencesLinkRequest(Issue(client.Id, studioId)));
        (await read.Content.ReadFromJsonAsync<EmailPreferencesByLinkResponse>()).Should().Be(
            new EmailPreferencesByLinkResponse(EmailPreferencesLinkStates.Active, studioName, true, true, true));
    }

    [Fact]
    public async Task SignedInSheet_AfterAOneClickUnsubscribe_ShowsCampaignsOff()
    {
        (Guid studioId, _) = await SeedStudio();
        Guid userId = Guid.NewGuid();
        Client client = await SeedClient(studioId, marketingOptIn: true, userId: userId);
        using IHost host = await BuildHost();
        using HttpClient http = host.GetTestServer().CreateClient();

        (await http.PostAsync($"/api/v1/public/unsubscribe/{Issue(client.Id, studioId)}", null))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        (await ReadSheet(userId, studioId)).CampaignEmails.Should().BeFalse();
    }

    private static (IIdentityService Identity, ICurrentUser User) SignedIn(Guid userId, Guid studioId)
    {
        IIdentityService identity = Substitute.For<IIdentityService>();
        identity.GetTenantIdsAsync(userId, Arg.Any<CancellationToken>()).Returns((IReadOnlyList<Guid>)new List<Guid> { studioId });
        ICurrentUser user = Substitute.For<ICurrentUser>();
        user.UserId.Returns(userId);
        user.Role.Returns("client");
        return (identity, user);
    }

    private async Task<ClientNotificationPreferencesResponse> ReadSheet(Guid userId, Guid studioId)
    {
        (IIdentityService identity, ICurrentUser user) = SignedIn(userId, studioId);
        CurrentTenantService tenant = new();
        tenant.SetTenant(Guid.NewGuid()); // the client's active tenant is another studio
        await using AppDbContext db = fixture.CreateDbContext(tenant);
        return await new GetClientStudioNotificationPreferencesHandler(db, identity, user, tenant)
            .Handle(new GetClientStudioNotificationPreferencesQuery(studioId), default);
    }

    private async Task SaveSheet(Guid userId, Guid studioId, bool on)
    {
        (IIdentityService identity, ICurrentUser user) = SignedIn(userId, studioId);
        CurrentTenantService tenant = new();
        tenant.SetTenant(Guid.NewGuid());
        await using AppDbContext db = fixture.CreateDbContext(tenant);
        List<NotificationPreferenceItem> items =
        [
            new(nameof(NotificationType.AppointmentReminder), nameof(NotificationChannel.Email), on),
            new(nameof(NotificationType.ManualReminder), nameof(NotificationChannel.Email), on),
        ];
        await new UpdateClientStudioNotificationPreferencesHandler(
                db, identity, user, tenant, _clock, NullLogger<UpdateClientStudioNotificationPreferencesHandler>.Instance)
            .Handle(new UpdateClientStudioNotificationPreferencesCommand(studioId, items, on), default);
    }

    // ── One-click unsubscribe ─────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task OneClick_Twice_SameState_BothSucceedWithAnEmptyBody()
    {
        (Guid studioId, _) = await SeedStudio();
        Client client = await SeedClient(studioId, marketingOptIn: true);
        string token = Issue(client.Id, studioId);
        using IHost host = await BuildHost();
        using HttpClient http = host.GetTestServer().CreateClient();

        for (int attempt = 1; attempt <= 2; attempt++)
        {
            // What a mailbox provider sends (RFC 8058 section 3.2).
            using FormUrlEncodedContent form = new([new KeyValuePair<string, string>("List-Unsubscribe", "One-Click")]);
            HttpResponseMessage response = await http.PostAsync($"/api/v1/public/unsubscribe/{token}", form);

            response.StatusCode.Should().Be(HttpStatusCode.OK, "attempt {0}", attempt);
            (await response.Content.ReadAsByteArrayAsync()).Should().BeEmpty("attempt {0}", attempt);
            await using AppDbContext db = fixture.CreateDbContext(studioId);
            (await db.Clients.SingleAsync(c => c.Id == client.Id)).MarketingOptIn.Should().BeFalse("attempt {0}", attempt);
        }
    }

    [Fact]
    public async Task OneClick_ExpiredLink_StillTurnsCampaignsOff()
    {
        (Guid studioId, _) = await SeedStudio();
        Client client = await SeedClient(studioId, marketingOptIn: true);
        string token = Issue(client.Id, studioId);
        _clock.UtcNow = Now.AddDays(200);
        using IHost host = await BuildHost();
        using HttpClient http = host.GetTestServer().CreateClient();

        (await http.PostAsync($"/api/v1/public/unsubscribe/{token}", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        await using AppDbContext db = fixture.CreateDbContext(studioId);
        (await db.Clients.SingleAsync(c => c.Id == client.Id)).MarketingOptIn.Should().BeFalse();
    }

    [Fact]
    public async Task OneClick_TamperedLink_Is400_AndChangesNothing()
    {
        (Guid studioId, _) = await SeedStudio();
        Client client = await SeedClient(studioId, marketingOptIn: true);
        string token = Issue(client.Id, studioId);
        string tampered = (token[^1] == 'A' ? token[..^1] + "B" : token[..^1] + "A");
        using IHost host = await BuildHost();
        using HttpClient http = host.GetTestServer().CreateClient();

        HttpResponseMessage response = await http.PostAsync($"/api/v1/public/unsubscribe/{tampered}", null);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        await AssertUntouched(studioId, client.Id, client.Id);
    }

    // ── Logs ──────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Logs_NameTheClientAndStudioByIdOnly()
    {
        (Guid studioId, string studioName) = await SeedStudio();
        Client client = await SeedClient(studioId, marketingOptIn: true);
        IClientPreferenceLinkTokens tokens = Tokens();
        ListLogger<UpdateEmailPreferencesByLinkHandler> updateLog = new();
        ListLogger<OneClickUnsubscribeHandler> oneClickLog = new();

        CurrentTenantService tenant = new();
        await using (AppDbContext db = fixture.CreateDbContext(tenant))
        {
            await new UpdateEmailPreferencesByLinkHandler(db, tenant, tokens, _clock, updateLog)
                .Handle(new UpdateEmailPreferencesByLinkCommand(tokens.Issue(client.Id, studioId), false, false, true), default);
            await new OneClickUnsubscribeHandler(db, tenant, tokens, _clock, oneClickLog)
                .Handle(new OneClickUnsubscribeCommand(tokens.Issue(client.Id, studioId)), default);
        }

        List<string> messages = updateLog.Entries.Select(e => e.Message)
            .Concat(oneClickLog.Entries.Select(e => e.Message)).ToList();
        messages.Should().NotBeEmpty();
        messages.Should().OnlyContain(m => m.Contains(client.Id.ToString()) && m.Contains(studioId.ToString()));
        messages.Should().NotContain(m =>
            m.Contains(client.Email) || m.Contains(client.FirstName) || m.Contains(client.LastName) || m.Contains(studioName));
    }

    // ── Helpers ───────────────────────────────────────────────────────────────────────────────────────

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private ClientPreferenceLinkTokens Tokens() =>
        new(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Jwt:SecretKey"] = JwtKey })
            .Build(), _clock);

    private string Issue(Guid clientId, Guid studioId) => Tokens().Issue(clientId, studioId);

    private async Task AssertUntouched(Guid studioId, Guid clientId, Guid preferenceOwnerId)
    {
        await using AppDbContext db = fixture.CreateDbContext(studioId);
        (await db.Clients.SingleAsync(c => c.Id == clientId)).MarketingOptIn.Should().BeTrue();
        (await db.ClientNotificationPreferences.AnyAsync(p => p.StudioId == studioId && p.UserId == preferenceOwnerId))
            .Should().BeFalse();
    }

    private async Task<(Guid Id, string Name)> SeedStudio()
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        Studio studio = new()
        {
            Name = $"Prefs Studio {Guid.NewGuid():N}"[..24],
            Slug = ("prefs-" + Guid.NewGuid().ToString("N"))[..20],
            City = "Tirana",
            OwnerEmail = $"prefs{Guid.NewGuid():N}@test.com",
            IsActive = true,
            TrialExpiresAt = DateTime.UtcNow.AddDays(14),
        };
        db.Studios.Add(studio);
        await db.SaveChangesAsync();
        return (studio.Id, studio.Name);
    }

    private async Task<Client> SeedClient(Guid studioId, bool marketingOptIn, Guid? userId = null)
    {
        await using AppDbContext db = fixture.CreateDbContext(studioId);
        Client client = new()
        {
            StudioId = studioId,
            UserId = userId,
            FirstName = "Prefname",
            LastName = "Lastname",
            Email = $"{Guid.NewGuid():N}@client.test",
            MarketingOptIn = marketingOptIn,
        };
        db.Clients.Add(client);
        await db.SaveChangesAsync();
        return client;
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
                    services.AddScoped<ICurrentTenant, CurrentTenantService>();
                    services.AddDbContext<AppDbContext>(options => options.UseTestMySql(fixture.ConnectionString));
                    services.AddScoped<IAppDbContext>(sp => sp.GetRequiredService<AppDbContext>());
                    services.AddSingleton<TimeProvider>(_clock);
                    services.AddSingleton<IClientPreferenceLinkTokens>(Tokens());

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
                    app.UseEndpoints(endpoints => endpoints.MapEmailPreferenceLinkEndpoints());
                });
            });

        return await builder.StartAsync();
    }
}
