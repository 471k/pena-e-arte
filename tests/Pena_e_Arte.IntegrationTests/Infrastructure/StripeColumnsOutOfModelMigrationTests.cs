using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Infrastructure.Services;

namespace Pena_e_Arte.IntegrationTests.Infrastructure;

/// <summary>
/// W9-COL against real MySQL. Step 3a is the rollout window: the model no longer maps the nine Stripe columns, but the
/// database still has them until step 3b drops them. The shared DatabaseFixture builds its schema from the model
/// (EnsureCreated), so it never sees those columns: this test migrates its own database instead, writes and reads every
/// affected entity through EF, and shows why 3a must make <c>subscription_refunds.StripeInvoiceId</c> nullable (an
/// INSERT that omits a NOT NULL column with no default is refused in strict mode). Step 3b drops the columns and the two
/// indexes; its Down re-creates them empty.
/// </summary>
public sealed class StripeColumnsOutOfModelMigrationTests : IAsyncLifetime
{
    private const string PreviousMigration = "20261209044059_AddPokPeriodEndChargesAndLaunchOfferStepUps";
    private const string TargetMigration = "20261209130751_RemoveStripeColumnsFromModel";
    private const string DropMigration = "20261209133910_DropStripeColumns";

    // Short prefix: Pomelo's migrations lock name must fit MySQL's 64-character limit.
    private readonly string _databaseName = $"sc_mig_{Guid.NewGuid():N}";

    private string ConnectionString =>
        $"Server=127.0.0.1;Port=3306;Database={_databaseName};User=root;Password=root;AllowPublicKeyRetrieval=true;SslMode=None;";

    private AppDbContext CreateContext()
    {
        DbContextOptions<AppDbContext> options = new DbContextOptionsBuilder<AppDbContext>()
            .UseTestMySql(ConnectionString)
            .Options;
        return new AppDbContext(options, new CurrentTenantService());
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        await using AppDbContext ctx = CreateContext();
        await ctx.Database.EnsureDeletedAsync();
    }

    private async Task MigrateToAsync(string migration)
    {
        await using AppDbContext ctx = CreateContext();
        await ctx.GetService<IMigrator>().MigrateAsync(migration);
    }

    [Fact]
    public async Task After_3a_the_new_model_writes_and_reads_every_affected_entity_while_the_columns_still_exist()
    {
        await MigrateToAsync(TargetMigration);
        Seeded seeded = await SeedThroughEfAsync();

        await using (AppDbContext read = CreateContext())
        {
            Studio studio = await read.Studios.SingleAsync(s => s.Id == seeded.StudioId);
            studio.Name.Should().Be("Window Studio");
            Subscription subscription = await read.Subscriptions.SingleAsync(s => s.Id == seeded.SubscriptionId);
            subscription.BilledUnitAmount.Should().Be(22m);
            PlanPrice price = await read.PlanPrices.SingleAsync(p => p.Id == seeded.PlanPriceId);
            price.Price.Should().Be(22m);
            ReferralRedemption redemption = await read.ReferralRedemptions.SingleAsync(r => r.Id == seeded.RedemptionId);
            redemption.NewStudioId.Should().Be(seeded.StudioId);
            SubscriptionInvoicePayment payment = await read.SubscriptionInvoicePayments.SingleAsync(p => p.Id == seeded.PaymentId);
            payment.PokChargeId.Should().Be("charge-window-1");
            payment.IsWellFormed.Should().BeTrue();
            SubscriptionRefund refund = await read.SubscriptionRefunds.SingleAsync(r => r.Id == seeded.RefundId);
            refund.SubscriptionInvoicePaymentId.Should().Be(seeded.PaymentId);
        }

        await using AppDbContext raw = CreateContext();
        (await StripeColumnCountAsync(raw)).Should().Be(9, "3a drops nothing: the nine columns stay until 3b");
        (await raw.Database
                .SqlQueryRaw<string>("SELECT IS_NULLABLE AS `Value` FROM information_schema.COLUMNS " +
                                     "WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'subscription_refunds' AND COLUMN_NAME = 'StripeInvoiceId'")
                .SingleAsync())
            .Should().Be("YES");
        (await raw.Database
                .SqlQueryRaw<int>("SELECT COUNT(*) AS `Value` FROM `subscription_refunds` WHERE `Id` = {0} AND `StripeInvoiceId` IS NULL",
                    seeded.RefundId.ToString())
                .SingleAsync())
            .Should().Be(1, "the new model omits the column, so the row stores NULL");
    }

