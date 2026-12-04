using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using MySqlConnector;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Infrastructure.Services;

namespace Pena_e_Arte.IntegrationTests.Infrastructure;

/// <summary>
/// W1 S3: AddPokChargeIdToSubscriptionInvoicePayments against real MySQL. POK charge rows have no Stripe invoice id, so
/// several of them must coexist (nullable column) while one charge id is never stored twice (unique index), and a
/// rollback must keep every payment row, with its POK id carried in StripeInvoiceId.
/// </summary>
public sealed class PokChargeIdMigrationTests : IAsyncLifetime
{
    private const string PreviousMigration = "20261203001200_AddPokSubscriptionsFoundation";
    private const string TargetMigration = "20261204152431_AddPokChargeIdToSubscriptionInvoicePayments";

    // Short prefix: Pomelo's migrations lock name must fit MySQL's 64-character limit.
    private readonly string _databaseName = $"pc_mig_{Guid.NewGuid():N}";

    private string ConnectionString =>
        $"Server=127.0.0.1;Port=3306;Database={_databaseName};User=root;Password=root;AllowPublicKeyRetrieval=true;SslMode=None;";

    private AppDbContext CreateContext() => new(
        new DbContextOptionsBuilder<AppDbContext>().UseMySql(ConnectionString, DatabaseServerVersion.MySql).Options,
        new CurrentTenantService());

    public async Task InitializeAsync()
    {
        await using AppDbContext ctx = CreateContext();
        await ctx.GetService<IMigrator>().MigrateAsync(TargetMigration);
    }

    public async Task DisposeAsync()
    {
        await using AppDbContext ctx = CreateContext();
        await ctx.Database.EnsureDeletedAsync();
    }

    private static async Task InsertAsync(AppDbContext ctx, string id, string? stripeInvoiceId, string? pokChargeId) =>
        await ctx.Database.ExecuteSqlRawAsync(
            "SET FOREIGN_KEY_CHECKS = 0; " +
            "INSERT INTO `subscription_invoice_payments` " +
            "(Id, SubscriptionId, StudioId, StripeInvoiceId, PokChargeId, AmountPaid, DiscountAmount, Currency, PaidAt, CreatedAt) " +
            "VALUES ({0}, {1}, {2}, {3}, {4}, 22, 0, 'eur', UTC_TIMESTAMP(), UTC_TIMESTAMP()); " +
            "SET FOREIGN_KEY_CHECKS = 1;",
            id, Guid.NewGuid().ToString(), Guid.NewGuid().ToString(), stripeInvoiceId!, pokChargeId!);

    [Fact]
    public async Task Pok_rows_coexist_a_charge_id_is_stored_once_and_a_rollback_keeps_every_row()
    {
        string stripeRow = Guid.NewGuid().ToString();
        string pokRow1 = Guid.NewGuid().ToString();
        string pokRow2 = Guid.NewGuid().ToString();

        await using (AppDbContext ctx = CreateContext())
        {
            await InsertAsync(ctx, stripeRow, "in_stripe_1", null);
            await InsertAsync(ctx, pokRow1, null, "charge-1");
            await InsertAsync(ctx, pokRow2, null, "charge-2"); // a second null StripeInvoiceId is fine

            Func<Task> duplicate = () => InsertAsync(ctx, Guid.NewGuid().ToString(), null, "charge-1");
            (await duplicate.Should().ThrowAsync<MySqlException>()).Which.ErrorCode.Should().Be(MySqlErrorCode.DuplicateKeyEntry);
        }

        await using (AppDbContext rollback = CreateContext())
        {
            await rollback.GetService<IMigrator>().MigrateAsync(PreviousMigration);
        }

        await using AppDbContext read = CreateContext();
        List<string> ids = await read.Database
            .SqlQueryRaw<string>("SELECT `StripeInvoiceId` AS `Value` FROM `subscription_invoice_payments` ORDER BY `StripeInvoiceId`")
            .ToListAsync();
        ids.Should().Equal("in_stripe_1", "pok:charge-1", "pok:charge-2");
    }
}
