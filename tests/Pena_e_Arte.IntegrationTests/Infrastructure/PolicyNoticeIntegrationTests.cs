using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Pena_e_Arte.Application.Legal;
using Pena_e_Arte.Application.Legal.Commands;
using Pena_e_Arte.Application.Platform;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Infrastructure.Services;
using Pena_e_Arte.Infrastructure.Services.Legal;

namespace Pena_e_Arte.IntegrationTests.Infrastructure;

/// <summary>
/// PRIVACY-NOTICE on real MySQL: the unique index when two things write a person's row at once, which accounts are open,
/// what goes with a deleted account, and a run of the job.
/// </summary>
[Collection("Database")]
public class PolicyNoticeIntegrationTests(DatabaseFixture fixture)
{
    private const string Password = "Password1!";

    private static readonly IPolicyNoticeSettings On = new PolicyNoticeSettings(Options.Create(
        new PolicyNoticeOptions { EffectiveDate = "2099-01-20", EmailsEnabled = true, PlatformDailyCeiling = 0 }));

    private static readonly IConfiguration Config = new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Jwt:SecretKey"] = "test-secret-key-must-be-at-least-32-chars!",
            ["Jwt:Issuer"] = "test-issuer",
            ["Jwt:Audience"] = "test-audience",
            ["Jwt:AccessTokenExpiryMinutes"] = "15",
        })
        .Build();

    [Fact]
    public async Task ClosingItInTwoTabsAtOnce_LeavesOneClosedRow_AndNeitherFails()
    {
        Guid person = Guid.NewGuid();

        await Task.WhenAll(CloseAsync(person), CloseAsync(person), CloseAsync(person));

        (await RowsAsync(person)).Should().ContainSingle().Which.DismissedAt.Should().NotBeNull();
    }

    [Fact]
    public async Task ClosingIt_WhileTheJobWritesThePersonsRow_ClosesThatRow()
    {
        Guid person = Guid.NewGuid();
        JobIsFaster jobIsFaster = new(async () =>
        {
            await using AppDbContext job = fixture.CreateDbContext(Guid.Empty);
            job.PolicyNoticeReceipts.Add(PolicyNoticeReceipt.Create(PolicyNotices.Key, person, needsEmail: true, DateTime.UtcNow));
            await job.SaveChangesAsync();
        });
        await using AppDbContext db = new(
            new DbContextOptionsBuilder<AppDbContext>().UseTestMySql(fixture.ConnectionString).AddInterceptors(jobIsFaster).Options,
            new CurrentTenantService());

        await new DismissPolicyNoticeHandler(db, User(person), On, TimeProvider.System)
            .Handle(new DismissPolicyNoticeCommand(PolicyNotices.Key), default);

        PolicyNoticeReceipt row = (await RowsAsync(person)).Should().ContainSingle().Subject;
        row.DismissedAt.Should().NotBeNull("the row the job wrote was open, and the person closed the notice");
        row.EmailState.Should().Be(PolicyNoticeEmailState.Pending, "the email still goes out");
    }

    [Fact]
    public async Task OpenAccounts_AreTheOnesThatCanSignIn_AShortLockoutIncluded()
    {
        (IdentityService identity, UserManager<IdentityUser> users) = await BuildIdentityAsync();
        Guid open = await NewUserAsync(identity);
        Guid closed = await NewUserAsync(identity);
        Guid reopened = await NewUserAsync(identity);
        Guid locked = await NewUserAsync(identity);
        await identity.DisableLoginAsync(closed, default);
        await identity.DisableLoginAsync(reopened, default);
        await identity.EnableLoginAsync(reopened, default);
        IdentityUser lockedUser = (await users.FindByIdAsync(locked.ToString()))!;
        await users.SetLockoutEndDateAsync(lockedUser, DateTimeOffset.UtcNow.AddMinutes(5));

        IReadOnlyList<Guid> ids = await identity.GetOpenAccountIdsAsync(default);

        ids.Should().Contain([open, reopened, locked]).And.NotContain(closed).And.OnlyHaveUniqueItems();
    }

    [Fact]
    public async Task DeletingAUser_DeletesTheirReceipts_AndNobodyElses()
    {
        (IdentityService identity, _) = await BuildIdentityAsync();
        Guid gone = await NewUserAsync(identity);
        Guid stays = await NewUserAsync(identity);
        await CloseAsync(gone);
        await CloseAsync(stays);

        await identity.DeleteUserAsync(gone, default);

        (await RowsAsync(gone)).Should().BeEmpty();
        (await RowsAsync(stays)).Should().ContainSingle();
    }

    [Fact]
    public async Task ARunOfTheJob_SendsOnce_SavesTheStatesAsWords_AndCountsTowardsTheDay()
    {
        Guid[] people = [Guid.NewGuid(), Guid.NewGuid()];
        IIdentityService identity = Substitute.For<IIdentityService>();
        identity.GetOpenAccountIdsAsync(Arg.Any<CancellationToken>()).Returns(people);
        identity.GetUserEmailAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns("someone@example.test");
        INotificationService notifications = Substitute.For<INotificationService>();
        EmailsToday before = await CountAsync();

        PolicyNoticeRun first = await RunAsync(identity, notifications);
        PolicyNoticeRun second = await RunAsync(identity, notifications);

        first.Sent.Should().Be(2);
        second.Sent.Should().Be(0);
        await notifications.Received(2).SendEmailAsync(
            "someone@example.test", Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        (await CountAsync()).Should().Be(new EmailsToday(before.Total + 2, before.PolicyNotices + 2));
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        List<string> words = await db.Database
            .SqlQuery<string>($"SELECT EmailState AS Value FROM PolicyNoticeReceipts WHERE UserId IN ({people[0]}, {people[1]})").ToListAsync();
        words.Should().Equal("Sent", "Sent");
    }

    private async Task<PolicyNoticeRun> RunAsync(IIdentityService identity, INotificationService notifications)
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        return await new SendPolicyNoticeEmailsHandler(
                db, identity, notifications, On, TimeProvider.System, NullLogger<SendPolicyNoticeEmailsHandler>.Instance)
            .Handle(new SendPolicyNoticeEmailsCommand(), default);
    }

    private async Task<EmailsToday> CountAsync()
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        return await PlatformEmailVolume.CountTodayAsync(db, DateTime.UtcNow, default);
    }

    private async Task CloseAsync(Guid person)
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await new DismissPolicyNoticeHandler(db, User(person), On, TimeProvider.System)
            .Handle(new DismissPolicyNoticeCommand(PolicyNotices.Key), default);
    }

    private async Task<List<PolicyNoticeReceipt>> RowsAsync(Guid person)
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        return await db.PolicyNoticeReceipts.AsNoTracking().Where(r => r.UserId == person).ToListAsync();
    }

    private static ICurrentUser User(Guid id)
    {
        ICurrentUser user = Substitute.For<ICurrentUser>();
        user.UserId.Returns(id);
        return user;
    }

    private static async Task<Guid> NewUserAsync(IdentityService identity)
    {
        (bool created, Guid userId, string[] errors) = await identity.CreateUserAsync(
            $"notice-{Guid.NewGuid():N}@example.com", Password, "client", null);
        created.Should().BeTrue(string.Join("; ", errors));
        return userId;
    }

    private async Task<(IdentityService Identity, UserManager<IdentityUser> Users)> BuildIdentityAsync()
    {
        ServiceCollection services = new();
        services.AddDbContext<AppDbContext>(opts => opts.UseTestMySql(fixture.ConnectionString));
        services.AddScoped<Microsoft.AspNetCore.Http.IHttpContextAccessor, Microsoft.AspNetCore.Http.HttpContextAccessor>();
        services.AddScoped<ICurrentTenant, CurrentTenantService>();
        services.AddDataProtection();
        services.AddIdentityCore<IdentityUser>(options => options.Password.RequireNonAlphanumeric = false)
            .AddRoles<IdentityRole>()
            .AddEntityFrameworkStores<AppDbContext>()
            .AddDefaultTokenProviders();

        ServiceProvider sp = services.BuildServiceProvider();
        RoleManager<IdentityRole> roles = sp.GetRequiredService<RoleManager<IdentityRole>>();
        if (!await roles.RoleExistsAsync("client"))
            await roles.CreateAsync(new IdentityRole("client"));
        UserManager<IdentityUser> users = sp.GetRequiredService<UserManager<IdentityUser>>();
        return (TestIdentity.Create(users, Config, fixture), users);
    }

    /// <summary>Runs something once, just before the first save.</summary>
    private sealed class JobIsFaster(Func<Task> first) : SaveChangesInterceptor
    {
        private bool _done;

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (!_done)
            {
                _done = true;
                await first();
            }

            return await base.SavingChangesAsync(eventData, result, cancellationToken);
        }
    }
}