    [Fact]
    public async Task Before_3a_the_new_model_cannot_insert_a_refund_which_is_why_3a_relaxes_the_column()
    {
        await MigrateToAsync(PreviousMigration);

        Func<Task> seed = SeedThroughEfAsync;

        await seed.Should().ThrowAsync<DbUpdateException>();
    }

    [Fact]
    public async Task Rolling_3a_back_restores_NOT_NULL_and_turns_stored_nulls_into_empty_strings()
    {
        await MigrateToAsync(TargetMigration);
        Seeded seeded = await SeedThroughEfAsync();

        await MigrateToAsync(PreviousMigration);

        await using AppDbContext raw = CreateContext();
        (await raw.Database
                .SqlQueryRaw<string>("SELECT IS_NULLABLE AS `Value` FROM information_schema.COLUMNS " +
                                     "WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'subscription_refunds' AND COLUMN_NAME = 'StripeInvoiceId'")
                .SingleAsync())
            .Should().Be("NO");
        (await raw.Database
                .SqlQueryRaw<string>("SELECT `StripeInvoiceId` AS `Value` FROM `subscription_refunds` WHERE `Id` = {0}",
                    seeded.RefundId.ToString())
                .SingleAsync())
            .Should().BeEmpty();
    }

    [Fact]
    public async Task After_3b_the_columns_and_indexes_are_gone_and_the_model_still_writes_and_reads()
    {
        await MigrateToAsync(DropMigration);
        Seeded seeded = await SeedThroughEfAsync();

        await using AppDbContext db = CreateContext();
        (await db.SubscriptionRefunds.SingleAsync(r => r.Id == seeded.RefundId)).SubscriptionInvoicePaymentId
            .Should().Be(seeded.PaymentId);
        (await db.SubscriptionInvoicePayments.SingleAsync(p => p.Id == seeded.PaymentId)).PokChargeId
            .Should().Be("charge-window-1");
        (await StripeColumnCountAsync(db)).Should().Be(0);
        (await StripeIndexesAsync(db)).Should().BeEmpty();
    }

    [Fact]
    public async Task Rolling_3b_back_re_creates_the_columns_empty_and_nullable_with_both_indexes()
    {
        await MigrateToAsync(DropMigration);
        Seeded seeded = await SeedThroughEfAsync();

        await MigrateToAsync(TargetMigration);

        await using AppDbContext db = CreateContext();
        (await StripeColumnCountAsync(db)).Should().Be(9);
        (await db.Database
                .SqlQueryRaw<int>(
                    "SELECT COUNT(*) AS `Value` FROM information_schema.COLUMNS WHERE TABLE_SCHEMA = DATABASE() " +
                    "AND COLUMN_NAME IN ('StripeCustomerId', 'StripeSubscriptionId', 'RecurringDiscountPercent', 'StripePriceId', " +
                    "'ReferrerRewardCouponId', 'StripeInvoiceId', 'StripePaymentIntentId', 'StripeRefundId') AND IS_NULLABLE = 'NO'")
                .SingleAsync())
            .Should().Be(0, "Down re-creates every column nullable");
        (await StripeIndexesAsync(db)).Should().BeEquivalentTo(
            ["ix_subscription_invoice_payments_stripe_invoice_id:0", "ix_subscriptions_stripe_id:1"],
            "both indexes come back, the invoice one still unique (NON_UNIQUE = 0)");
        (await db.Database
                .SqlQueryRaw<int>(
                    "SELECT (SELECT COUNT(*) FROM `subscription_refunds` WHERE `Id` = {0} AND `StripeInvoiceId` IS NULL AND `StripeRefundId` IS NULL) + " +
                    "(SELECT COUNT(*) FROM `studios` WHERE `Id` = {1} AND `StripeCustomerId` IS NULL) AS `Value`",
                    seeded.RefundId.ToString(), seeded.StudioId.ToString())
                .SingleAsync())
            .Should().Be(2, "the columns come back empty");
    }

