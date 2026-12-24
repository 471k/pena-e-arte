using System.Reflection;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Pena_e_Arte.Application.Common;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Migrations;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Infrastructure.Services;

namespace Pena_e_Arte.IntegrationTests.Infrastructure;

/// <summary>
/// ClientLinksFollowConfirmedEmail against real MySQL: a client record keeps its account only when that account's email is
/// confirmed. Nothing else on the record changes, a second run changes nothing, and confirming the email links it again.
/// </summary>
public sealed class ClientLinksFollowConfirmedEmailMigrationTests : IAsyncLifetime
{
    private const string PreviousMigration = "20261222212849_AddChatMessagePhotos";

    private static readonly string TargetMigration =
        typeof(ClientLinksFollowConfirmedEmail).GetCustomAttribute<MigrationAttribute>()!.Id;

    private static readonly DateTime Entered = new(2026, 11, 1, 9, 0, 0, DateTimeKind.Utc);

    // Short prefix: Pomelo's migrations lock name must fit MySQL's 64-character limit.
    private readonly string _databaseName = $"cl_mig_{Guid.NewGuid():N}";

    private string ConnectionString =>
        $"Server=127.0.0.1;Port=3306;Database={_databaseName};User=root;Password=root;AllowPublicKeyRetrieval=true;SslMode=None;";

    private AppDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseTestMySql(ConnectionString).Options, new CurrentTenantService());

    public async Task InitializeAsync()
    {
        await using AppDbContext ctx = CreateContext();
        await ctx.GetService<IMigrator>().MigrateAsync(PreviousMigration);
    }

    public async Task DisposeAsync()
    {
        await using AppDbContext ctx = CreateContext();
        await ctx.Database.EnsureDeletedAsync();
    }

    [Fact]
    public async Task OnlyRecordsOfConfirmedAccounts_KeepTheirAccount()
    {
        Guid studio = Guid.NewGuid();
        (Guid Record, Guid User, string Email) confirmed = Person("ana"), unconfirmed = Person("ben"), deleted = Person("cem");
        Guid noAccount = Guid.NewGuid(), accountGone = Guid.NewGuid(), goneUser = Guid.NewGuid();

        await using (AppDbContext seed = CreateContext())
        {
            await seed.Database.OpenConnectionAsync();
            await seed.Database.ExecuteSqlRawAsync("SET FOREIGN_KEY_CHECKS = 0;");
            await seed.Database.ExecuteSqlRawAsync("SET SESSION sql_mode = '';");
            await AccountAsync(seed, confirmed.User, confirmed.Email, emailConfirmed: true);
            await AccountAsync(seed, unconfirmed.User, unconfirmed.Email, emailConfirmed: false);
            await AccountAsync(seed, deleted.User, deleted.Email, emailConfirmed: false);
            await RecordAsync(seed, confirmed.Record, studio, confirmed.User, confirmed.Email);
            await RecordAsync(seed, unconfirmed.Record, studio, unconfirmed.User, unconfirmed.Email);
            await RecordAsync(seed, deleted.Record, studio, deleted.User, deleted.Email, deletedAt: Entered.AddDays(3));
            await RecordAsync(seed, noAccount, studio, null, "dea@example.com");
            await RecordAsync(seed, accountGone, studio, goneUser, "eva@example.com");
        }

        await using (AppDbContext migrate = CreateContext())
            await migrate.GetService<IMigrator>().MigrateAsync(TargetMigration);

        Dictionary<Guid, Client> after = await RecordsAsync();
        after.Should().HaveCount(5, "nothing is deleted");
        after[confirmed.Record].Should().BeEquivalentTo(new { UserId = (Guid?)confirmed.User, UpdatedAt = Entered });
        after[unconfirmed.Record].UserId.Should().BeNull();
        after[unconfirmed.Record].UpdatedAt.Should().BeAfter(Entered);
        after[unconfirmed.Record].Should().BeEquivalentTo(new { unconfirmed.Email, FirstName = "First", StudioId = studio, CreatedAt = Entered });
        after[deleted.Record].Should().BeEquivalentTo(new { UserId = (Guid?)null, DeletedAt = (DateTime?)Entered.AddDays(3) });
        after[noAccount].UpdatedAt.Should().Be(Entered);
        after[accountGone].UserId.Should().Be(goneUser, "an account that isn't there says nothing about its email");

        // A second run finds nothing to change.
        await using (AppDbContext again = CreateContext())
            (await again.Database.ExecuteSqlRawAsync(ClientLinksFollowConfirmedEmail.UnlinkUnconfirmedSql)).Should().Be(0);

        // The person confirms the email: the record is theirs again.
        IIdentityService identity = Substitute.For<IIdentityService>();
        identity.IsEmailConfirmedAsync(unconfirmed.User, Arg.Any<CancellationToken>()).Returns(true);
        identity.GetUserRolesAsync(unconfirmed.User, Arg.Any<CancellationToken>()).Returns(["client"]);
        identity.GetUserEmailAsync(unconfirmed.User, Arg.Any<CancellationToken>()).Returns(unconfirmed.Email);
        identity.GetTenantIdsAsync(unconfirmed.User, Arg.Any<CancellationToken>()).Returns([studio]);
        await using (AppDbContext db = CreateContext())
        {
            int linked = await new ClientRecordLinker(db, identity, TimeProvider.System, NullLogger<ClientRecordLinker>.Instance)
                .LinkAsync(unconfirmed.User, default);
            linked.Should().Be(1);
        }
        (await RecordsAsync())[unconfirmed.Record].UserId.Should().Be(unconfirmed.User);
    }

    private static (Guid Record, Guid User, string Email) Person(string name) => (Guid.NewGuid(), Guid.NewGuid(), $"{name}@example.com");

    private async Task<Dictionary<Guid, Client>> RecordsAsync()
    {
        await using AppDbContext db = CreateContext();
        return await db.Clients.IgnoreQueryFilters().AsNoTracking().ToDictionaryAsync(c => c.Id);
    }

    private static Task<int> AccountAsync(AppDbContext db, Guid id, string email, bool emailConfirmed) =>
        db.Database.ExecuteSqlRawAsync(
            "INSERT INTO AspNetUsers (Id, Email, NormalizedEmail, UserName, NormalizedUserName, EmailConfirmed) VALUES ({0}, {1}, {2}, {1}, {2}, {3});",
            id.ToString(), email, email.ToUpperInvariant(), emailConfirmed);

    private static Task<int> RecordAsync(
        AppDbContext db, Guid id, Guid studioId, Guid? userId, string email, DateTime? deletedAt = null) =>
        db.Database.ExecuteSqlRawAsync(
            "INSERT INTO clients (Id, StudioId, UserId, Email, FirstName, LastName, CreatedAt, UpdatedAt, DeletedAt) VALUES ({0}, {1}, {2}, {3}, 'First', 'Last', {4}, {4}, {5});",
            id.ToString(), studioId.ToString(), userId?.ToString(), email, Entered, deletedAt);
}
