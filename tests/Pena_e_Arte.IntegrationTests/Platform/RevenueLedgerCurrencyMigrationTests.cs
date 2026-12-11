using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Pena_e_Arte.Infrastructure.Migrations;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Infrastructure.Services;
using Pena_e_Arte.IntegrationTests.Infrastructure;

namespace Pena_e_Arte.IntegrationTests.Platform;

/// <summary>
/// MRR2 (11 Dec 2026): AddRevenueLedgerCurrency against real MySQL. Rows already in the ledger read as euros, a studio
/// paying in lek gets the New row it would have had, an older app version can still write, and the migration reverses.
/// </summary>
public sealed class RevenueLedgerCurrencyMigrationTests : IAsyncLifetime
{
    private const string PreviousMigration = "20261210055729_AddClientNotificationPreferenceUpdatedAt";
    private const string TargetMigration = "20261211164548_AddRevenueLedgerCurrency";

    // Short prefix: Pomelo's migrations lock name must fit MySQL's 64-character limit.
    private readonly string _databaseName = $"rc_mig_{Guid.NewGuid():N}";

    private string ConnectionString =>
        $"Server=127.0.0.1;Port=3306;Database={_databaseName};User=root;Password=root;AllowPublicKeyRetrieval=true;SslMode=None;";

    private static readonly DateTime FirstPaid = new(2026, 12, 11, 13, 3, 0, DateTimeKind.Utc);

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
    public async Task OldRowsAreEuros_LekStudiosGetTheirFirstRow_AndItReverses()
    {
        Guid paysLek = Guid.NewGuid();
        Guid paysLekYearly = Guid.NewGuid();
        Guid paysEuro = Guid.NewGuid();
        Guid lekPastDue = Guid.NewGuid();
        Guid lekSuspended = Guid.NewGuid();
        Guid lekNeverPaid = Guid.NewGuid();
        Guid onFree = Guid.NewGuid();

        await using (AppDbContext seed = CreateContext())
        {
            await seed.Database.OpenConnectionAsync();
            await seed.Database.ExecuteSqlRawAsync("SET FOREIGN_KEY_CHECKS = 0;");
            await seed.Database.ExecuteSqlRawAsync("SET SESSION sql_mode = '';");

            await SubscriptionAsync(seed, paysLek, "Active", "Monthly", 400m, "all");
            await PaymentAsync(seed, paysLek, FirstPaid.AddMonths(1), "all");
            await PaymentAsync(seed, paysLek, FirstPaid, "all");
            await PaymentAsync(seed, paysLek, FirstPaid.AddMonths(-2), "eur"); // an earlier plan, in euros
            await SubscriptionAsync(seed, paysLekYearly, "Active", "Yearly", 48000m, "all");
            await PaymentAsync(seed, paysLekYearly, FirstPaid, "all");
            await SubscriptionAsync(seed, paysEuro, "Active", "Monthly", 49m, "eur");
            await PaymentAsync(seed, paysEuro, FirstPaid, "eur");
            await SubscriptionAsync(seed, lekPastDue, "PastDue", "Monthly", 4000m, "all");
            await PaymentAsync(seed, lekPastDue, FirstPaid, "all");
            await SubscriptionAsync(seed, lekSuspended, "Active", "Monthly", 4000m, "all", studioActive: false);
            await PaymentAsync(seed, lekSuspended, FirstPaid, "all");
            await SubscriptionAsync(seed, lekNeverPaid, "Active", "Monthly", 4000m, "all");
            await SubscriptionAsync(seed, onFree, "Active", "Monthly", 0m, "eur");
            await PaymentAsync(seed, onFree, FirstPaid, "all"); // paid in lek once, now on Free
            await LedgerRowAsync(seed, paysEuro, "New", 49m);
            await LedgerRowAsync(seed, paysLek, "Expansion", 0m); // what a lek movement used to leave
        }

        await using (AppDbContext migrate = CreateContext())
            await migrate.GetService<IMigrator>().MigrateAsync(TargetMigration);

        await using (AppDbContext assert = CreateContext())
        {
            List<LedgerRow> rows = await RowsAsync(assert);
            rows.Where(r => r.Currency == "eur").Select(r => (r.SubscriptionId, r.Type, r.MrrAfter)).Should()
                .BeEquivalentTo([(paysEuro, "New", 49m), (paysLek, "Expansion", 0m)], "what was there is untouched, in euros");
            rows.Where(r => r.Currency == "all").Select(r => (r.SubscriptionId, r.Type, r.MrrBefore, r.MrrAfter, r.OccurredAt)).Should()
                .BeEquivalentTo([(paysLek, "New", 0m, 400m, FirstPaid), (paysLekYearly, "New", 0m, 4000m, FirstPaid)]);
            rows.Should().OnlyContain(r => r.PreviousCurrency == null);

            // Safe to run twice.
            await assert.Database.ExecuteSqlRawAsync(AddRevenueLedgerCurrency.StartLekHistorySql);
            (await RowsAsync(assert)).Should().HaveCount(rows.Count);

            // An app version older than the column, still running during the deploy.
            await LedgerRowAsync(assert, paysEuro, "Churn", 0m);
            (await RowsAsync(assert)).Single(r => r.Type == "Churn").Currency.Should().Be("eur");
        }

        await using (AppDbContext down = CreateContext())
            await down.GetService<IMigrator>().MigrateAsync(PreviousMigration);

        await using AppDbContext after = CreateContext();
        (await after.Database.SqlQueryRaw<decimal>("SELECT MrrAfter AS Value FROM subscription_revenue_events").ToListAsync())
            .Should().BeEquivalentTo([49m, 0m, 0m], "without the column a lek amount would read as euros");
    }

