using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pena_e_Arte.Infrastructure.Migrations
{
    /// <summary>
    /// MRR2 (11 Dec 2026): a revenue-ledger row says which currency its amounts are in, so subscriptions billed in lek
    /// can be recorded. See docs/claude/architecture.md, Decisions Log, "Lek in the revenue ledger".
    /// <para><c>Currency</c> has a database default of 'eur', so every row already there reads as euros (which it is),
    /// and an app version older than the column can still write while a deploy is under way.</para>
    /// <para>It also starts the lek history: each studio that is paying in lek today gets the New row it would have had,
    /// dated when its first lek payment was taken. Otherwise its cancellation would one day be recorded with nothing
    /// before it. The SQL is public so the integration test runs exactly this statement.</para>
    /// </summary>
    public partial class AddRevenueLedgerCurrency : Migration
    {
        // Amount x quantity, a yearly amount as a twelfth: MrrRules.MonthlyEquivalent. StripeEventId is the ledger's
        // duplicate check, so a second run of this statement adds nothing even without the NOT EXISTS.
        public const string StartLekHistorySql = @"
INSERT INTO `subscription_revenue_events`
    (`Id`, `SubscriptionId`, `StudioId`, `OccurredAt`, `Type`, `PlanId`, `Interval`, `MrrBefore`, `MrrAfter`,
     `Currency`, `Source`, `StripeEventId`, `CreatedAt`)
SELECT UUID(), s.`Id`, s.`StudioId`, p.`FirstPaidAt`, 'New', s.`PlanId`, s.`BillingInterval`, 0,
       ROUND(s.`BilledUnitAmount` * COALESCE(s.`BilledQuantity`, 1) / IF(s.`BillingInterval` = 'Yearly', 12, 1), 2),
       'all', 'AddRevenueLedgerCurrency', CONCAT('AddRevenueLedgerCurrency:', s.`Id`), UTC_TIMESTAMP(6)
FROM `subscriptions` s
JOIN `studios` st ON st.`Id` = s.`StudioId`
JOIN (
    SELECT `SubscriptionId`, MIN(`PaidAt`) AS `FirstPaidAt`
    FROM `subscription_invoice_payments`
    WHERE `Currency` = 'all'
    GROUP BY `SubscriptionId`
) p ON p.`SubscriptionId` = s.`Id`
WHERE s.`Status` = 'Active'
  AND st.`IsActive` = 1
  AND s.`PlanId` IS NOT NULL
  AND s.`BilledCurrency` = 'all'
  AND s.`BilledUnitAmount` > 0
  AND NOT EXISTS (
      SELECT 1 FROM `subscription_revenue_events` e WHERE e.`SubscriptionId` = s.`Id` AND e.`Currency` = 'all');";

        // Down: without the column a lek amount would read as euros (400 lek as 400 euros), so those rows go first.
        public const string RemoveLekRowsSql = @"
DELETE FROM `subscription_revenue_events` WHERE `Currency` <> 'eur' OR `PreviousCurrency` IS NOT NULL;";

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Currency",
                table: "subscription_revenue_events",
                type: "varchar(3)",
                maxLength: 3,
                nullable: false,
                defaultValue: "eur")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "PreviousCurrency",
                table: "subscription_revenue_events",
                type: "varchar(3)",
                maxLength: 3,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.Sql(StartLekHistorySql);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(RemoveLekRowsSql);

            migrationBuilder.DropColumn(
                name: "Currency",
                table: "subscription_revenue_events");

            migrationBuilder.DropColumn(
                name: "PreviousCurrency",
                table: "subscription_revenue_events");
        }
    }
}