    private static Task<List<string>> StripeIndexesAsync(AppDbContext db) =>
        db.Database
            .SqlQueryRaw<string>(
                "SELECT DISTINCT CONCAT(INDEX_NAME, ':', NON_UNIQUE) AS `Value` FROM information_schema.STATISTICS " +
                "WHERE TABLE_SCHEMA = DATABASE() AND INDEX_NAME IN " +
                "('ix_subscriptions_stripe_id', 'ix_subscription_invoice_payments_stripe_invoice_id')")
            .ToListAsync();

    private static Task<int> StripeColumnCountAsync(AppDbContext db) =>
        db.Database
            .SqlQueryRaw<int>(
                "SELECT COUNT(*) AS `Value` FROM information_schema.COLUMNS WHERE TABLE_SCHEMA = DATABASE() AND (" +
                "(TABLE_NAME = 'studios' AND COLUMN_NAME = 'StripeCustomerId') OR " +
                "(TABLE_NAME = 'subscriptions' AND COLUMN_NAME IN ('StripeSubscriptionId', 'RecurringDiscountPercent')) OR " +
                "(TABLE_NAME = 'plan_prices' AND COLUMN_NAME = 'StripePriceId') OR " +
                "(TABLE_NAME = 'referral_redemptions' AND COLUMN_NAME = 'ReferrerRewardCouponId') OR " +
                "(TABLE_NAME = 'subscription_invoice_payments' AND COLUMN_NAME IN ('StripeInvoiceId', 'StripePaymentIntentId')) OR " +
                "(TABLE_NAME = 'subscription_refunds' AND COLUMN_NAME IN ('StripeRefundId', 'StripeInvoiceId')))")
            .SingleAsync();

    private sealed record Seeded(
        Guid StudioId, Guid SubscriptionId, Guid PlanPriceId, Guid RedemptionId, Guid PaymentId, Guid RefundId);

    /// <summary>Every write goes through EF with the current model, the way the API writes after the 3a deploy.</summary>
    /// <summary>
    /// Columns that migrations AFTER this window add to the tables the seed writes. This test seeds through today's
    /// model on a database migrated only to the window, so without them every INSERT would name a column the window's
    /// schema does not have yet (a mismatch that never existed in the real rollout). Each one is added as its own
    /// migration adds it; the Stripe columns this test is about are untouched. Add a line here when a later migration
    /// adds a column to studios, plans, plan_prices, subscriptions, referral_codes, referral_redemptions,
    /// subscription_invoice_payments or subscription_refunds.
    /// </summary>
    private static readonly (string Table, string Column, string Definition)[] ColumnsAddedLater =
    [
        ("subscriptions", "TrialWarningSentFor", "datetime(6) NULL"), // 20261210015218_AddSubscriptionTrialWarningSentFor
        ("subscription_invoice_payments", "BillingInterval", "varchar(32) CHARACTER SET utf8mb4 NULL"), // 20261217150026_AddFiscalInvoiceRecords
        ("subscription_invoice_payments", "PlanId", "char(36) COLLATE ascii_general_ci NULL"),           // 20261217150026_AddFiscalInvoiceRecords
        ("studios", "BookingPageSharedAt", "datetime(6) NULL"), // 20261221085904_AddStudioBookingPageSharedAt
        ("studios", "LogoUrl", "varchar(500) CHARACTER SET utf8mb4 NULL"), // 20261222041749_AddStudioLogoUrl
        ("subscriptions", "CashNoticeFor", "datetime(6) NULL"), // 20261223234514_AddCashPlanNoticeColumns
        ("subscriptions", "CashNoticeAt", "datetime(6) NULL"), // 20261223234514_AddCashPlanNoticeColumns
        ("subscriptions", "CashReminderFor", "datetime(6) NULL"), // 20261223234514_AddCashPlanNoticeColumns
        ("subscriptions", "CashEndsSoonFor", "datetime(6) NULL"), // 20261226020414_AddCashEndsSoonColumn
    ];

