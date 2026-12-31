using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Infrastructure.Services;

namespace Pena_e_Arte.IntegrationTests.Infrastructure;

[Collection("Database")]
public class IdentityServiceTests(DatabaseFixture fixture)
{
    private static readonly IConfiguration Config = new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Jwt:SecretKey"] = "test-secret-key-must-be-at-least-32-chars!",
            ["Jwt:Issuer"] = "test-issuer",
            ["Jwt:Audience"] = "test-audience",
            ["Jwt:AccessTokenExpiryMinutes"] = "15"
        })
        .Build();

    private IdentityService CreateSut(UserManager<IdentityUser> userManager) =>
        TestIdentity.Create(userManager, Config, fixture);

    private async Task<UserManager<IdentityUser>> BuildUserManagerAsync()
    {
        ServiceCollection services = new();

        services.AddDbContext<AppDbContext>(opts =>
            opts.UseTestMySql(fixture.ConnectionString));
        services.AddScoped<Microsoft.AspNetCore.Http.IHttpContextAccessor,
                           Microsoft.AspNetCore.Http.HttpContextAccessor>();
        services.AddScoped<Pena_e_Arte.Domain.Interfaces.ICurrentTenant, CurrentTenantService>();
        services.AddDataProtection();

        services.AddIdentityCore<IdentityUser>(options =>
            options.Password.RequireNonAlphanumeric = false)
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

    [Fact]
    public async Task CreateUserAsync_ValidCredentials_ReturnsSuccess()
    {
        UserManager<IdentityUser> um = await BuildUserManagerAsync();
        IdentityService sut = CreateSut(um);

        (bool success, Guid _, string[] errors) = await sut.CreateUserAsync(
            UniqueEmail(), "Password1!", "owner", Guid.NewGuid());

        success.Should().BeTrue();
        errors.Should().BeEmpty();
    }

    [Fact]
    public async Task CreateUserAsync_DuplicateEmail_ReturnsFalseWithErrors()
    {
        UserManager<IdentityUser> um = await BuildUserManagerAsync();
        IdentityService sut = CreateSut(um);
        string email = UniqueEmail();

        await sut.CreateUserAsync(email, "Password1!", "owner", Guid.NewGuid());
        (bool success, Guid _, string[] errors) = await sut.CreateUserAsync(email, "Password1!", "owner", Guid.NewGuid());

        success.Should().BeFalse();
        errors.Should().NotBeEmpty();
    }

    [Fact]
    public async Task CreateUserAsync_WeakPassword_ReturnsFalseWithErrors()
    {
        UserManager<IdentityUser> um = await BuildUserManagerAsync();
        IdentityService sut = CreateSut(um);

        (bool success, Guid _, string[] errors) = await sut.CreateUserAsync(UniqueEmail(), "123", "owner", Guid.NewGuid());

        success.Should().BeFalse();
        errors.Should().NotBeEmpty();
    }

    [Fact]
    public async Task CreateUserAsync_ValidUser_AssignsRoleCorrectly()
    {
        UserManager<IdentityUser> um = await BuildUserManagerAsync();
        IdentityService sut = CreateSut(um);
        string email = UniqueEmail();

        await sut.CreateUserAsync(email, "Password1!", "artist", Guid.NewGuid());

        IdentityUser? user = await um.FindByEmailAsync(email);
        IList<string> roles = await um.GetRolesAsync(user!);
        roles.Should().Contain("artist");
    }

    [Fact]
    public async Task GetUserRolesAsync_ExistingUser_ReturnsAssignedRoles()
    {
        UserManager<IdentityUser> um = await BuildUserManagerAsync();
        IdentityService sut = CreateSut(um);
        string email = UniqueEmail();

        (bool _, Guid userId, string[] _) = await sut.CreateUserAsync(email, "Password1!", "owner", Guid.NewGuid());

        IReadOnlyList<string> roles = await sut.GetUserRolesAsync(userId, default);

        roles.Should().Contain("owner");
    }

    [Fact]
    public async Task GetUserRolesAsync_NoSuchUser_ReturnsEmpty()
    {
        UserManager<IdentityUser> um = await BuildUserManagerAsync();
        IdentityService sut = CreateSut(um);

        IReadOnlyList<string> roles = await sut.GetUserRolesAsync(Guid.NewGuid(), default);

        roles.Should().BeEmpty();
    }

    [Fact]
    public async Task CreateUserAsync_ValidUser_AddsTenantIdClaim()
    {
        UserManager<IdentityUser> um = await BuildUserManagerAsync();
        IdentityService sut = CreateSut(um);
        string email = UniqueEmail();
        Guid studioId = Guid.NewGuid();

        await sut.CreateUserAsync(email, "Password1!", "owner", studioId);

        IdentityUser? user = await um.FindByEmailAsync(email);
        IList<Claim> claims = await um.GetClaimsAsync(user!);
        claims.Should().Contain(c => c.Type == "tenant_id" && c.Value == studioId.ToString());
    }

    [Fact]
    public async Task LoginAsync_ValidCredentials_ReturnsToken()
    {
        UserManager<IdentityUser> um = await BuildUserManagerAsync();
        IdentityService sut = CreateSut(um);
        string email = UniqueEmail();
        await sut.CreateUserAsync(email, "Password1!", "client", Guid.NewGuid());

        (bool success, string? token, _, string? error, _) = await sut.LoginAsync(email, "Password1!");

        success.Should().BeTrue();
        token.Should().NotBeNullOrEmpty();
        error.Should().BeNull();
    }

    [Fact]
    public async Task LoginAsync_WrongPassword_ReturnsFalse()
    {
        UserManager<IdentityUser> um = await BuildUserManagerAsync();
        IdentityService sut = CreateSut(um);
        string email = UniqueEmail();
        await sut.CreateUserAsync(email, "Password1!", "client", Guid.NewGuid());

        (bool success, _, _, string? error, _) = await sut.LoginAsync(email, "WrongPassword!");

        success.Should().BeFalse();
        error.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public async Task LoginAsync_NonExistentUser_ReturnsFalse()
    {
        UserManager<IdentityUser> um = await BuildUserManagerAsync();
        IdentityService sut = CreateSut(um);

        (bool success, _, _, _, _) = await sut.LoginAsync("nobody@example.com", "Password1!");

        success.Should().BeFalse();
    }

    [Fact]
    public async Task LoginAsync_ValidCredentials_TokenContainsSubClaim()
    {
        UserManager<IdentityUser> um = await BuildUserManagerAsync();
        IdentityService sut = CreateSut(um);
        string email = UniqueEmail();
        await sut.CreateUserAsync(email, "Password1!", "owner", Guid.NewGuid());

        (_, string? token, _, _, _) = await sut.LoginAsync(email, "Password1!");

        JwtSecurityToken jwt = new JwtSecurityTokenHandler().ReadJwtToken(token);
        jwt.Claims.Should().Contain(c => c.Type == JwtRegisteredClaimNames.Sub);
    }

    [Fact]
    public async Task LoginAsync_ValidCredentials_TokenContainsEmailClaim()
    {
        UserManager<IdentityUser> um = await BuildUserManagerAsync();
        IdentityService sut = CreateSut(um);
        string email = UniqueEmail();
        await sut.CreateUserAsync(email, "Password1!", "owner", Guid.NewGuid());

        (_, string? token, _, _, _) = await sut.LoginAsync(email, "Password1!");

        JwtSecurityToken jwt = new JwtSecurityTokenHandler().ReadJwtToken(token);
        jwt.Claims.Should().Contain(c =>
            c.Type == JwtRegisteredClaimNames.Email && c.Value == email);
    }

    [Fact]
    public async Task LoginAsync_ValidCredentials_TokenContainsRoleClaim()
    {
        UserManager<IdentityUser> um = await BuildUserManagerAsync();
        IdentityService sut = CreateSut(um);
        string email = UniqueEmail();
        await sut.CreateUserAsync(email, "Password1!", "artist", Guid.NewGuid());

        (_, string? token, _, _, _) = await sut.LoginAsync(email, "Password1!");

        JwtSecurityToken jwt = new JwtSecurityTokenHandler().ReadJwtToken(token);
        jwt.Claims.Should().Contain(c => c.Type == ClaimTypes.Role && c.Value == "artist");
    }

    [Fact]
    public async Task LoginAsync_ValidCredentials_TokenContainsTenantIdClaim()
    {
        UserManager<IdentityUser> um = await BuildUserManagerAsync();
        IdentityService sut = CreateSut(um);
        string email = UniqueEmail();
        Guid studioId = Guid.NewGuid();
        await sut.CreateUserAsync(email, "Password1!", "owner", studioId);

        (_, string? token, _, _, _) = await sut.LoginAsync(email, "Password1!");

        JwtSecurityToken jwt = new JwtSecurityTokenHandler().ReadJwtToken(token);
        jwt.Claims.Should().Contain(c =>
            c.Type == "tenant_id" && c.Value == studioId.ToString());
    }

    [Fact]
    public async Task LoginAsync_ValidCredentials_TokenExpiryIsCorrect()
    {
        UserManager<IdentityUser> um = await BuildUserManagerAsync();
        IdentityService sut = CreateSut(um);
        string email = UniqueEmail();
        await sut.CreateUserAsync(email, "Password1!", "client", Guid.NewGuid());

        (_, string? token, _, _, _) = await sut.LoginAsync(email, "Password1!");

        JwtSecurityToken jwt = new JwtSecurityTokenHandler().ReadJwtToken(token);
        jwt.ValidTo.Should().BeCloseTo(DateTime.UtcNow.AddMinutes(15), TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task CreateUserAsync_ValidUser_SetsActiveTenantIdToken()
    {
        UserManager<IdentityUser> um = await BuildUserManagerAsync();
        IdentityService sut = CreateSut(um);
        string email = UniqueEmail();
        Guid studioId = Guid.NewGuid();

        await sut.CreateUserAsync(email, "Password1!", "client", studioId);

        IdentityUser user = (await um.FindByEmailAsync(email))!;
        string? stored = await um.GetAuthenticationTokenAsync(user, "App", "ActiveTenantId");
        stored.Should().Be(studioId.ToString());
    }

    [Fact]
    public async Task IssueTokensForTenantAsync_UserWithTwoStudioClaims_TokenContainsOnlyActiveOne()
    {
        UserManager<IdentityUser> um = await BuildUserManagerAsync();
        IdentityService sut = CreateSut(um);
        string email = UniqueEmail();
        Guid studioA = Guid.NewGuid();
        Guid studioB = Guid.NewGuid();

        await sut.CreateUserAsync(email, "Password1!", "client", studioA);
        IdentityUser user = (await um.FindByEmailAsync(email))!;
        Guid userId = Guid.Parse(user.Id);
        await sut.EnsureTenantClaimAsync(userId, studioB, default);

        (bool success, string? accessToken, string? refreshToken, string? error) =
            await sut.IssueTokensForTenantAsync(userId, studioB, default);

        success.Should().BeTrue();
        JwtSecurityToken jwt = new JwtSecurityTokenHandler().ReadJwtToken(accessToken);
        jwt.Claims.Where(c => c.Type == "tenant_id").Should().ContainSingle()
            .Which.Value.Should().Be(studioB.ToString());
    }

    [Fact]
    public async Task RefreshTokenAsync_AfterSwitchingStudio_PreservesActiveStudio()
    {
        UserManager<IdentityUser> um = await BuildUserManagerAsync();
        IdentityService sut = CreateSut(um);
        string email = UniqueEmail();
        Guid studioA = Guid.NewGuid();
        Guid studioB = Guid.NewGuid();

        await sut.CreateUserAsync(email, "Password1!", "client", studioA);
        IdentityUser user = (await um.FindByEmailAsync(email))!;
        Guid userId = Guid.Parse(user.Id);
        await sut.EnsureTenantClaimAsync(userId, studioB, default);
        (_, _, string? refreshToken, _) = await sut.IssueTokensForTenantAsync(userId, studioB, default);

        (bool success, string? newAccessToken, _, _) = await sut.RefreshTokenAsync(refreshToken!);

        success.Should().BeTrue();
        JwtSecurityToken jwt = new JwtSecurityTokenHandler().ReadJwtToken(newAccessToken);
        jwt.Claims.Should().Contain(c => c.Type == "tenant_id" && c.Value == studioB.ToString());
    }

    [Fact]
    public async Task LoginAsync_LegacyUserWithNoActiveTenantToken_StillGetsSingleTenantClaim()
    {
        // Regression: accounts created before "ActiveTenantId" tracking existed must be
        // completely unaffected — GenerateJwt falls back to the first stored claim.
        UserManager<IdentityUser> um = await BuildUserManagerAsync();
        IdentityService sut = CreateSut(um);
        string email = UniqueEmail();
        Guid studioId = Guid.NewGuid();
        IdentityUser user = new() { UserName = email, Email = email };
        await um.CreateAsync(user, "Password1!");
        await um.AddToRoleAsync(user, "owner");
        await um.AddClaimAsync(user, new Claim("tenant_id", studioId.ToString()));
        // Deliberately no "ActiveTenantId" auth token — simulates a pre-migration account.

        (bool success, string? token, _, _, _) = await sut.LoginAsync(email, "Password1!");

        success.Should().BeTrue();
        JwtSecurityToken jwt = new JwtSecurityTokenHandler().ReadJwtToken(token);
        jwt.Claims.Should().ContainSingle(c => c.Type == "tenant_id")
            .Which.Value.Should().Be(studioId.ToString());
    }

    [Fact]
    public async Task EnsureTenantClaimAsync_CalledTwiceForSameStudio_DoesNotDuplicateClaim()
    {
        UserManager<IdentityUser> um = await BuildUserManagerAsync();
        IdentityService sut = CreateSut(um);
        string email = UniqueEmail();
        Guid studioId = Guid.NewGuid();
        await sut.CreateUserAsync(email, "Password1!", "client", studioId);
        IdentityUser user = (await um.FindByEmailAsync(email))!;
        Guid userId = Guid.Parse(user.Id);

        await sut.EnsureTenantClaimAsync(userId, studioId, default);
        await sut.EnsureTenantClaimAsync(userId, studioId, default);

        IList<Claim> claims = await um.GetClaimsAsync(user);
        claims.Count(c => c.Type == "tenant_id" && c.Value == studioId.ToString()).Should().Be(1);
    }

    [Fact]
    public async Task GetTenantIdsAsync_UserWithTwoStudios_ReturnsBoth()
    {
        UserManager<IdentityUser> um = await BuildUserManagerAsync();
        IdentityService sut = CreateSut(um);
        string email = UniqueEmail();
        Guid studioA = Guid.NewGuid();
        Guid studioB = Guid.NewGuid();
        await sut.CreateUserAsync(email, "Password1!", "client", studioA);
        IdentityUser user = (await um.FindByEmailAsync(email))!;
        Guid userId = Guid.Parse(user.Id);
        await sut.EnsureTenantClaimAsync(userId, studioB, default);

        IReadOnlyList<Guid> tenantIds = await sut.GetTenantIdsAsync(userId, default);

        tenantIds.Should().BeEquivalentTo([studioA, studioB]);
    }

    [Fact]
    public async Task GenerateChangeEmailTokenAsync_CorrectPassword_ReturnsToken()
    {
        UserManager<IdentityUser> um = await BuildUserManagerAsync();
        IdentityService sut = CreateSut(um);
        string email = UniqueEmail();
        Guid userId = (await CreateAndFetchUserAsync(sut, um, email)).Item2;

        (bool success, string? token, string[] errors, bool emailTaken) =
            await sut.GenerateChangeEmailTokenAsync(userId, "Password1!", UniqueEmail(), default);

        success.Should().BeTrue();
        token.Should().NotBeNullOrEmpty();
        errors.Should().BeEmpty();
        emailTaken.Should().BeFalse();
    }

    [Fact]
    public async Task GenerateChangeEmailTokenAsync_WrongPassword_ReturnsFalse()
    {
        UserManager<IdentityUser> um = await BuildUserManagerAsync();
        IdentityService sut = CreateSut(um);
        string email = UniqueEmail();
        Guid userId = (await CreateAndFetchUserAsync(sut, um, email)).Item2;

        (bool success, string? token, string[] errors, bool emailTaken) =
            await sut.GenerateChangeEmailTokenAsync(userId, "WrongPassword!", UniqueEmail(), default);

        success.Should().BeFalse();
        token.Should().BeNull();
        errors.Should().NotBeEmpty();
        emailTaken.Should().BeFalse();
    }

    [Fact]
    public async Task GenerateChangeEmailTokenAsync_NewEmailAlreadyRegistered_ReturnsEmailTaken()
    {
        UserManager<IdentityUser> um = await BuildUserManagerAsync();
        IdentityService sut = CreateSut(um);
        string otherEmail = UniqueEmail();
        await sut.CreateUserAsync(otherEmail, "Password1!", "client", Guid.NewGuid());
        Guid userId = (await CreateAndFetchUserAsync(sut, um, UniqueEmail())).Item2;

        (bool success, _, _, bool emailTaken) =
            await sut.GenerateChangeEmailTokenAsync(userId, "Password1!", otherEmail, default);

        success.Should().BeFalse();
        emailTaken.Should().BeTrue();
    }

    [Fact]
    public async Task ConfirmChangeEmailAsync_ValidToken_UpdatesEmailAndUserName()
    {
        UserManager<IdentityUser> um = await BuildUserManagerAsync();
        IdentityService sut = CreateSut(um);
        (string _, Guid userId) = await CreateAndFetchUserAsync(sut, um, UniqueEmail());
        string newEmail = UniqueEmail();
        (_, string? token, _, _) = await sut.GenerateChangeEmailTokenAsync(userId, "Password1!", newEmail, default);

        (bool success, string[] errors, bool tokenInvalid, bool emailTaken) =
            await sut.ConfirmChangeEmailAsync(userId, newEmail, token!, default);

        success.Should().BeTrue();
        errors.Should().BeEmpty();
        tokenInvalid.Should().BeFalse();
        emailTaken.Should().BeFalse();

        IdentityUser updated = (await um.FindByIdAsync(userId.ToString()))!;
        updated.Email.Should().Be(newEmail);
        updated.UserName.Should().Be(newEmail);
    }

    [Fact]
    public async Task ConfirmChangeEmailAsync_ValidToken_AllowsLoginWithNewEmail()
    {
        UserManager<IdentityUser> um = await BuildUserManagerAsync();
        IdentityService sut = CreateSut(um);
        (string _, Guid userId) = await CreateAndFetchUserAsync(sut, um, UniqueEmail());
        string newEmail = UniqueEmail();
        (_, string? token, _, _) = await sut.GenerateChangeEmailTokenAsync(userId, "Password1!", newEmail, default);
        await sut.ConfirmChangeEmailAsync(userId, newEmail, token!, default);

        (bool success, string? loginToken, _, string? error, _) = await sut.LoginAsync(newEmail, "Password1!");

        success.Should().BeTrue();
        loginToken.Should().NotBeNullOrEmpty();
        error.Should().BeNull();
    }

    [Fact]
    public async Task ConfirmChangeEmailAsync_BogusToken_ReturnsTokenInvalid()
    {
        UserManager<IdentityUser> um = await BuildUserManagerAsync();
        IdentityService sut = CreateSut(um);
        (string _, Guid userId) = await CreateAndFetchUserAsync(sut, um, UniqueEmail());

        (bool success, _, bool tokenInvalid, _) =
            await sut.ConfirmChangeEmailAsync(userId, UniqueEmail(), "not-a-real-token", default);

        success.Should().BeFalse();
        tokenInvalid.Should().BeTrue();
    }

    [Fact]
    public async Task ConfirmChangeEmailAsync_EmailClaimedByAnotherAccountSinceRequest_ReturnsEmailTaken()
    {
        UserManager<IdentityUser> um = await BuildUserManagerAsync();
        IdentityService sut = CreateSut(um);
        (string _, Guid userId) = await CreateAndFetchUserAsync(sut, um, UniqueEmail());
        string contestedEmail = UniqueEmail();
        (_, string? token, _, _) = await sut.GenerateChangeEmailTokenAsync(userId, "Password1!", contestedEmail, default);

        // Someone else registers the same address after the token was issued but before it's confirmed.
        await sut.CreateUserAsync(contestedEmail, "Password1!", "client", Guid.NewGuid());

        (bool success, _, bool tokenInvalid, bool emailTaken) =
            await sut.ConfirmChangeEmailAsync(userId, contestedEmail, token!, default);

        success.Should().BeFalse();
        tokenInvalid.Should().BeFalse();
        emailTaken.Should().BeTrue();
    }

    [Fact]
    public async Task SwapRoleAsync_OwnerToArtist_RemovesOldRoleAndAddsNew()
    {
        UserManager<IdentityUser> um = await BuildUserManagerAsync();
        IdentityService sut = CreateSut(um);
        string email = UniqueEmail();
        (_, Guid userId, _) = await sut.CreateUserAsync(email, "Password1!", "owner", Guid.NewGuid());

        await sut.SwapRoleAsync(userId, "owner", "artist", default);

        IReadOnlyList<string> roles = await sut.GetUserRolesAsync(userId, default);
        roles.Should().Contain("artist");
        roles.Should().NotContain("owner");
    }

    [Fact]
    public async Task SwapRoleAsync_CalledTwice_IsIdempotent()
    {
        UserManager<IdentityUser> um = await BuildUserManagerAsync();
        IdentityService sut = CreateSut(um);
        string email = UniqueEmail();
        (_, Guid userId, _) = await sut.CreateUserAsync(email, "Password1!", "owner", Guid.NewGuid());

        await sut.SwapRoleAsync(userId, "owner", "artist", default);
        Func<Task> act = () => sut.SwapRoleAsync(userId, "owner", "artist", default);

        await act.Should().NotThrowAsync();
        IReadOnlyList<string> roles = await sut.GetUserRolesAsync(userId, default);
        roles.Should().BeEquivalentTo(["artist"]);
    }

    [Fact]
    public async Task IssueImpersonationTokenAsync_ValidAdmin_TokenKeepsAdminRole()
    {
        UserManager<IdentityUser> um = await BuildUserManagerAsync();
        IdentityService sut = CreateSut(um);
        string email = UniqueEmail();
        (_, Guid adminUserId, _) = await sut.CreateUserAsync(email, "Password1!", "admin", null);
        Guid targetStudioId = Guid.NewGuid();
        Guid sessionId = Guid.NewGuid();

        (bool success, string? accessToken, string? error) =
            await sut.IssueImpersonationTokenAsync(adminUserId, targetStudioId, sessionId, DateTime.UtcNow.AddMinutes(45));

        success.Should().BeTrue();
        error.Should().BeNull();
        JwtSecurityToken jwt = new JwtSecurityTokenHandler().ReadJwtToken(accessToken);
        jwt.Claims.Should().Contain(c => c.Type == ClaimTypes.Role && c.Value == "admin");
    }

    [Fact]
    public async Task IssueImpersonationTokenAsync_SetsTenantIdToTargetStudio()
    {
        UserManager<IdentityUser> um = await BuildUserManagerAsync();
        IdentityService sut = CreateSut(um);
        string email = UniqueEmail();
        (_, Guid adminUserId, _) = await sut.CreateUserAsync(email, "Password1!", "admin", null);
        Guid targetStudioId = Guid.NewGuid();

        (_, string? accessToken, _) = await sut.IssueImpersonationTokenAsync(
            adminUserId, targetStudioId, Guid.NewGuid(), DateTime.UtcNow.AddMinutes(45));

        JwtSecurityToken jwt = new JwtSecurityTokenHandler().ReadJwtToken(accessToken);
        jwt.Claims.Where(c => c.Type == "tenant_id").Should().ContainSingle()
            .Which.Value.Should().Be(targetStudioId.ToString());
    }

    [Fact]
    public async Task IssueImpersonationTokenAsync_CarriesImpClaimWithSessionId()
    {
        UserManager<IdentityUser> um = await BuildUserManagerAsync();
        IdentityService sut = CreateSut(um);
        string email = UniqueEmail();
        (_, Guid adminUserId, _) = await sut.CreateUserAsync(email, "Password1!", "admin", null);
        Guid sessionId = Guid.NewGuid();

        (_, string? accessToken, _) = await sut.IssueImpersonationTokenAsync(
            adminUserId, Guid.NewGuid(), sessionId, DateTime.UtcNow.AddMinutes(45));

        JwtSecurityToken jwt = new JwtSecurityTokenHandler().ReadJwtToken(accessToken);
        jwt.Claims.Should().Contain(c => c.Type == "imp" && c.Value == sessionId.ToString());
    }

    [Fact]
    public async Task IssueImpersonationTokenAsync_SubClaimStaysRealAdminId()
    {
        UserManager<IdentityUser> um = await BuildUserManagerAsync();
        IdentityService sut = CreateSut(um);
        string email = UniqueEmail();
        (_, Guid adminUserId, _) = await sut.CreateUserAsync(email, "Password1!", "admin", null);

        (_, string? accessToken, _) = await sut.IssueImpersonationTokenAsync(
            adminUserId, Guid.NewGuid(), Guid.NewGuid(), DateTime.UtcNow.AddMinutes(45));

        JwtSecurityToken jwt = new JwtSecurityTokenHandler().ReadJwtToken(accessToken);
        jwt.Claims.Should().Contain(c => c.Type == JwtRegisteredClaimNames.Sub && c.Value == adminUserId.ToString());
    }

    [Fact]
    public async Task IssueImpersonationTokenAsync_ExpiryIsCappedToSessionExpiryNotStandardAccessTokenLifetime()
    {
        UserManager<IdentityUser> um = await BuildUserManagerAsync();
        IdentityService sut = CreateSut(um);
        string email = UniqueEmail();
        (_, Guid adminUserId, _) = await sut.CreateUserAsync(email, "Password1!", "admin", null);
        // Config's Jwt:AccessTokenExpiryMinutes is 15 — a 45-minute session cap must NOT be
        // truncated down to that standard lifetime.
        DateTime sessionExpiresAt = DateTime.UtcNow.AddMinutes(45);

        (_, string? accessToken, _) = await sut.IssueImpersonationTokenAsync(
            adminUserId, Guid.NewGuid(), Guid.NewGuid(), sessionExpiresAt);

        JwtSecurityToken jwt = new JwtSecurityTokenHandler().ReadJwtToken(accessToken);
        jwt.ValidTo.Should().BeCloseTo(sessionExpiresAt, TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task IssueImpersonationTokenAsync_NoSuchAdmin_ReturnsFalse()
    {
        UserManager<IdentityUser> um = await BuildUserManagerAsync();
        IdentityService sut = CreateSut(um);

        (bool success, string? accessToken, string? error) = await sut.IssueImpersonationTokenAsync(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), DateTime.UtcNow.AddMinutes(45));

        success.Should().BeFalse();
        accessToken.Should().BeNull();
        error.Should().NotBeNullOrEmpty();
    }

    private static async Task<(string Email, Guid UserId)> CreateAndFetchUserAsync(
        IdentityService sut, UserManager<IdentityUser> um, string email)
    {
        await sut.CreateUserAsync(email, "Password1!", "client", Guid.NewGuid());
        IdentityUser user = (await um.FindByEmailAsync(email))!;
        return (email, Guid.Parse(user.Id));
    }

    private static string UniqueEmail() => $"user-{Guid.NewGuid():N}@test.com";

    // ── Whose account an address is ─────────────────────────────────────────────

    [Fact]
    public async Task AnAddressThatOnlyLooksTheSame_IsNotThisAccounts()
    {
        UserManager<IdentityUser> um = await BuildUserManagerAsync();
        IdentityService sut = CreateSut(um);
        (string email, Guid userId) = await CreateAndFetchUserAsync(sut, um, UniqueEmail());
        (_, Guid otherId) = await CreateAndFetchUserAsync(sut, um, UniqueEmail());
        string lookalike = email.Replace("@test.com", "@tèst.com", StringComparison.Ordinal);
        (await um.FindByEmailAsync(lookalike)).Should().NotBeNull("the database's own comparison ignores the accent");

        (await sut.LoginAsync(lookalike, "Password1!")).Success.Should().BeFalse();
        (await sut.GeneratePasswordResetTokenAsync(lookalike)).Token.Should().BeNull();
        (_, string? reset, _) = await sut.GeneratePasswordResetTokenAsync(email);
        (await sut.ResetPasswordAsync(lookalike, reset!, "Another2!")).TokenInvalid.Should().BeTrue();
        (await sut.LoginWithVerifiedEmailAsync(lookalike)).Success.Should().BeFalse();
        (await sut.GetUserIdByEmailAsync(lookalike, default)).Should().BeNull();

        (await sut.GenerateChangeEmailTokenAsync(otherId, "Password1!", lookalike, default)).EmailTaken
            .Should().BeTrue("an address that looks like an account's isn't free");
        (await sut.GetUserIdByEmailAsync(email.ToUpperInvariant(), default)).Should().Be(userId);
        (await sut.LoginAsync(email.ToUpperInvariant(), "Password1!")).Success.Should().BeTrue();
    }

    // ── What confirms an email ──────────────────────────────────────────────────

    private const string OldPassword = "Password1!";
    private const string NewPassword = "Another2!";

    /// <summary>An account made with a password and not confirmed, signed in on one device, with every kind of link open.</summary>
    private sealed record Unconfirmed(
        string Email, Guid UserId, string RefreshToken, string ConfirmToken, string ResetToken, string NewEmail, string ChangeEmailToken);

    private static async Task<Unconfirmed> UnconfirmedAccountAsync(IdentityService sut, UserManager<IdentityUser> um)
    {
        (string email, Guid userId) = await CreateAndFetchUserAsync(sut, um, UniqueEmail());
        (_, _, string? refresh, _, _) = await sut.LoginAsync(email, OldPassword);
        string newEmail = UniqueEmail();
        (_, string? change, _, _) = await sut.GenerateChangeEmailTokenAsync(userId, OldPassword, newEmail, default);
        (_, string? reset, _) = await sut.GeneratePasswordResetTokenAsync(email);
        return new Unconfirmed(
            email, userId, refresh!, await sut.GenerateEmailConfirmationTokenAsync(userId), reset!, newEmail, change!);
    }

    [Fact]
    public async Task LoginWithVerifiedEmailAsync_FirstTimeOnAnUnconfirmedAccount_StartsItAfresh()
    {
        UserManager<IdentityUser> um = await BuildUserManagerAsync();
        IdentityService sut = CreateSut(um);
        Unconfirmed before = await UnconfirmedAccountAsync(sut, um);

        VerifiedEmailSignIn signIn = await sut.LoginWithVerifiedEmailAsync(before.Email);

        signIn.Should().BeEquivalentTo(new { Success = true, before.UserId, ConfirmedNow = true, PasswordRemoved = true });
        (await sut.IsEmailConfirmedAsync(before.UserId, default)).Should().BeTrue();
        (await sut.LoginAsync(before.Email, OldPassword)).Success.Should().BeFalse("the password set before went");
        (await sut.RefreshTokenAsync(before.RefreshToken)).Success.Should().BeFalse("the older session ended");
        (await sut.ResetPasswordAsync(before.Email, before.ResetToken, NewPassword)).TokenInvalid.Should().BeTrue();
        (await sut.ConfirmChangeEmailAsync(before.UserId, before.NewEmail, before.ChangeEmailToken, default)).TokenInvalid.Should().BeTrue();
        (await sut.RefreshTokenAsync(signIn.RefreshToken!)).Success.Should().BeTrue("the new session works");
        (await um.FindByIdAsync(before.UserId.ToString()))!.Email.Should().Be(before.Email);
    }

    [Fact]
    public async Task LoginWithVerifiedEmailAsync_AgainOrOnAConfirmedAccount_LeavesPasswordAndSessionsAlone()
    {
        UserManager<IdentityUser> um = await BuildUserManagerAsync();
        IdentityService sut = CreateSut(um);
        Unconfirmed account = await UnconfirmedAccountAsync(sut, um);
        (await sut.ConfirmEmailAsync(account.UserId, account.ConfirmToken, default)).Success.Should().BeTrue();

        VerifiedEmailSignIn signIn = await sut.LoginWithVerifiedEmailAsync(account.Email);

        signIn.Should().BeEquivalentTo(new { Success = true, ConfirmedNow = false, PasswordRemoved = false });
        (await sut.LoginAsync(account.Email, OldPassword)).Success.Should().BeTrue();
        (await sut.RefreshTokenAsync(account.RefreshToken)).Success.Should().BeTrue();
    }

    [Fact]
    public async Task LoginWithVerifiedEmailAsync_UnconfirmedWithoutAPassword_ConfirmsAndEndsTheOldLinks()
    {
        UserManager<IdentityUser> um = await BuildUserManagerAsync();
        IdentityService sut = CreateSut(um);
        Unconfirmed account = await UnconfirmedAccountAsync(sut, um);
        IdentityUser user = (await um.FindByIdAsync(account.UserId.ToString()))!;
        await um.RemovePasswordAsync(user);
        string reset = await um.GeneratePasswordResetTokenAsync(user);

        VerifiedEmailSignIn signIn = await sut.LoginWithVerifiedEmailAsync(account.Email);

        signIn.Should().BeEquivalentTo(new { Success = true, ConfirmedNow = true, PasswordRemoved = false });
        (await sut.ResetPasswordAsync(account.Email, reset, NewPassword)).TokenInvalid.Should().BeTrue();
    }

    [Fact]
    public async Task ResetPasswordAsync_WithTheEmailedLink_ConfirmsTheEmail()
    {
        UserManager<IdentityUser> um = await BuildUserManagerAsync();
        IdentityService sut = CreateSut(um);
        Unconfirmed account = await UnconfirmedAccountAsync(sut, um);

        (bool success, _, _, Guid? confirmed) = await sut.ResetPasswordAsync(account.Email, account.ResetToken, NewPassword);

        success.Should().BeTrue();
        confirmed.Should().Be(account.UserId);

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        (await db.Users.SingleAsync(u => u.Id == account.UserId.ToString())).EmailConfirmed.Should().BeTrue();
        (await sut.LoginAsync(account.Email, NewPassword)).Success.Should().BeTrue();
    }

    [Theory]
    [InlineData("not-a-real-token", NewPassword)]
    [InlineData(null, "123")] // the right link, a password the rules refuse
    public async Task ResetPasswordAsync_Refused_ConfirmsNothing(string? token, string password)
    {
        UserManager<IdentityUser> um = await BuildUserManagerAsync();
        IdentityService sut = CreateSut(um);
        Unconfirmed account = await UnconfirmedAccountAsync(sut, um);

        (await sut.ResetPasswordAsync(account.Email, token ?? account.ResetToken, password)).Success.Should().BeFalse();
        // Something else saves the same account in the same request: the refused confirmation must not ride along.
        await um.UpdateAsync((await um.FindByIdAsync(account.UserId.ToString()))!);

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        (await db.Users.SingleAsync(u => u.Id == account.UserId.ToString())).EmailConfirmed.Should().BeFalse();
    }

    // A guest's welcome email holds both links: "confirm your email" and "set your password".
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheWelcomeEmailsTwoLinks_BothWork_InEitherOrder(bool confirmFirst)
    {
        UserManager<IdentityUser> um = await BuildUserManagerAsync();
        IdentityService sut = CreateSut(um);
        Unconfirmed guest = await UnconfirmedAccountAsync(sut, um);

        if (confirmFirst)
            (await sut.ConfirmEmailAsync(guest.UserId, guest.ConfirmToken, default)).Success.Should().BeTrue();
        (await sut.ResetPasswordAsync(guest.Email, guest.ResetToken, NewPassword)).Success.Should().BeTrue();
        if (!confirmFirst)
            (await sut.ConfirmEmailAsync(guest.UserId, guest.ConfirmToken, default)).Success.Should().BeTrue();

        (await sut.IsEmailConfirmedAsync(guest.UserId, default)).Should().BeTrue();
        (await sut.LoginAsync(guest.Email, NewPassword)).Success.Should().BeTrue();
    }

    // ── GetStudioOwnerUserIdAsync (DEC06 owner fallback) ────────────────────────

    [Fact]
    public async Task GetStudioOwnerUserIdAsync_SoloStudio_ReturnsItsOwner()
    {
        UserManager<IdentityUser> um = await BuildUserManagerAsync();
        IdentityService sut = CreateSut(um);
        Guid studioId = Guid.NewGuid();
        (_, Guid ownerId, _) = await sut.CreateUserAsync(UniqueEmail(), "Password1!", "owner", studioId);

        (await sut.GetStudioOwnerUserIdAsync(studioId, default)).Should().Be(ownerId);
    }

    [Fact]
    public async Task GetStudioOwnerUserIdAsync_SeveralOwners_PicksTheLowestIdEveryTime()
    {
        UserManager<IdentityUser> um = await BuildUserManagerAsync();
        IdentityService sut = CreateSut(um);
        Guid studioId = Guid.NewGuid();
        List<Guid> owners = [];
        for (int i = 0; i < 3; i++)
        {
            (_, Guid id, _) = await sut.CreateUserAsync(UniqueEmail(), "Password1!", "owner", studioId);
            owners.Add(id);
        }
        Guid expected = owners.OrderBy(id => id.ToString(), StringComparer.Ordinal).First();

        (await sut.GetStudioOwnerUserIdAsync(studioId, default)).Should().Be(expected);
        (await sut.GetStudioOwnerUserIdAsync(studioId, default)).Should().Be(expected);
    }

    [Fact]
    public async Task GetStudioOwnerUserIdAsync_IgnoresArtistsClientsLockedOutOwnersAndOtherStudios()
    {
        UserManager<IdentityUser> um = await BuildUserManagerAsync();
        IdentityService sut = CreateSut(um);
        Guid studioId = Guid.NewGuid();
        await sut.CreateUserAsync(UniqueEmail(), "Password1!", "artist", studioId);
        await sut.CreateUserAsync(UniqueEmail(), "Password1!", "client", studioId);
        await sut.CreateUserAsync(UniqueEmail(), "Password1!", "owner", Guid.NewGuid());
        (_, Guid erasedOwner, _) = await sut.CreateUserAsync(UniqueEmail(), "Password1!", "owner", studioId);
        await sut.DisableLoginAsync(erasedOwner, default);

        (await sut.GetStudioOwnerUserIdAsync(studioId, default)).Should().BeNull();
    }
}
