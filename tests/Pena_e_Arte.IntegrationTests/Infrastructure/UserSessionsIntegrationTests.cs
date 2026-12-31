using System.IdentityModel.Tokens.Jwt;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Services;
using Pena_e_Arte.Infrastructure.Jobs;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Infrastructure.Services;

namespace Pena_e_Arte.IntegrationTests.Infrastructure;

/// <summary>
/// PB3 (6 Dec 2026): one session per signed-in device, on the real Identity stack and a real MySQL database.
/// What is pinned: several devices stay signed in; the server keeps a hash, never the token; a renewal replaces the
/// token; a replaced token presented later ends the session; the token from before sessions works once; and every
/// "sign out" (one device, the others, password change, reset, lockout, deletion) ends the right sessions and no
/// others. Nothing here may log a token, an address or an email.
/// </summary>
[Collection("Database")]
public class UserSessionsIntegrationTests(DatabaseFixture fixture)
{
    private const string Password = "Password1!";

    private static readonly IConfiguration Config = new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Jwt:SecretKey"] = "test-secret-key-must-be-at-least-32-chars!",
            ["Jwt:Issuer"] = "test-issuer",
            ["Jwt:Audience"] = "test-audience",
            ["Jwt:AccessTokenExpiryMinutes"] = "15",
        })
        .Build();

    private sealed record Rig(
        IdentityService Identity,
        UserManager<IdentityUser> Users,
        FakeRequestSession Device,
        TestClock Clock,
        ListLogger<IdentityService> Log);

    private async Task<Rig> BuildAsync()
    {
        ServiceCollection services = new();
        services.AddDbContext<AppDbContext>(opts => opts.UseTestMySql(fixture.ConnectionString));
        services.AddScoped<Microsoft.AspNetCore.Http.IHttpContextAccessor, Microsoft.AspNetCore.Http.HttpContextAccessor>();
        services.AddScoped<Pena_e_Arte.Domain.Interfaces.ICurrentTenant, CurrentTenantService>();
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
        FakeRequestSession device = new();
        TestClock clock = new(DateTimeOffset.UtcNow);
        ListLogger<IdentityService> log = new();
        return new Rig(TestIdentity.Create(users, Config, fixture, device, clock, log), users, device, clock, log);
    }

    private static string UniqueEmail() => $"sessions-{Guid.NewGuid():N}@example.com";

    private static async Task<(string Email, Guid UserId)> NewUserAsync(Rig r)
    {
        string email = UniqueEmail();
        (bool created, Guid userId, string[] errors) = await r.Identity.CreateUserAsync(email, Password, "client", null);
        created.Should().BeTrue(string.Join("; ", errors));
        return (email, userId);
    }

    /// <summary>Signs in as a named device and returns its tokens and session id.</summary>
    private static async Task<(string Access, string Refresh, Guid SessionId)> SignInAsync(Rig r, string email, string device)
    {
        r.Device.DeviceLabel = device;
        (bool ok, string? access, string? refresh, string? error, _) = await r.Identity.LoginAsync(email, Password);
        ok.Should().BeTrue(error);
        RefreshTokens.TryParse(refresh, out Guid sessionId, out _).Should().BeTrue();
        return (access!, refresh!, sessionId);
    }

    private async Task<List<UserSession>> SessionsAsync(Guid userId)
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        return await db.UserSessions.AsNoTracking().Where(s => s.UserId == userId).OrderBy(s => s.CreatedAt).ToListAsync();
    }

    private async Task<UserSession> SessionAsync(Guid sessionId)
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        return await db.UserSessions.AsNoTracking().SingleAsync(s => s.Id == sessionId);
    }

    private static async Task<bool> CanRenewAsync(Rig r, string refreshToken)
    {
        (bool ok, _, _, _) = await r.Identity.RefreshTokenAsync(refreshToken);
        return ok;
    }

    // ── Several devices ────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task SigningInOnASecondDevice_LeavesTheFirstSignedIn()
    {
        Rig r = await BuildAsync();
        (string email, Guid userId) = await NewUserAsync(r);

        (string accessA, string refreshA, Guid sessionA) = await SignInAsync(r, email, "Chrome on Windows");
        (_, string refreshB, Guid sessionB) = await SignInAsync(r, email, "Safari on iOS");

        sessionB.Should().NotBe(sessionA);
        List<UserSession> sessions = await SessionsAsync(userId);
        sessions.Select(s => s.DeviceLabel).Should().BeEquivalentTo("Chrome on Windows", "Safari on iOS");

        // The access token names its own session, which is how "this device" is known later.
        new JwtSecurityTokenHandler().ReadJwtToken(accessA).Claims
            .Should().ContainSingle(c => c.Type == RefreshTokens.SessionIdClaim && c.Value == sessionA.ToString());

        (await CanRenewAsync(r, refreshA)).Should().BeTrue("the first device was not signed out by the second sign-in");
        (await CanRenewAsync(r, refreshB)).Should().BeTrue();
    }

    [Fact]
    public async Task TheServerKeepsAHash_NeverTheToken()
    {
        Rig r = await BuildAsync();
        (string email, Guid userId) = await NewUserAsync(r);

        (_, string refresh, Guid sessionId) = await SignInAsync(r, email, "Firefox on Linux");

        RefreshTokens.TryParse(refresh, out _, out string? randomPart).Should().BeTrue();
        UserSession session = await SessionAsync(sessionId);
        session.TokenHash.Should().Be(RefreshTokens.Hash(randomPart!));
        session.TokenHash.Should().NotBe(randomPart);
        session.PreviousTokenHash.Should().BeNull();

        // And nothing is written where the single token used to live, in clear.
        IdentityUser user = (await r.Users.FindByIdAsync(userId.ToString()))!;
        (await r.Users.GetAuthenticationTokenAsync(user, "App", "RefreshToken")).Should().BeNull();
    }

    // ── Renewal, and a replaced token coming back ─────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Renewing_ReplacesTheToken_KeepsTheSession_AndMovesItsExpiry()
    {
        Rig r = await BuildAsync();
        (string email, _) = await NewUserAsync(r);
        (_, string refresh, Guid sessionId) = await SignInAsync(r, email, "Chrome on Windows");
        DateTime firstExpiry = (await SessionAsync(sessionId)).ExpiresAt;

        r.Clock.UtcNow = r.Clock.UtcNow.AddDays(29);
        (bool ok, string? access, string? renewed, _) = await r.Identity.RefreshTokenAsync(refresh);

        ok.Should().BeTrue("29 days without opening the app is inside the 30-day period");
        renewed.Should().NotBe(refresh);
        RefreshTokens.TryParse(renewed, out Guid renewedSession, out _).Should().BeTrue();
        renewedSession.Should().Be(sessionId, "a renewal keeps the device's session");
        new JwtSecurityTokenHandler().ReadJwtToken(access).Claims
            .Should().ContainSingle(c => c.Type == RefreshTokens.SessionIdClaim && c.Value == sessionId.ToString());

        UserSession session = await SessionAsync(sessionId);
        session.ExpiresAt.Should().BeCloseTo(firstExpiry.AddDays(29), TimeSpan.FromSeconds(5), "each renewal starts a new period");
        session.LastUsedAt.Should().BeCloseTo(r.Clock.UtcNow.UtcDateTime, TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task ASessionUnusedForLongerThanThePeriod_IsRefused()
    {
        Rig r = await BuildAsync();
        (string email, _) = await NewUserAsync(r);
        (_, string refresh, _) = await SignInAsync(r, email, "Chrome on Windows");

        r.Clock.UtcNow = r.Clock.UtcNow.AddDays(31);

        (bool ok, string? access, _, string? error) = await r.Identity.RefreshTokenAsync(refresh);
        ok.Should().BeFalse();
        access.Should().BeNull();
        error.Should().Be("Invalid refresh token.");
    }

    [Fact]
    public async Task AReplacedTokenPresentedLater_EndsTheSession_AndLogsIdsOnly()
    {
        Rig r = await BuildAsync();
        (string email, Guid userId) = await NewUserAsync(r);
        r.Device.IpPrefix = "203.0";
        (_, string first, Guid sessionId) = await SignInAsync(r, email, "Chrome on Windows");
        (bool renewedOk, _, string? second, _) = await r.Identity.RefreshTokenAsync(first);
        renewedOk.Should().BeTrue();

        // Past the moments in which a second tab may still hold the old token, an old token means two holders.
        r.Clock.UtcNow = r.Clock.UtcNow.Add(IdentityService.RotationGrace).AddSeconds(1);
        (await CanRenewAsync(r, first)).Should().BeFalse();

        (await SessionAsync(sessionId)).RevokedAt.Should().NotBeNull("reuse of a replaced token ends the session");
        (await CanRenewAsync(r, second!)).Should().BeFalse("whoever holds the current token is signed out too");

        r.Log.Messages(LogLevel.Warning).Should().ContainSingle()
            .Which.Should().Contain(sessionId.ToString()).And.Contain(userId.ToString());
        RefreshTokens.TryParse(first, out _, out string? firstRandom);
        RefreshTokens.TryParse(second, out _, out string? secondRandom);
        foreach (ListLogger<IdentityService>.Entry entry in r.Log.Entries)
        {
            entry.Message.Should().NotContain(firstRandom!).And.NotContain(secondRandom!, "a token is never logged");
            entry.Message.Should().NotContain("203.0", "an address, even a prefix, is never logged");
            entry.Message.Should().NotContain(email, "an email is never logged");
        }
    }

    [Fact]
    public async Task ASecondTabWithTheTokenFromAMomentAgo_IsRefused_WithoutEndingTheSession()
    {
        Rig r = await BuildAsync();
        (string email, _) = await NewUserAsync(r);
        (_, string first, Guid sessionId) = await SignInAsync(r, email, "Chrome on Windows");
        (_, _, string? second, _) = await r.Identity.RefreshTokenAsync(first);

        r.Clock.UtcNow = r.Clock.UtcNow.AddSeconds(5);
        (await CanRenewAsync(r, first)).Should().BeFalse("the old token itself never works again");

        (await SessionAsync(sessionId)).RevokedAt.Should().BeNull("two tabs renewing at once is not theft");
        (await CanRenewAsync(r, second!)).Should().BeTrue("the tab takes the winner's token and carries on");
        r.Log.Messages(LogLevel.Warning).Should().BeEmpty();
    }

    [Fact]
    public async Task TwoRenewalsAtOnceWithTheSameToken_ExactlyOneWins_AndTheSessionLives()
    {
        Rig one = await BuildAsync();
        Rig two = await BuildAsync();
        (string email, _) = await NewUserAsync(one);
        (_, string refresh, Guid sessionId) = await SignInAsync(one, email, "Chrome on Windows");

        (bool Success, string? AccessToken, string? RefreshToken, string? Error)[] results = await Task.WhenAll(
            one.Identity.RefreshTokenAsync(refresh), two.Identity.RefreshTokenAsync(refresh));

        results.Count(x => x.Success).Should().Be(1, "one token renews once");
        (await SessionAsync(sessionId)).RevokedAt.Should().BeNull();
        (await CanRenewAsync(one, results.Single(x => x.Success).RefreshToken!)).Should().BeTrue();
    }

    [Fact]
    public async Task AMadeUpOrMalformedToken_IsRefused()
    {
        Rig r = await BuildAsync();
        (string email, _) = await NewUserAsync(r);
        (_, _, Guid sessionId) = await SignInAsync(r, email, "Chrome on Windows");

        foreach (string token in new[] { "", "no-dot", ".", $"{sessionId}.", $"{Guid.NewGuid()}.abc", "not-a-guid.abc" })
            (await CanRenewAsync(r, token)).Should().BeFalse($"'{token}' is not a token");

        // None of these is "a session id with a token", so none of them touches the real device's session.
        (await SessionAsync(sessionId)).RevokedAt.Should().BeNull();
    }

    // ── Signing devices out ───────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task SigningOneDeviceOut_EndsThatOne_AndOnlyThatOne()
    {
        Rig r = await BuildAsync();
        (string email, Guid userId) = await NewUserAsync(r);
        (_, string refreshA, Guid sessionA) = await SignInAsync(r, email, "Chrome on Windows");
        (_, string refreshB, Guid sessionB) = await SignInAsync(r, email, "Safari on iOS");

        SessionRevokeOutcome outcome = await r.Identity.RevokeSessionAsync(userId, sessionA, sessionB, default);

        outcome.Should().Be(SessionRevokeOutcome.Done);
        (await CanRenewAsync(r, refreshB)).Should().BeFalse();
        (await CanRenewAsync(r, refreshA)).Should().BeTrue();
        (await r.Identity.RevokeSessionAsync(userId, sessionA, sessionB, default))
            .Should().Be(SessionRevokeOutcome.NotFound, "it is already out");
    }

    [Fact]
    public async Task NobodyCanSignAnotherUsersDeviceOut()
    {
        Rig r = await BuildAsync();
        (string victimEmail, Guid victimId) = await NewUserAsync(r);
        (string otherEmail, Guid otherId) = await NewUserAsync(r);
        (_, string victimRefresh, Guid victimSession) = await SignInAsync(r, victimEmail, "Chrome on Windows");
        (_, _, Guid otherSession) = await SignInAsync(r, otherEmail, "Firefox on Linux");

        // Their own user id with the victim's session id: the same answer as a missing one.
        (await r.Identity.RevokeSessionAsync(otherId, otherSession, victimSession, default))
            .Should().Be(SessionRevokeOutcome.NotFound);
        // The victim's user id, but the caller's session is not the victim's.
        (await r.Identity.RevokeSessionAsync(victimId, otherSession, victimSession, default))
            .Should().Be(SessionRevokeOutcome.CallerSessionEnded);
        (await r.Identity.RevokeOtherSessionsAsync(victimId, otherSession, default)).Outcome
            .Should().Be(SessionRevokeOutcome.CallerSessionEnded);

        (await SessionAsync(victimSession)).RevokedAt.Should().BeNull();
        (await CanRenewAsync(r, victimRefresh)).Should().BeTrue();
    }

    [Fact]
    public async Task SignOutOfAllOtherDevices_KeepsThisOne_AndTheOldSingleTokenGoesToo()
    {
        Rig r = await BuildAsync();
        (string email, Guid userId) = await NewUserAsync(r);
        (_, string refreshA, Guid sessionA) = await SignInAsync(r, email, "Chrome on Windows");
        (_, string refreshB, _) = await SignInAsync(r, email, "Safari on iOS");
        (_, string refreshC, _) = await SignInAsync(r, email, "Firefox on Linux");
        string legacy = await GiveLegacyTokenAsync(r, userId, DateTimeOffset.UtcNow);

        (SessionRevokeOutcome outcome, int ended) = await r.Identity.RevokeOtherSessionsAsync(userId, sessionA, default);

        outcome.Should().Be(SessionRevokeOutcome.Done);
        ended.Should().Be(2);
        (await CanRenewAsync(r, refreshB)).Should().BeFalse();
        (await CanRenewAsync(r, refreshC)).Should().BeFalse();
        (await CanRenewAsync(r, legacy)).Should().BeFalse("a device from before sessions is another device too");
        (await CanRenewAsync(r, refreshA)).Should().BeTrue();
    }

    [Fact]
    public async Task ADeviceThatWasSignedOut_CannotSignTheOthersOut()
    {
        // Its access token lives a few minutes longer than its session. Those minutes must not be enough to take
        // the account's other devices down.
        Rig r = await BuildAsync();
        (string email, Guid userId) = await NewUserAsync(r);
        (_, _, Guid sessionA) = await SignInAsync(r, email, "Chrome on Windows");
        (_, string refreshB, Guid sessionB) = await SignInAsync(r, email, "Safari on iOS");
        await r.Identity.RevokeSessionAsync(userId, sessionB, sessionA, default);

        (await r.Identity.RevokeOtherSessionsAsync(userId, sessionA, default)).Outcome
            .Should().Be(SessionRevokeOutcome.CallerSessionEnded);
        (await r.Identity.RevokeSessionAsync(userId, sessionA, sessionB, default))
            .Should().Be(SessionRevokeOutcome.CallerSessionEnded);
        (await r.Identity.RevokeOtherSessionsAsync(userId, null, default)).Outcome
            .Should().Be(SessionRevokeOutcome.CallerSessionEnded, "a token from before sessions names none");

        (await CanRenewAsync(r, refreshB)).Should().BeTrue();
    }

    [Fact]
    public async Task SigningOut_EndsThisDevicesSession()
    {
        Rig r = await BuildAsync();
        (string email, Guid userId) = await NewUserAsync(r);
        (_, string refreshA, Guid sessionA) = await SignInAsync(r, email, "Chrome on Windows");
        (_, string refreshB, _) = await SignInAsync(r, email, "Safari on iOS");

        await r.Identity.SignOutAsync(userId, sessionA, default);
        await r.Identity.SignOutAsync(userId, sessionA, default); // twice is fine

        (await CanRenewAsync(r, refreshA)).Should().BeFalse("before, signing out only forgot the token in the browser");
        (await CanRenewAsync(r, refreshB)).Should().BeTrue();
    }

    // ── Password, lockout, deletion ───────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task ChangingThePassword_KeepsThisDevice_AndSignsTheOthersOut()
    {
        Rig r = await BuildAsync();
        (string email, Guid userId) = await NewUserAsync(r);
        (_, string refreshA, Guid sessionA) = await SignInAsync(r, email, "Chrome on Windows");
        (_, string refreshB, _) = await SignInAsync(r, email, "Safari on iOS");
        string legacy = await GiveLegacyTokenAsync(r, userId, DateTimeOffset.UtcNow);

        r.Device.SessionId = sessionA;
        (bool changed, string[] errors) = await r.Identity.ChangePasswordAsync(userId, Password, "NewPassword2!", default);

        changed.Should().BeTrue(string.Join("; ", errors));
        (await CanRenewAsync(r, refreshA)).Should().BeTrue("the device the password was changed on stays signed in");
        (await CanRenewAsync(r, refreshB)).Should().BeFalse();
        (await CanRenewAsync(r, legacy)).Should().BeFalse();
    }

    [Fact]
    public async Task AWrongCurrentPassword_SignsNobodyOut()
    {
        Rig r = await BuildAsync();
        (string email, Guid userId) = await NewUserAsync(r);
        (_, string refreshA, Guid sessionA) = await SignInAsync(r, email, "Chrome on Windows");
        (_, string refreshB, _) = await SignInAsync(r, email, "Safari on iOS");

        r.Device.SessionId = sessionA;
        (bool changed, _) = await r.Identity.ChangePasswordAsync(userId, "WrongPassword9!", "NewPassword2!", default);

        changed.Should().BeFalse();
        (await CanRenewAsync(r, refreshA)).Should().BeTrue();
        (await CanRenewAsync(r, refreshB)).Should().BeTrue();
    }

    [Fact]
    public async Task ResettingThePassword_SignsEveryDeviceOut()
    {
        Rig r = await BuildAsync();
        (string email, Guid userId) = await NewUserAsync(r);
        (_, string refreshA, _) = await SignInAsync(r, email, "Chrome on Windows");
        (_, string refreshB, _) = await SignInAsync(r, email, "Safari on iOS");
        string legacy = await GiveLegacyTokenAsync(r, userId, DateTimeOffset.UtcNow);
        (_, string? resetToken, _) = await r.Identity.GeneratePasswordResetTokenAsync(email);

        (bool reset, string[] errors, _, _) = await r.Identity.ResetPasswordAsync(email, resetToken!, "NewPassword2!");

        reset.Should().BeTrue(string.Join("; ", errors));
        (await CanRenewAsync(r, refreshA)).Should().BeFalse();
        (await CanRenewAsync(r, refreshB)).Should().BeFalse();
        (await CanRenewAsync(r, legacy)).Should().BeFalse();
    }

    [Fact]
    public async Task DisablingLogin_SignsEveryDeviceOut_AtOnce()
    {
        Rig r = await BuildAsync();
        (string email, Guid userId) = await NewUserAsync(r);
        (_, string refreshA, _) = await SignInAsync(r, email, "Chrome on Windows");
        (_, string refreshB, _) = await SignInAsync(r, email, "Safari on iOS");

        await r.Identity.DisableLoginAsync(userId, default);

        (await CanRenewAsync(r, refreshA)).Should().BeFalse();
        (await CanRenewAsync(r, refreshB)).Should().BeFalse();
        (await SessionsAsync(userId)).Should().OnlyContain(s => s.RevokedAt != null);
    }

    [Fact]
    public async Task ALockedOutAccount_CannotRenew_EvenWithALiveSession()
    {
        // Lockout set directly (not through DisableLoginAsync), so the session is still live when the token arrives.
        Rig r = await BuildAsync();
        (string email, Guid userId) = await NewUserAsync(r);
        (_, string refresh, Guid sessionId) = await SignInAsync(r, email, "Chrome on Windows");
        IdentityUser user = (await r.Users.FindByIdAsync(userId.ToString()))!;
        await r.Users.SetLockoutEnabledAsync(user, true);
        await r.Users.SetLockoutEndDateAsync(user, DateTimeOffset.UtcNow.AddYears(1));

        (await CanRenewAsync(r, refresh)).Should().BeFalse();
        (await SessionAsync(sessionId)).RevokedAt.Should().NotBeNull();
    }

    [Fact]
    public async Task DeletingTheUser_DeletesTheirSessions_AndNobodyElses()
    {
        Rig r = await BuildAsync();
        (string email, Guid userId) = await NewUserAsync(r);
        (string keptEmail, Guid keptId) = await NewUserAsync(r);
        await SignInAsync(r, email, "Chrome on Windows");
        await SignInAsync(r, keptEmail, "Safari on iOS");

        await r.Identity.DeleteUserAsync(userId, default);

        (await SessionsAsync(userId)).Should().BeEmpty();
        (await SessionsAsync(keptId)).Should().ContainSingle();
    }

    // ── Switching studio keeps the device's session ───────────────────────────────────────────────────────────────

    [Fact]
    public async Task SwitchingStudio_RenewsThisDevicesSession_InsteadOfStartingAnother()
    {
        Rig r = await BuildAsync();
        (string email, Guid userId) = await NewUserAsync(r);
        (_, string refreshA, Guid sessionA) = await SignInAsync(r, email, "Chrome on Windows");
        (_, string refreshB, _) = await SignInAsync(r, email, "Safari on iOS");
        Guid studio = Guid.NewGuid();
        await r.Identity.EnsureTenantClaimAsync(userId, studio, default);

        r.Device.SessionId = sessionA;
        (bool ok, string? access, string? renewed, _) = await r.Identity.IssueTokensForTenantAsync(userId, studio, default);

        ok.Should().BeTrue();
        RefreshTokens.TryParse(renewed, out Guid renewedSession, out _).Should().BeTrue();
        renewedSession.Should().Be(sessionA);
        (await SessionsAsync(userId)).Should().HaveCount(2, "no third session");
        JwtSecurityToken jwt = new JwtSecurityTokenHandler().ReadJwtToken(access);
        jwt.Claims.Should().Contain(c => c.Type == "tenant_id" && c.Value == studio.ToString());
        jwt.Claims.Should().Contain(c => c.Type == RefreshTokens.SessionIdClaim && c.Value == sessionA.ToString());
        (await CanRenewAsync(r, refreshA)).Should().BeFalse("the switch replaced this device's token");
        (await CanRenewAsync(r, renewed!)).Should().BeTrue();
        (await CanRenewAsync(r, refreshB)).Should().BeTrue("the other device is untouched by a studio switch");
    }

    [Fact]
    public async Task SwitchingStudio_FromADeviceWithNoSession_StartsOne()
    {
        Rig r = await BuildAsync();
        (_, Guid userId) = await NewUserAsync(r);
        Guid studio = Guid.NewGuid();
        await r.Identity.EnsureTenantClaimAsync(userId, studio, default);

        r.Device.SessionId = null;
        (bool ok, _, string? refresh, _) = await r.Identity.IssueTokensForTenantAsync(userId, studio, default);

        ok.Should().BeTrue();
        (await SessionsAsync(userId)).Should().ContainSingle();
        (await CanRenewAsync(r, refresh!)).Should().BeTrue();
    }

    // ── SESS1: a device whose session ended gets no new tokens ────────────────────────────────────────────────────

    [Fact]
    public async Task IsCallerSessionEnded_IsTrue_ForASignedOutDevice()
    {
        Rig r = await BuildAsync();
        (string email, Guid userId) = await NewUserAsync(r);
        (_, _, Guid sessionId) = await SignInAsync(r, email, "Chrome on Windows");
        await r.Identity.SignOutAsync(userId, sessionId, default);

        r.Device.SessionId = sessionId;
        (await r.Identity.IsCallerSessionEndedAsync(userId, default)).Should().BeTrue();
    }

    [Fact]
    public async Task IsCallerSessionEnded_IsTrue_ForADeviceSignedOutFromAnotherDevice()
    {
        Rig r = await BuildAsync();
        (string email, Guid userId) = await NewUserAsync(r);
        (_, _, Guid sessionA) = await SignInAsync(r, email, "Chrome on Windows");
        (_, _, Guid sessionB) = await SignInAsync(r, email, "Safari on iOS");
        await r.Identity.RevokeSessionAsync(userId, sessionB, sessionA, default);

        r.Device.SessionId = sessionA;
        (await r.Identity.IsCallerSessionEndedAsync(userId, default)).Should().BeTrue("revoked from the devices page");
        r.Device.SessionId = sessionB;
        (await r.Identity.IsCallerSessionEndedAsync(userId, default)).Should().BeFalse("the device that did it is still in");
    }

    [Fact]
    public async Task IsCallerSessionEnded_IsTrue_ForASessionPastItsPeriod()
    {
        Rig r = await BuildAsync();
        (string email, Guid userId) = await NewUserAsync(r);
        (_, _, Guid sessionId) = await SignInAsync(r, email, "Chrome on Windows");

        r.Clock.UtcNow = r.Clock.UtcNow.AddDays(31);
        r.Device.SessionId = sessionId;
        (await r.Identity.IsCallerSessionEndedAsync(userId, default)).Should().BeTrue();
    }

    [Fact]
    public async Task IsCallerSessionEnded_IsTrue_ForAnotherUsersSession()
    {
        Rig r = await BuildAsync();
        (_, Guid userId) = await NewUserAsync(r);
        (string otherEmail, _) = await NewUserAsync(r);
        (_, _, Guid otherSession) = await SignInAsync(r, otherEmail, "Firefox on Linux");

        r.Device.SessionId = otherSession;
        (await r.Identity.IsCallerSessionEndedAsync(userId, default)).Should().BeTrue("a session is only ever its own user's");
    }

    [Fact]
    public async Task IsCallerSessionEnded_IsFalse_ForALiveSession_AndForATokenThatNamesNone()
    {
        Rig r = await BuildAsync();
        (string email, Guid userId) = await NewUserAsync(r);
        (_, _, Guid sessionId) = await SignInAsync(r, email, "Chrome on Windows");

        r.Device.SessionId = sessionId;
        (await r.Identity.IsCallerSessionEndedAsync(userId, default)).Should().BeFalse();
        // A token from before sessions existed (or an impersonation token) names none: it works until it expires.
        r.Device.SessionId = null;
        (await r.Identity.IsCallerSessionEndedAsync(userId, default)).Should().BeFalse();
        r.Log.Entries.Should().BeEmpty("nothing was refused");
    }

    [Fact]
    public async Task SwitchingStudio_FromASignedOutDevice_IsRefused_AndWritesNothing()
    {
        Rig r = await BuildAsync();
        (string email, Guid userId) = await NewUserAsync(r);
        (_, string refresh, Guid sessionId) = await SignInAsync(r, email, "Chrome on Windows");
        Guid studio = Guid.NewGuid();
        await r.Identity.EnsureTenantClaimAsync(userId, studio, default);
        await r.Identity.SignOutAsync(userId, sessionId, default);

        r.Device.SessionId = sessionId;
        Func<Task> act = () => r.Identity.IssueTokensForTenantAsync(userId, studio, default);

        await act.Should().ThrowAsync<SessionEndedException>();
        List<UserSession> sessions = await SessionsAsync(userId);
        sessions.Should().ContainSingle("before SESS1 a second, brand-new session was started here")
            .Which.RevokedAt.Should().NotBeNull();
        (await r.Identity.GetActiveTenantIdAsync(userId, default)).Should().NotBe(studio, "the active studio is not changed either");
        (await CanRenewAsync(r, refresh)).Should().BeFalse();

        // Ids only.
        string line = r.Log.Messages(LogLevel.Information).Should().ContainSingle().Subject;
        line.Should().Contain(sessionId.ToString()).And.Contain(userId.ToString()).And.NotContain(email);
    }

    // ── The token from before sessions ────────────────────────────────────────────────────────────────────────────

    private static async Task<string> GiveLegacyTokenAsync(Rig r, Guid userId, DateTimeOffset? issuedAt)
    {
        IdentityUser user = (await r.Users.FindByIdAsync(userId.ToString()))!;
        string token = $"{user.Id}.{RefreshTokens.NewRandomPart()}";
        await r.Users.SetAuthenticationTokenAsync(user, "App", "RefreshToken", token);
        if (issuedAt is DateTimeOffset at)
            await r.Users.SetAuthenticationTokenAsync(user, "App", "RefreshTokenIssuedAt",
                at.ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture));
        return token;
    }

    [Fact]
    public async Task TheOldSingleToken_WorksOnce_AndBecomesASession()
    {
        Rig r = await BuildAsync();
        (_, Guid userId) = await NewUserAsync(r);
        string legacy = await GiveLegacyTokenAsync(r, userId, DateTimeOffset.UtcNow.AddDays(-10));

        r.Device.DeviceLabel = "Edge on Windows";
        (bool ok, string? access, string? renewed, _) = await r.Identity.RefreshTokenAsync(legacy);

        ok.Should().BeTrue("the deploy signs nobody out");
        RefreshTokens.TryParse(renewed, out Guid sessionId, out _).Should().BeTrue();
        UserSession session = (await SessionsAsync(userId)).Should().ContainSingle().Subject;
        session.Id.Should().Be(sessionId);
        session.DeviceLabel.Should().Be("Edge on Windows");
        new JwtSecurityTokenHandler().ReadJwtToken(access).Claims
            .Should().Contain(c => c.Type == RefreshTokens.SessionIdClaim && c.Value == sessionId.ToString());

        IdentityUser user = (await r.Users.FindByIdAsync(userId.ToString()))!;
        (await r.Users.GetAuthenticationTokenAsync(user, "App", "RefreshToken")).Should().BeNull("the clear-text token is deleted");
        (await CanRenewAsync(r, legacy)).Should().BeFalse("once");
        (await SessionsAsync(userId)).Should().ContainSingle("a second try starts no second session");
        (await CanRenewAsync(r, renewed!)).Should().BeTrue();
    }

    [Fact]
    public async Task TheOldSingleToken_PastItsPeriod_IsRefusedAndRemoved()
    {
        Rig r = await BuildAsync();
        (_, Guid userId) = await NewUserAsync(r);
        string legacy = await GiveLegacyTokenAsync(r, userId, DateTimeOffset.UtcNow.AddDays(-31));

        (await CanRenewAsync(r, legacy)).Should().BeFalse();

        IdentityUser user = (await r.Users.FindByIdAsync(userId.ToString()))!;
        (await r.Users.GetAuthenticationTokenAsync(user, "App", "RefreshToken")).Should().BeNull();
        (await SessionsAsync(userId)).Should().BeEmpty();
    }

    [Fact]
    public async Task TheOldestTokens_WithNoIssueTime_AreStillAcceptedOnce()
    {
        Rig r = await BuildAsync();
        (_, Guid userId) = await NewUserAsync(r);
        string legacy = await GiveLegacyTokenAsync(r, userId, issuedAt: null);

        (await CanRenewAsync(r, legacy)).Should().BeTrue();
        (await SessionsAsync(userId)).Should().ContainSingle();
    }

    [Fact]
    public async Task AWrongOldToken_IsRefused_AndTheRealOneStillWorks()
    {
        Rig r = await BuildAsync();
        (_, Guid userId) = await NewUserAsync(r);
        string legacy = await GiveLegacyTokenAsync(r, userId, DateTimeOffset.UtcNow);

        (await CanRenewAsync(r, $"{userId}.{RefreshTokens.NewRandomPart()}")).Should().BeFalse();
        (await CanRenewAsync(r, legacy)).Should().BeTrue();
    }

    // ── Cleanup ───────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task TheCleanupJob_DeletesSessionsThatEndedOverThirtyDaysAgo_AndKeepsTheRest()
    {
        Guid userId = Guid.NewGuid();
        DateTime now = DateTime.UtcNow;
        UserSession Make(string label, DateTime expiresAt, DateTime? revokedAt) => new()
        {
            UserId = userId,
            TokenHash = RefreshTokens.Hash(RefreshTokens.NewRandomPart()),
            CreatedAt = now.AddDays(-90),
            LastUsedAt = now.AddDays(-90),
            ExpiresAt = expiresAt,
            RevokedAt = revokedAt,
            DeviceLabel = label,
        };
        await using (AppDbContext seed = fixture.CreateDbContext(Guid.Empty))
        {
            seed.UserSessions.AddRange(
                Make("live", now.AddDays(10), null),
                Make("expired yesterday", now.AddDays(-1), null),
                Make("expired long ago", now.AddDays(-31), null),
                Make("signed out last week", now.AddDays(10), now.AddDays(-7)),
                Make("signed out long ago", now.AddDays(10), now.AddDays(-31)));
            await seed.SaveChangesAsync();
        }

        ListLogger<UserSessionCleanupJob> log = new();
        await using (AppDbContext db = fixture.CreateDbContext(Guid.Empty))
            await new UserSessionCleanupJob(db, TimeProvider.System, log).RunAsync();

        (await SessionsAsync(userId)).Select(s => s.DeviceLabel)
            .Should().BeEquivalentTo("live", "expired yesterday", "signed out last week");
        log.Messages(LogLevel.Information).Should().ContainSingle("one line per run");
    }
}