    private async Task AddColumnsAddedLaterAsync()
    {
        await using AppDbContext db = CreateContext();
        foreach ((string table, string column, string definition) in ColumnsAddedLater)
        {
            int exists = await db.Database
                .SqlQueryRaw<int>("SELECT COUNT(*) AS `Value` FROM information_schema.COLUMNS " +
                                  "WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = {0} AND COLUMN_NAME = {1}", table, column)
                .SingleAsync();
            if (exists > 0) continue;
            // Constant names from the list above, not input: DDL cannot take parameters.
            string addColumn = "ALTER TABLE `" + table + "` ADD `" + column + "` " + definition + ";";
            await db.Database.ExecuteSqlRawAsync(addColumn);
        }
    }

    private async Task<Seeded> SeedThroughEfAsync()
    {
        await AddColumnsAddedLaterAsync();
        string tag = Guid.NewGuid().ToString("N")[..8];
        await using AppDbContext db = CreateContext();

        Studio studio = new()
        {
            Name = "Window Studio",
            Slug = $"window-{tag}",
            City = "Tirana",
            OwnerEmail = $"{tag}@test.com",
            TrialExpiresAt = DateTime.UtcNow.AddDays(14),
        };
        Plan plan = new() { Name = $"Window-{tag}" };
        PlanPrice price = new() { Interval = BillingInterval.Monthly, Price = 22m };
        plan.Prices.Add(price);
        Subscription subscription = new()
        {
            StudioId = studio.Id,
            PlanId = plan.Id,
            Status = SubscriptionStatus.Active,
            BillingInterval = BillingInterval.Monthly,
            CurrentPeriodEnd = DateTime.UtcNow.AddDays(20),
            GracePeriodEnd = DateTime.UtcNow.AddDays(27),
            BilledUnitAmount = 22m,
            BilledQuantity = 1,
            BilledCurrency = "eur",
        };
        ReferralCode code = new() { StudioId = studio.Id, Code = tag[..8].ToUpperInvariant() };
        ReferralRedemption redemption = new() { ReferralCodeId = code.Id, NewStudioId = studio.Id, DiscountApplied = true };
        SubscriptionInvoicePayment payment = new()
        {
            SubscriptionId = subscription.Id,
            StudioId = studio.Id,
            PokChargeId = "charge-window-1",
            AmountPaid = 22m,
            Currency = "eur",
            PaidAt = DateTime.UtcNow.AddDays(-10),
        };
        db.Studios.Add(studio);
        db.Plans.Add(plan);
        db.Subscriptions.Add(subscription);
        db.ReferralCodes.Add(code);
        db.ReferralRedemptions.Add(redemption);
        db.SubscriptionInvoicePayments.Add(payment);
        await db.SaveChangesAsync();

        SubscriptionRefund refund = new()
        {
            SubscriptionId = subscription.Id,
            StudioId = studio.Id,
            SubscriptionInvoicePaymentId = payment.Id,
            Method = RefundMethod.BankTransfer,
            Amount = 10m,
            Currency = "eur",
            MonthsUsed = 1,
            AmountPaid = 22m,
            MonthlyReferencePrice = 22m,
            Rule = RefundRule.YearlyFormula,
            InitiatedByUserId = Guid.NewGuid(),
            Status = RefundStatus.Pending,
        };
        db.SubscriptionRefunds.Add(refund);
        await db.SaveChangesAsync();

        return new Seeded(studio.Id, subscription.Id, price.Id, redemption.Id, payment.Id, refund.Id);
    }
}
