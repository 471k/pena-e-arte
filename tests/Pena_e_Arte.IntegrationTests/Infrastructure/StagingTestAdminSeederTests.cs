using System.Collections.Concurrent;
using System.IdentityModel.Tokens.Jwt;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Infrastructure.Persistence.Seed;
using Pena_e_Arte.Infrastructure.Services;
using static Pena_e_Arte.Infrastructure.Persistence.Seed.StagingTestAdminSeeder;

namespace Pena_e_Arte.IntegrationTests.Infrastructure;

/// <summary>
/// STAGING-TEST-ADMIN (D5–D7) against real Identity on the fixture's MySQL: the seeder creates the account once,
/// re-applies the configured password on every boot (rotating ends every session), locks it with every session ended
/// when switched off or the secret is empty, and audits each change but never an unchanged boot. The real
/// IdentityService signs in, so "can sign in" and "can't sign in" are the product's own answers.
/// </summary>
[Collection("Database")]
public class StagingTestAdminSeederTests(DatabaseFixture fixture)
{
    private const string FirstPassword = "Fixture!Password1";
    private const string SecondPassword = "Fixture!Password2";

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
    public async Task Creates_once_rotates_on_change_locks_when_off_and_unlocks_when_back_on()
    {
        (_, UserManager<IdentityUser> users) = await BuildIdentityAsync();
        IdentityService identity = TestIdentity.Create(users, Config, fixture);
        string email = UniqueEmail();
        CapturingLogger log = new();

        // 1. First boot: created, admin, confirmed, named, audited once; it can sign in.
        (await ApplyAsync(users, identity, new Settings(true, email, FirstPassword), log)).Should().Be(StagingTestAdminOutcome.Seeded);
        IdentityUser user = (await users.FindByEmailAsync(email))!;
        Guid userId = Guid.Parse(user.Id);
        (await users.IsInRoleAsync(user, "admin")).Should().BeTrue();
        user.EmailConfirmed.Should().BeTrue();
        (await users.GetClaimsAsync(user)).Should().Contain(c => c.Type == JwtRegisteredClaimNames.GivenName && c.Value == DisplayName);
        (await AuditCountAsync(userId, AuditActions.StagingTestAdminSeeded)).Should().Be(1);
        (string? firstRefresh, bool signedIn) = await SignInAsync(identity, email, FirstPassword);
        signedIn.Should().BeTrue();

        // 2. Second boot, same secret: nothing changes, nothing is audited, the session lives on.
        int auditBefore = await AuditCountAsync(userId);
        (await ApplyAsync(users, identity, new Settings(true, email, FirstPassword), log)).Should().Be(StagingTestAdminOutcome.Unchanged);
        (await AuditCountAsync(userId)).Should().Be(auditBefore);
        (await LiveSessionsAsync(userId)).Should().Be(1);

        // 3. New secret: rotated, audited once, the old password and the old session stop, the new password works.
        (await ApplyAsync(users, identity, new Settings(true, email, SecondPassword), log)).Should().Be(StagingTestAdminOutcome.Rotated);
        (await AuditCountAsync(userId, AuditActions.StagingTestAdminRotated)).Should().Be(1);
        (await LiveSessionsAsync(userId)).Should().Be(0);
        (await identity.RefreshTokenAsync(firstRefresh!)).Success.Should().BeFalse("rotation ends every session");
        (await SignInAsync(identity, email, FirstPassword)).SignedIn.Should().BeFalse();
        (await SignInAsync(identity, email, SecondPassword)).SignedIn.Should().BeTrue();

        // 4. Switched off: locked, every session ended, audited once; a second boot while off changes nothing.
        (await ApplyAsync(users, identity, new Settings(false, email, SecondPassword), log)).Should().Be(StagingTestAdminOutcome.Locked);
        (await LiveSessionsAsync(userId)).Should().Be(0);
        (await SignInAsync(identity, email, SecondPassword)).SignedIn.Should().BeFalse();
        (await ApplyAsync(users, identity, new Settings(false, email, SecondPassword), log)).Should().Be(StagingTestAdminOutcome.Unchanged);
        (await AuditCountAsync(userId, AuditActions.StagingTestAdminLocked)).Should().Be(1);

        // 5. Back on with the same secret: unlocked and audited.
        (await ApplyAsync(users, identity, new Settings(true, email, SecondPassword), log)).Should().Be(StagingTestAdminOutcome.Unlocked);
        (await AuditCountAsync(userId, AuditActions.StagingTestAdminUnlocked)).Should().Be(1);
        (await SignInAsync(identity, email, SecondPassword)).SignedIn.Should().BeTrue();

        // 6. On, but the secret is empty: locked (a warning, never a throw).
        (await ApplyAsync(users, identity, new Settings(true, email, ""), log)).Should().Be(StagingTestAdminOutcome.Locked);
        (await SignInAsync(identity, email, SecondPassword)).SignedIn.Should().BeFalse();
        log.Entries.Should().Contain(e => e.Level == LogLevel.Warning && e.Message.Contains("is empty"));

        // Never the email or a password in any log line or log property; the user id instead.
        log.Entries.Should().NotBeEmpty();
        foreach (CapturingLogger.Entry entry in log.Entries)
        {
            string everything = entry.Message + " " + string.Join(" ", entry.Properties.Select(p => $"{p.Key}={p.Value}"));
            everything.Should().NotContain(email).And.NotContain(FirstPassword).And.NotContain(SecondPassword);
        }
        log.Entries.Should().Contain(e => e.Properties.Any(p => p.Key == "UserId" && Equals(p.Value, userId)));
    }

