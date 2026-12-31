using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Pena_e_Arte.Application.Clients.Commands;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Jobs;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Infrastructure.Services;

namespace Pena_e_Arte.IntegrationTests.Infrastructure;

// End-to-end account-erasure behaviour against a real IdentityService/UserManager (same MySQL DB as
// the fixture): erasure disables login immediately, and the retention hard-purge physically removes
// the ClientProfile health data, anonymizes the Client PII, and deletes the Identity login.
[Collection("Database")]
public class AccountErasureIntegrationTests(DatabaseFixture fixture)
{
    private static readonly IConfiguration Config = new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Jwt:SecretKey"] = "test-secret-key-must-be-at-least-32-chars!",
            ["Jwt:Admin"] = "test-admin",
            ["Jwt:Audience"] = "test-audience",
            ["Jwt:AccessTokenExpiryMinutes"] = "15",
        })
        .Build();

    [Fact]
    public async Task Erasure_DisablesLoginImmediately()
    {
        UserManager<IdentityUser> um = await BuildUserManagerAsync();
        IdentityService identity = TestIdentity.Create(um, Config, fixture);
        Guid tenantId = Guid.NewGuid();

        string email = UniqueEmail();
        (bool created, Guid userId, _) = await identity.CreateUserAsync(email, "Password1!", "client", tenantId);
        created.Should().BeTrue();

        (Guid clientId, _, _) = await SeedClientAsync(tenantId, userId, email);

        // Login works before erasure.
        (bool okBefore, _, _, _, _) = await identity.LoginAsync(email, "Password1!");
        okBefore.Should().BeTrue();

        // Erase (client self-service path).
        await using (AppDbContext db = fixture.CreateDbContext(tenantId))
        {
            RequestMyDataErasureHandler handler = new(db, new StubCurrentUser(userId, "client"), identity,
                Pena_e_Arte.Tests.Shared.FakeStorage.Create(), NullLogger<RequestMyDataErasureHandler>.Instance);
            await handler.Handle(new RequestMyDataErasureCommand(), default);
        }

        // Login is now blocked.
        (bool okAfter, _, _, string? err, _) = await identity.LoginAsync(email, "Password1!");
        okAfter.Should().BeFalse(because: "the account was erased and its login disabled");
        err.Should().Be("Invalid credentials.");

        // The Client is marked for anonymization but its PII is not yet scrubbed (grace window).
        await using AppDbContext verify = fixture.CreateDbContext(tenantId);
        Client client = await verify.Clients.IgnoreQueryFilters().FirstAsync(c => c.Id == clientId);
        client.ErasureRequestedAt.Should().NotBeNull();
    }

    [Fact]
    public async Task HardPurge_AfterGrace_RemovesProfile_AnonymizesClient_DeletesLogin()
    {
        UserManager<IdentityUser> um = await BuildUserManagerAsync();
        IdentityService identity = TestIdentity.Create(um, Config, fixture);
        Guid tenantId = Guid.NewGuid();

        string email = UniqueEmail();
        (bool created, Guid userId, _) = await identity.CreateUserAsync(email, "Password1!", "client", tenantId);
        created.Should().BeTrue();

        (Guid clientId, Guid profileClientId, _) = await SeedClientAsync(tenantId, userId, email);

        // Erase, then simulate the grace window having elapsed.
        await using (AppDbContext db = fixture.CreateDbContext(tenantId))
        {
            RequestMyDataErasureHandler handler = new(db, new StubCurrentUser(userId, "client"), identity,
                Pena_e_Arte.Tests.Shared.FakeStorage.Create(), NullLogger<RequestMyDataErasureHandler>.Instance);
            await handler.Handle(new RequestMyDataErasureCommand(), default);
        }
        await using (AppDbContext backdate = fixture.CreateDbContext(tenantId))
        {
            Client c = await backdate.Clients.IgnoreQueryFilters().FirstAsync(x => x.Id == clientId);
            c.ErasureRequestedAt = DateTime.UtcNow.AddDays(-40);
            ClientProfile p = await backdate.ClientProfiles.IgnoreQueryFilters().FirstAsync(x => x.ClientId == clientId);
            p.DeletedAt = DateTime.UtcNow.AddDays(-40);
            await backdate.SaveChangesAsync();
        }

        // Run the retention job with a REAL IdentityService so it deletes the login.
        await using (AppDbContext db = fixture.CreateDbContext(tenantId))
        {
            RetentionOptions opts = new() { ConsentForms = 730, BodyMaps = 100_000, GracePeriodBeforeHardPurge = 30 };
            RetentionPurgeJob job = new(db, Substitute.For<IR2Service>(), identity, Options.Create(opts),
                NullLogger<RetentionPurgeJob>.Instance, TimeProvider.System);
            await job.RunAsync();
        }

        await using AppDbContext verify = fixture.CreateDbContext(tenantId);

        // ClientProfile (health data) physically gone.
        bool profileExists = await verify.ClientProfiles.IgnoreQueryFilters().AnyAsync(p => p.ClientId == profileClientId);
        profileExists.Should().BeFalse(because: "health data must be physically purged after the grace window");

        // Client row remains (FK-referenced) but PII is anonymized and the login link is cleared.
        Client client = await verify.Clients.IgnoreQueryFilters().FirstAsync(c => c.Id == clientId);
        client.FirstName.Should().Be("Deleted");
        client.LastName.Should().Be("User");
        client.Email.Should().StartWith("deleted-");
        client.Phone.Should().BeNull();
        client.UserId.Should().BeNull();
        client.ErasureRequestedAt.Should().BeNull();

        // Identity login is deleted.
        IdentityUser? user = await um.FindByEmailAsync(email);
        user.Should().BeNull(because: "the Identity login is deleted at hard-purge");
    }

    // EXPORT-WITHOUT-STUDIO: an account that belongs to no studio goes at once, with everything in it.
    [Fact]
    public async Task WithoutAStudio_EverythingOfThePersonGoes_AndNothingOfAnybodyElse()
    {
        UserManager<IdentityUser> um = await BuildUserManagerAsync();
        IdentityService identity = TestIdentity.Create(um, Config, fixture);
        string myEmail = UniqueEmail();
        (_, Guid me, _) = await identity.CreateUserAsync(myEmail, "Password1!", "client", null);
        string theirEmail = UniqueEmail();
        (_, Guid other, _) = await identity.CreateUserAsync(theirEmail, "Password1!", "client", null);
        Dictionary<string, byte[]> files = [];
        Guid image = await SeedPortfolioImageAsync();
        await SeedEverythingAsync(me, image, files);
        await SeedEverythingAsync(other, image, files);
        (await identity.LoginAsync(myEmail, "Password1!")).Success.Should().BeTrue(); // so there is a session to end
        List<string> theirFiles = files.Keys.Where(k => k.Contains(other.ToString("N"))).ToList();
        IReadOnlyDictionary<string, int> theirsBefore = await CountAsync(other);
        theirsBefore.Values.Should().OnlyContain(n => n > 0, "the test must have something to lose in every table");

        RequestMyDataErasureCommand command = new();
        await using (AppDbContext db = fixture.CreateDbContext(Guid.Empty))
        {
            await new RequestMyDataErasureHandler(db, new StubCurrentUser(me, "client"), identity,
                Pena_e_Arte.Tests.Shared.FakeStorage.CreateHolding(files), NullLogger<RequestMyDataErasureHandler>.Instance)
                .Handle(command, default);
        }

        (await CountAsync(me)).Should().OnlyContain(table => table.Value == 0);
        (await CountAsync(other)).Should().BeEquivalentTo(theirsBefore);
        files.Keys.Should().BeEquivalentTo(theirFiles);
        await using AppDbContext verify = fixture.CreateDbContext(Guid.Empty);
        (await verify.UserSessions.CountAsync(s => s.UserId == me)).Should().Be(0);
        (await um.FindByEmailAsync(myEmail)).Should().BeNull();
        (await um.FindByEmailAsync(theirEmail)).Should().NotBeNull();
        command.AuditTargetId.Should().Be(me);
        // The visit still counts, and nothing says whose it was.
        (await verify.TrafficEvents.CountAsync(e => e.Path == $"/visit/{me:N}")).Should().Be(1);
    }

    // Who left their only studio reads the same page, but that studio still has records and its thirty days.
    [Fact]
    public async Task AfterLeavingTheOnlyStudio_TheOrdinaryErasureRuns_WithTheThirtyDays()
    {
        UserManager<IdentityUser> um = await BuildUserManagerAsync();
        IdentityService identity = TestIdentity.Create(um, Config, fixture);
        Guid studio = Guid.NewGuid();
        string email = UniqueEmail();
        (_, Guid me, _) = await identity.CreateUserAsync(email, "Password1!", "client", studio);
        (Guid clientId, _, _) = await SeedClientAsync(studio, me, email);
        await identity.RemoveTenantClaimAsync(me, studio, default);

        RequestMyDataErasureCommand command = new();
        await using (AppDbContext db = fixture.CreateDbContext(Guid.Empty))
        {
            await new RequestMyDataErasureHandler(db, new StubCurrentUser(me, "client"), identity,
                Pena_e_Arte.Tests.Shared.FakeStorage.Create(), NullLogger<RequestMyDataErasureHandler>.Instance)
                .Handle(command, default);
        }

        command.AuditTargetId.Should().Be(clientId);
        (await identity.LoginAsync(email, "Password1!")).Success.Should().BeFalse();
        (await um.FindByEmailAsync(email)).Should().NotBeNull(because: "the studio can still take the erasure back");
        await using AppDbContext verify = fixture.CreateDbContext(Guid.Empty);
        (await verify.Clients.IgnoreQueryFilters().SingleAsync(c => c.Id == clientId)).ErasureRequestedAt.Should().NotBeNull();
    }

    // The account is read before the files go, and the person can confirm their email in another tab meanwhile.
    [Fact]
    public async Task AnAccountThatChangedSinceItWasRead_IsDeletedAllTheSame_AndTheRequestCanStillSave()
    {
        UserManager<IdentityUser> elsewhere = await BuildUserManagerAsync();
        (_, Guid me, _) = await TestIdentity.Create(elsewhere, Config, fixture)
            .CreateUserAsync(UniqueEmail(), "Password1!", "client", null);

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty); // one for the whole request, as in the app
        using UserManager<IdentityUser> um = UserManagerOn(db);
        IdentityService identity = TestIdentity.Create(um, Config, fixture, db: db);
        (await um.FindByIdAsync(me.ToString())).Should().NotBeNull();
        IdentityUser same = (await elsewhere.FindByIdAsync(me.ToString()))!;
        (await elsewhere.ConfirmEmailAsync(same, await elsewhere.GenerateEmailConfirmationTokenAsync(same))).Succeeded.Should().BeTrue();

        await identity.DeleteUserAsync(me, default);

        db.NotificationSeenMarkers.Add(NotificationSeenMarker.Create(Guid.NewGuid(), Guid.Empty, DateTime.UtcNow));
        await db.Invoking(d => d.SaveChangesAsync()).Should().NotThrowAsync();
        await using AppDbContext verify = fixture.CreateDbContext(Guid.Empty);
        (await verify.Users.CountAsync(u => u.Id == me.ToString())).Should().Be(0);
        await identity.Invoking(i => i.DeleteUserAsync(me, default)).Should().NotThrowAsync("a second call finds nothing");
    }

    /// <summary>The rows this person has in every table that <c>AccountWithoutStudioErasure</c> empties.</summary>
    private async Task<IReadOnlyDictionary<string, int>> CountAsync(Guid user)
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        string pool = $"user:{user:N}";
        return new Dictionary<string, int>
        {
            ["drafts"] = await db.BookingDrafts.IgnoreQueryFilters().CountAsync(d => d.UserId == user),
            ["draft photos"] = await db.BookingDraftAttachments.IgnoreQueryFilters().CountAsync(a => a.ImageUrl.Contains(user.ToString("N"))),
            ["chats"] = await db.SupportConversations.CountAsync(c => c.UserId == user),
            ["chat messages"] = await db.SupportMessages.CountAsync(m => m.Text == $"chat of {user:N}"),
            ["chat pictures"] = await db.SupportScreenshots.CountAsync(s => s.UserId == user),
            ["requests"] = await db.FeedbackReports.CountAsync(r => r.SubmitterUserId == user),
            ["replies"] = await db.FeedbackMessages.CountAsync(m => m.AuthorUserId == user),
            ["monthly limit"] = await db.SupportQuotaUsages.CountAsync(q => q.PoolKey == pool),
            ["saved pictures"] = await db.SavedPortfolioImages.CountAsync(s => s.UserId == user),
            ["reviews"] = await db.Reviews.CountAsync(r => r.AuthorUserId == user),
            ["notification settings"] = await db.ClientNotificationPreferences.CountAsync(p => p.UserId == user),
            ["seen markers"] = await db.NotificationSeenMarkers.CountAsync(m => m.UserId == user),
            ["tours"] = await db.UserOnboardingStates.CountAsync(s => s.UserId == user),
            ["help searches"] = await db.HelpSearchLogs.IgnoreQueryFilters().CountAsync(l => l.UserId == user),
            ["visits with their id"] = await db.TrafficEvents.CountAsync(e => e.UserId == user),
            ["policy notice"] = await db.PolicyNoticeReceipts.CountAsync(r => r.UserId == user),
        };
    }

    private async Task SeedEverythingAsync(Guid user, Guid portfolioImage, Dictionary<string, byte[]> files)
    {
        DateTime now = DateTime.UtcNow;
        Guid studio = Guid.NewGuid();
        string NewFile(string folder)
        {
            string key = $"{folder}/{user:N}-{Guid.NewGuid():N}.jpg";
            files[key] = [1];
            return Pena_e_Arte.Tests.Shared.FakeStorage.PrivateRef(key);
        }

        await using AppDbContext db = fixture.CreateDbContext(studio);
        BookingDraft draft = new() { StudioId = studio, UserId = user, ExpiresAt = now.AddDays(1) };
        draft.Attachments.Add(new BookingDraftAttachment { StudioId = studio, ImageUrl = NewFile("appointments") });
        db.BookingDrafts.Add(draft);

        SupportConversation chat = SupportConversation.ForUser(user, null, ["client"], now);
        chat.Messages.Add(new SupportMessage
        {
            ConversationId = chat.Id,
            Number = 1,
            Sender = SupportMessage.FromPerson,
            Text = $"chat of {user:N}",
            CreatedAt = now,
            ExpiresAt = chat.ExpiresAt,
        });
        db.SupportConversations.Add(chat);
        db.SupportScreenshots.Add(SupportScreenshot.Create(user, null, NewFile("support-screenshots"), now));
        FeedbackReport request = FeedbackReport.CreateFromAssistant(user, "client", null, null, "Help", SupportCategory.Other,
            SupportRoute.PlatformAdmin, false, chat.Id, [NewFile("feedback")]);
        db.FeedbackReports.Add(request);
        db.FeedbackMessages.Add(FeedbackMessage.Create(request.Id, user, "client", "One more thing"));
        db.SupportQuotaUsages.Add(new SupportQuotaUsage { PoolKey = $"user:{user:N}", Period = "2026-12", Count = 3 });

        db.SavedPortfolioImages.Add(new SavedPortfolioImage { UserId = user, PortfolioImageId = portfolioImage });
        db.Reviews.Add(Review.ForPortfolioImage(portfolioImage, user, "Ana C.", 5, "Beautiful lines."));
        db.ClientNotificationPreferences.Add(new ClientNotificationPreference
        {
            UserId = user,
            StudioId = studio,
            Type = NotificationType.AppointmentReminder,
            Channel = NotificationChannel.Email,
            UpdatedAt = now,
        });
        db.NotificationSeenMarkers.Add(NotificationSeenMarker.Create(user, Guid.Empty, now));
        db.UserOnboardingStates.Add(UserOnboardingState.Create(user, "client"));
        db.HelpSearchLogs.Add(HelpSearchLog.Create(studio, user, "client", "deposit", 2));
        db.TrafficEvents.Add(TrafficEvent.Create(Guid.NewGuid(), user, "client", null, $"/visit/{user:N}",
            null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null));
        db.PolicyNoticeReceipts.Add(PolicyNoticeReceipt.Create("test-notice", user, needsEmail: false, now));
        await db.SaveChangesAsync();
    }

    private async Task<Guid> SeedPortfolioImageAsync()
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        Studio studio = new() { Name = "Test studio", Slug = $"test-{Guid.NewGuid():N}" };
        Artist artist = new() { StudioId = studio.Id, FirstName = "Test", LastName = "Artist", Email = UniqueEmail() };
        PortfolioImage image = new() { StudioId = studio.Id, ArtistId = artist.Id, ImageUrl = "https://cdn.test/portfolio/a.jpg" };
        db.AddRange(studio, artist, image);
        await db.SaveChangesAsync();
        return image.Id;
    }

    // ── Helpers ──────────────────────────────────────────────────────────────────

    private async Task<(Guid ClientId, Guid ProfileClientId, string Email)> SeedClientAsync(
        Guid tenantId, Guid userId, string email)
    {
        await using AppDbContext ctx = fixture.CreateDbContext(tenantId);
        Client client = new()
        {
            StudioId = tenantId,
            UserId = userId,
            FirstName = "Ana",
            LastName = "Costa",
            Email = email,
            Phone = "+355691234567",
        };
        ctx.Clients.Add(client);
        ctx.ClientProfiles.Add(new ClientProfile
        {
            StudioId = tenantId,
            ClientId = client.Id,
            MedicalNotes = "sensitive",
            Allergies = "latex",
        });
        await ctx.SaveChangesAsync();
        return (client.Id, client.Id, email);
    }

    private static UserManager<IdentityUser> UserManagerOn(AppDbContext db) => new(
        new Microsoft.AspNetCore.Identity.EntityFrameworkCore.UserStore<IdentityUser>(db), Options.Create(new IdentityOptions()),
        new PasswordHasher<IdentityUser>(), [], [], new UpperInvariantLookupNormalizer(), new IdentityErrorDescriber(), null!,
        NullLogger<UserManager<IdentityUser>>.Instance);

    private async Task<UserManager<IdentityUser>> BuildUserManagerAsync()
    {
        ServiceCollection services = new();
        services.AddDbContext<AppDbContext>(opts =>
            opts.UseTestMySql(fixture.ConnectionString));
        services.AddScoped<Microsoft.AspNetCore.Http.IHttpContextAccessor,
                           Microsoft.AspNetCore.Http.HttpContextAccessor>();
        services.AddScoped<ICurrentTenant, CurrentTenantService>();
        services.AddDataProtection();
        services.AddIdentityCore<IdentityUser>(options => options.Password.RequireNonAlphanumeric = false)
            .AddRoles<IdentityRole>()
            .AddEntityFrameworkStores<AppDbContext>()
            .AddDefaultTokenProviders();

        ServiceProvider sp = services.BuildServiceProvider();
        RoleManager<IdentityRole> roleManager = sp.GetRequiredService<RoleManager<IdentityRole>>();
        foreach (string role in new[] { "client", "artist", "owner", "admin" })
        {
            if (!await roleManager.RoleExistsAsync(role))
                await roleManager.CreateAsync(new IdentityRole(role));
        }
        return sp.GetRequiredService<UserManager<IdentityUser>>();
    }

    private static string UniqueEmail() => $"{Guid.NewGuid():N}@test.com";

    private sealed record StubCurrentUser(Guid UserId, string Role, string? Email = null) : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public bool IsImpersonating => false;
        public bool EmailConfirmed => true;
    }
}