    private sealed record LedgerRow(
        Guid SubscriptionId, string Type, decimal MrrBefore, decimal MrrAfter, DateTime OccurredAt, string Currency, string? PreviousCurrency);

    private static Task<List<LedgerRow>> RowsAsync(AppDbContext db) =>
        db.Database.SqlQueryRaw<LedgerRow>(
            "SELECT SubscriptionId, Type, MrrBefore, MrrAfter, OccurredAt, Currency, PreviousCurrency FROM subscription_revenue_events").ToListAsync();

    private static async Task SubscriptionAsync(
        AppDbContext db, Guid id, string status, string interval, decimal amount, string currency, bool studioActive = true)
    {
        Guid studioId = Guid.NewGuid();
        await db.Database.ExecuteSqlInterpolatedAsync($@"
            INSERT INTO studios (Id, Name, Slug, City, OwnerEmail, TrialExpiresAt, CreatedAt, IsActive)
            VALUES ({studioId}, 'S', {studioId.ToString("N")[..12]}, 'Tirana', 'o@s.test', {FirstPaid}, {FirstPaid}, {studioActive})");
        await db.Database.ExecuteSqlInterpolatedAsync($@"
            INSERT INTO subscriptions (Id, StudioId, PlanId, Status, BillingInterval, BilledUnitAmount, BilledQuantity, BilledCurrency, CurrentPeriodEnd, CreatedAt)
            VALUES ({id}, {studioId}, {Guid.NewGuid()}, {status}, {interval}, {amount}, 1, {currency}, {FirstPaid.AddMonths(2)}, {FirstPaid.AddMonths(-3)})");
    }

    private static Task PaymentAsync(AppDbContext db, Guid subscriptionId, DateTime paidAt, string currency) =>
        db.Database.ExecuteSqlInterpolatedAsync($@"
            INSERT INTO subscription_invoice_payments (Id, SubscriptionId, StudioId, PokChargeId, AmountPaid, DiscountAmount, Currency, PaidAt, CreatedAt)
            VALUES ({Guid.NewGuid()}, {subscriptionId}, {Guid.NewGuid()}, {Guid.NewGuid().ToString()}, 1, 0, {currency}, {paidAt}, {paidAt})");

    private static Task LedgerRowAsync(AppDbContext db, Guid subscriptionId, string type, decimal after) =>
        db.Database.ExecuteSqlInterpolatedAsync($@"
            INSERT INTO subscription_revenue_events (Id, SubscriptionId, StudioId, OccurredAt, Type, MrrBefore, MrrAfter, Source, StripeEventId, CreatedAt)
            VALUES ({Guid.NewGuid()}, {subscriptionId}, {Guid.NewGuid()}, {FirstPaid}, {type}, 0, {after}, 'old', {Guid.NewGuid().ToString()}, {FirstPaid})");
}
