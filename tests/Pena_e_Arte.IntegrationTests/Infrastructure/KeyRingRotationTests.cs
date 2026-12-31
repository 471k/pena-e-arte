using System.Security.Cryptography;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Extensions;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Infrastructure.Services;
using Pena_e_Arte.Infrastructure.Services.BillingDetails;
using Pena_e_Arte.Infrastructure.Services.DataProtection;
using Pena_e_Arte.Infrastructure.Services.TwoStep;

namespace Pena_e_Arte.IntegrationTests.Infrastructure;

/// <summary>
/// RUN18 (PN-KEYRING, D4) on real MySQL: a ring that grew without encryption (the state of staging and production
/// before this run) meets a pod with the key. Its own database, so the encrypted keys never reach the shared test ring.
/// The values are the fixtures; the key is random per test.
/// </summary>
public class KeyRingRotationTests : IAsyncLifetime
{
    private readonly string _databaseName = $"dp_ring_{Guid.NewGuid():N}";
    private readonly string _key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    private string ConnectionString =>
        $"Server=127.0.0.1;Port=3306;Database={_databaseName};User=root;Password=root;AllowPublicKeyRetrieval=true;SslMode=None;";

    public async Task InitializeAsync()
    {
        await using AppDbContext db = CreateContext();
        await db.Database.EnsureCreatedAsync();
    }

    public async Task DisposeAsync()
    {
        await using AppDbContext db = CreateContext();
        await db.Database.EnsureDeletedAsync();
    }