    [Fact]
    public async Task Switched_on_with_an_empty_secret_and_no_account_creates_nothing()
    {
        (_, UserManager<IdentityUser> users) = await BuildIdentityAsync();
        IdentityService identity = TestIdentity.Create(users, Config, fixture);
        string email = UniqueEmail();

        (await ApplyAsync(users, identity, new Settings(true, email, null), new CapturingLogger()))
            .Should().Be(StagingTestAdminOutcome.WaitingForSecret);
        (await ApplyAsync(users, identity, new Settings(false, email, FirstPassword), new CapturingLogger()))
            .Should().Be(StagingTestAdminOutcome.NothingToDo);

        (await users.FindByEmailAsync(email)).Should().BeNull();
    }

    [Fact]
    public async Task A_password_Identity_refuses_is_logged_by_code_and_staging_still_starts()
    {
        (_, UserManager<IdentityUser> users) = await BuildIdentityAsync();
        IdentityService identity = TestIdentity.Create(users, Config, fixture);
        string email = UniqueEmail();
        CapturingLogger log = new();

        (await ApplyAsync(users, identity, new Settings(true, email, "short"), log)).Should().Be(StagingTestAdminOutcome.Refused);

        (await users.FindByEmailAsync(email)).Should().BeNull();
        log.Entries.Should().Contain(e => e.Level == LogLevel.Error && e.Message.Contains("PasswordTooShort"));
        log.Entries.SelectMany(e => e.Properties).Should().NotContain(p => Equals(p.Value, "short") || Equals(p.Value, email));
        log.Entries.Should().NotContain(e => e.Message.Contains(email));
    }

    /// <summary>
    /// D7: on a fresh database (no admin), the bootstrapper still creates the real first admin because it runs first;
    /// the reverse order would make it skip, which is why Program.cs keeps this order (and a unit test keeps it there).
    /// One sequence, not separate facts: the admin role is shared state in the "Database" collection.
    /// </summary>
    [Fact]
    public async Task On_a_fresh_database_the_bootstrapper_still_creates_the_real_first_admin()
    {
        (ServiceProvider sp, UserManager<IdentityUser> users) = await BuildIdentityAsync();
        IdentityService identity = TestIdentity.Create(users, Config, fixture);
        foreach (IdentityUser existingAdmin in await users.GetUsersInRoleAsync("admin"))
            await users.DeleteAsync(existingAdmin);

        string realAdmin = $"bootstrap-{Guid.NewGuid():N}@test.local";
        string testAdmin = UniqueEmail();
        IConfiguration boot = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Bootstrap:AdminEmail"] = realAdmin,
            ["Bootstrap:AdminPassword"] = "Bootstrap!Password1",
        }).Build();

        // Program.cs's order: bootstrapper, then seeder.
        await AdminBootstrapper.RunAsync(sp, boot);
        (await ApplyAsync(users, identity, new Settings(true, testAdmin, FirstPassword), new CapturingLogger()))
            .Should().Be(StagingTestAdminOutcome.Seeded);

        (await users.GetUsersInRoleAsync("admin")).Select(u => u.Email).Should().BeEquivalentTo(new[] { realAdmin, testAdmin });

        // The reverse order: with the test admin already there, the bootstrapper would create nobody.
        foreach (IdentityUser existingAdmin in await users.GetUsersInRoleAsync("admin"))
            if (existingAdmin.Email == realAdmin) await users.DeleteAsync(existingAdmin);
        await AdminBootstrapper.RunAsync(sp, boot);
        (await users.FindByEmailAsync(realAdmin)).Should().BeNull("the bootstrapper skips once any admin exists");
    }

    private async Task<StagingTestAdminOutcome> ApplyAsync(
        UserManager<IdentityUser> users, IIdentityService identity, Settings settings, ILogger logger)
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        return await StagingTestAdminSeeder.ApplyAsync(users, identity, db, settings, logger, CancellationToken.None);
    }

    private static async Task<(string? Refresh, bool SignedIn)> SignInAsync(IIdentityService identity, string email, string password)
    {
        (bool ok, _, string? refresh, _, _) = await identity.LoginAsync(email, password);
        return (refresh, ok);
    }

    private async Task<int> AuditCountAsync(Guid userId, string? action = null)
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        return await db.AuditLogEntries.IgnoreQueryFilters()
            .CountAsync(a => a.TargetId == userId && (action == null || a.Action == action));
    }

    private async Task<int> LiveSessionsAsync(Guid userId)
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        return await db.UserSessions.CountAsync(s => s.UserId == userId && s.RevokedAt == null);
    }

    private async Task<(ServiceProvider Provider, UserManager<IdentityUser> Users)> BuildIdentityAsync()
    {
        ServiceCollection services = new();
        services.AddDbContext<AppDbContext>(opts => opts.UseTestMySql(fixture.ConnectionString));
        services.AddScoped<Pena_e_Arte.Application.Persistence.IAppDbContext>(sp => sp.GetRequiredService<AppDbContext>());
        services.AddScoped<Microsoft.AspNetCore.Http.IHttpContextAccessor, Microsoft.AspNetCore.Http.HttpContextAccessor>();
        services.AddScoped<ICurrentTenant, CurrentTenantService>();
        services.AddDataProtection();
        services.AddIdentityCore<IdentityUser>(options =>
            {
                options.Password.RequireDigit = true;
                options.Password.RequiredLength = 8;
                options.Password.RequireNonAlphanumeric = false;
            })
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
        return (sp, sp.GetRequiredService<UserManager<IdentityUser>>());
    }

    private static string UniqueEmail() => $"sta-{Guid.NewGuid():N}@test.com";

    /// <summary>Keeps every line and its structured properties, to prove no email or password is logged.</summary>
    private sealed class CapturingLogger : ILogger
    {
        public sealed record Entry(LogLevel Level, string Message, IReadOnlyList<KeyValuePair<string, object?>> Properties);

        private readonly ConcurrentQueue<Entry> _entries = new();
        public IReadOnlyList<Entry> Entries => _entries.ToArray();

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            IReadOnlyList<KeyValuePair<string, object?>> props =
                state as IReadOnlyList<KeyValuePair<string, object?>> ?? [];
            _entries.Enqueue(new Entry(logLevel, formatter(state, exception), props));
        }
    }
}