    private AppDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseTestMySql(ConnectionString).Options, new CurrentTenantService());

    private ServiceProvider Pod(string? key, DateTimeOffset? deleteUnencryptedAfter = null)
    {
        Dictionary<string, string?> settings = new()
        {
            ["DataProtection:KeyEncryptionKey"] = key,
            ["DataProtection:DeleteUnencryptedKeysAfterUtc"] = deleteUnencryptedAfter?.ToString("O"),
        };
        IConfiguration configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();

        ServiceCollection services = new();
        services.AddLogging();
        services.AddSingleton(TimeProvider.System);
        services.AddDbContext<AppDbContext>(opts => opts.UseTestMySql(ConnectionString));
        services.AddScoped<Microsoft.AspNetCore.Http.IHttpContextAccessor, Microsoft.AspNetCore.Http.HttpContextAccessor>();
        services.AddScoped<ICurrentTenant, CurrentTenantService>();
        services.AddSharedDataProtection(configuration);
        services.AddSingleton<IPersonalNumberProtector, PersonalNumberProtector>();
        services.AddSingleton<IAppKeyProtector, AppKeyProtector>();
        services.AddIdentityCore<IdentityUser>(options => options.Password.RequireNonAlphanumeric = false)
            .AddRoles<IdentityRole>()
            .AddEntityFrameworkStores<AppDbContext>()
            .AddDefaultTokenProviders();
        return services.BuildServiceProvider();
    }

    private async Task<Guid> SeedStudioWithPersonalNumberAsync(ServiceProvider pod)
    {
        string tag = Guid.NewGuid().ToString("N")[..8];
        Studio studio = new()
        {
            Name = "Ring Studio",
            Slug = $"ring-{tag}",
            City = "Tirana",
            OwnerEmail = $"{tag}@test.com",
            TrialExpiresAt = DateTime.UtcNow.AddDays(14),
        };
        await using AppDbContext db = CreateContext();
        db.Studios.Add(studio);
        StudioBillingDetails details = BillingDetailsTestData.Complete(studio.Id);
        details.Nipt = null;
        details.EncryptedPersonalNumber = pod.GetRequiredService<IPersonalNumberProtector>().Protect(BillingDetailsTestData.FakePersonalNumber);
        details.PersonalNumberLast3 = "99Z";
        db.StudioBillingDetails.Add(details);
        await db.SaveChangesAsync();
        return studio.Id;
    }

    private async Task<string> StoredPersonalNumberAsync(Guid studioId)
    {
        await using AppDbContext db = CreateContext();
        return (await db.StudioBillingDetails.IgnoreQueryFilters().SingleAsync(d => d.StudioId == studioId)).EncryptedPersonalNumber!;
    }

    private async Task<(string Email, string Token)> IssueResetTokenAsync(ServiceProvider pod)
    {
        string email = $"ring-{Guid.NewGuid():N}@example.test";
        using IServiceScope scope = pod.CreateScope();
        UserManager<IdentityUser> users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
        IdentityUser user = new() { UserName = email, Email = email };
        (await users.CreateAsync(user, "OldPassword1")).Succeeded.Should().BeTrue();
        return (email, await users.GeneratePasswordResetTokenAsync(user));
    }

    private static async Task<bool> ResetWorksAsync(ServiceProvider pod, string email, string token)
    {
        using IServiceScope scope = pod.CreateScope();
        UserManager<IdentityUser> users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
        IdentityUser user = (await users.FindByEmailAsync(email))!;
        return (await users.ResetPasswordAsync(user, token, "NewPassword1")).Succeeded;
    }

    [Fact]
    public async Task TheFirstStartWithTheKey_MakesAnEncryptedDefault_ReprotectsThePersonalNumber_AndOldLinksStillWork()
    {
        Guid studioId;
        string email;
        string token;
        await using (ServiceProvider before = Pod(key: null))
        {
            studioId = await SeedStudioWithPersonalNumberAsync(before);
            (email, token) = await IssueResetTokenAsync(before);
        }
        string storedBefore = await StoredPersonalNumberAsync(studioId);

        await using ServiceProvider pod = Pod(_key);
        KeyRingStatus status = (await KeyRingRotation.EnsureEncryptedDefaultAsync(pod))!;

        status.CreatedEncryptedDefaultKey.Should().BeTrue();
        status.Keys.Should().Be(2);
        status.EncryptedKeys.Should().Be(1);
        status.UnencryptedKeys.Should().Be(1, "rotation, not a wipe: the old key stays for the links it protected");
        status.PersonalNumbersReprotected.Should().Be(1);
        status.PersonalNumbersUnreadable.Should().Be(0);
        status.UnencryptedKeysDeleted.Should().Be(0);

        string storedAfter = await StoredPersonalNumberAsync(studioId);
        storedAfter.Should().NotBe(storedBefore);
        await using (AppDbContext db = CreateContext())
        {
            List<DataProtectionKeyRow> rows = await db.DataProtectionKeys
                .Select(k => new DataProtectionKeyRow(k.FriendlyName!, k.Xml!)).ToListAsync();
            rows.Should().HaveCount(2);
            DataProtectionKeyRow encrypted = rows.Single(r => r.Xml.Contains("encryptedSecret"));
            encrypted.Xml.Should().NotContain("masterKey", "the stored row holds no plain key material");
            encrypted.FriendlyName.Should().Contain(KeyRingRotation.PayloadKeyId(storedAfter)!.Value.ToString(),
                "the personal number is now protected with the encrypted key");
        }

        pod.GetRequiredService<IPersonalNumberProtector>().Unprotect(storedAfter).Should().Be(BillingDetailsTestData.FakePersonalNumber);
        (await ResetWorksAsync(pod, email, token)).Should().BeTrue("a password-reset link issued before the deploy still works after");

        (string newEmail, string newToken) = await IssueResetTokenAsync(pod);
        await using ServiceProvider secondPod = Pod(_key);
        KeyRingStatus again = (await KeyRingRotation.EnsureEncryptedDefaultAsync(secondPod))!;
        again.CreatedEncryptedDefaultKey.Should().BeFalse("the next pod finds the encrypted default and adds nothing");
        again.PersonalNumbersReprotected.Should().Be(0);
        (await ResetWorksAsync(secondPod, newEmail, newToken)).Should().BeTrue();
    }

    [Fact]
    public async Task WithoutTheKey_TheStepDoesNothing()
    {
        await using ServiceProvider pod = Pod(key: null);

        (await KeyRingRotation.EnsureEncryptedDefaultAsync(pod)).Should().BeNull();
    }

    [Fact]
    public async Task OnlyAfterTheDeletionDate_ThePlainKeysGo_AndThePersonalNumberStillReads()
    {
        Guid studioId;
        await using (ServiceProvider before = Pod(key: null))
            studioId = await SeedStudioWithPersonalNumberAsync(before);

        await using (ServiceProvider notYet = Pod(_key, deleteUnencryptedAfter: DateTimeOffset.UtcNow.AddDays(8)))
            (await KeyRingRotation.EnsureEncryptedDefaultAsync(notYet))!.UnencryptedKeysDeleted.Should().Be(0);

        await using ServiceProvider due = Pod(_key, deleteUnencryptedAfter: DateTimeOffset.UtcNow.AddMinutes(-1));
        KeyRingStatus status = (await KeyRingRotation.EnsureEncryptedDefaultAsync(due))!;

        status.UnencryptedKeysDeleted.Should().Be(1);
        status.UnencryptedKeys.Should().Be(0);
        status.EncryptedKeys.Should().Be(1);
        await using ServiceProvider later = Pod(_key);
        later.GetRequiredService<IPersonalNumberProtector>().Unprotect(await StoredPersonalNumberAsync(studioId))
            .Should().Be(BillingDetailsTestData.FakePersonalNumber);
    }

    [Fact]
    public async Task AuthenticatorKeys_MoveToTheEncryptedKeyToo_TheOneInUseAndTheOneBeingSetUp()
    {
        byte[] inUse = RandomNumberGenerator.GetBytes(20);
        byte[] beingSetUp = RandomNumberGenerator.GetBytes(20);
        Guid both = await SeedAppKeysAsync(inUse, beingSetUp);
        Guid one = await SeedAppKeysAsync(inUse, null);

        await using ServiceProvider pod = Pod(_key);
        KeyRingStatus status = (await KeyRingRotation.EnsureEncryptedDefaultAsync(pod))!;

        status.AppKeysReprotected.Should().Be(2);
        status.AppKeysUnreadable.Should().Be(0);
        IAppKeyProtector protector = pod.GetRequiredService<IAppKeyProtector>();
        await using AppDbContext db = CreateContext();
        TwoStepSignIn first = await db.TwoStepSignIns.SingleAsync(t => t.UserId == both);
        protector.Unprotect(first.EncryptedKey!).Should().Equal(inUse);
        protector.Unprotect(first.EncryptedPendingKey!).Should().Equal(beingSetUp);
        TwoStepSignIn second = await db.TwoStepSignIns.SingleAsync(t => t.UserId == one);
        protector.Unprotect(second.EncryptedKey!).Should().Equal(inUse);
        second.EncryptedPendingKey.Should().BeNull();
        KeyRingRotation.PayloadKeyId(first.EncryptedKey!).Should().Be(KeyRingRotation.PayloadKeyId(second.EncryptedKey!));

        await using ServiceProvider nextPod = Pod(_key);
        (await KeyRingRotation.EnsureEncryptedDefaultAsync(nextPod))!.AppKeysReprotected.Should().Be(0);
    }

    [Fact]
    public async Task AnAuthenticatorKeyThatCantBeRead_KeepsThePlainKeys()
    {
        await SeedAppKeysAsync(RandomNumberGenerator.GetBytes(20), null);
        await using (AppDbContext db = CreateContext())
        {
            TwoStepSignIn row = await db.TwoStepSignIns.SingleAsync();
            row.Reencrypt(row.EncryptedKey![..^6] + "AAAAAA", null);
            await db.SaveChangesAsync();
        }

        await using ServiceProvider due = Pod(_key, deleteUnencryptedAfter: DateTimeOffset.UtcNow.AddMinutes(-1));
        KeyRingStatus status = (await KeyRingRotation.EnsureEncryptedDefaultAsync(due))!;

        status.AppKeysUnreadable.Should().Be(1);
        status.UnencryptedKeysDeleted.Should().Be(0, "whoever it belongs to would be locked out for good");
    }

    private async Task<Guid> SeedAppKeysAsync(byte[] inUse, byte[]? beingSetUp)
    {
        await using ServiceProvider before = Pod(key: null);
        IAppKeyProtector protector = before.GetRequiredService<IAppKeyProtector>();
        TwoStepSignIn row = TwoStepSignIn.Create(Guid.NewGuid(), DateTime.UtcNow);
        row.Offer(protector.Protect(inUse), sessionId: null, DateTime.UtcNow);
        row.Confirm(1, DateTime.UtcNow);
        if (beingSetUp is not null) row.Offer(protector.Protect(beingSetUp), sessionId: null, DateTime.UtcNow);
        await using AppDbContext db = CreateContext();
        db.TwoStepSignIns.Add(row);
        await db.SaveChangesAsync();
        return row.UserId;
    }

    private sealed record DataProtectionKeyRow(string FriendlyName, string Xml);
}
