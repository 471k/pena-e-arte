using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pena_e_Arte.Infrastructure.Migrations
{
    /// <summary>
    /// PB8 (6 Dec 2026): the revenue ledger gets an idempotency key with a unique index, so one movement is written
    /// once. See RevenueLedgerIdempotency.
    /// <para>Rows written before today keep a NULL key (MySQL allows any number of NULLs in a unique index), so the
    /// index can never fail on existing data. Rows that repeat a movement already in the ledger are MOVED, not
    /// deleted, to <c>revenue_events_duplicates_2026_12</c> with the id of the row that was kept. A row is moved only
    /// when it repeats (same subscription, type and amounts, at most 60 seconds later) a row that itself repeats
    /// nothing: never more than the ledger's own read-time rule ignores, so every figure reads the same afterwards.
    /// The SQL is public so the integration test runs exactly these statements.</para>
    /// </summary>
    public partial class AddRevenueLedgerIdempotencyKey : Migration
    {
        public const string ArchiveTable = "revenue_events_duplicates_2026_12";

        /// <summary>The archive has the ledger's columns in the ledger's order, then these two.</summary>
        public const string CreateArchiveSql = @"
CREATE TABLE `revenue_events_duplicates_2026_12` LIKE `subscription_revenue_events`;";

        public const string ExtendArchiveSql = @"
ALTER TABLE `revenue_events_duplicates_2026_12`
    ADD COLUMN `KeptEventId` char(36) CHARACTER SET ascii COLLATE ascii_general_ci NOT NULL,
    ADD COLUMN `MovedAt` datetime(6) NOT NULL;";

        // d repeats k: the same movement, later in ledger order, at most 60 seconds after it. k repeats nothing
        // (the NOT EXISTS), so k stays and at most one k matches each d.
        public const string CopyDuplicatesSql = @"
INSERT INTO `revenue_events_duplicates_2026_12`
SELECT d.*, k.`Id`, UTC_TIMESTAMP(6)
FROM `subscription_revenue_events` d
JOIN `subscription_revenue_events` k
  ON k.`SubscriptionId` = d.`SubscriptionId`
 AND k.`Type` = d.`Type`
 AND k.`MrrBefore` = d.`MrrBefore`
 AND k.`MrrAfter` = d.`MrrAfter`
 AND k.`Id` <> d.`Id`
 AND (k.`OccurredAt` < d.`OccurredAt`
      OR (k.`OccurredAt` = d.`OccurredAt`
          AND (k.`CreatedAt` < d.`CreatedAt` OR (k.`CreatedAt` = d.`CreatedAt` AND k.`Id` < d.`Id`))))
 AND d.`OccurredAt` <= k.`OccurredAt` + INTERVAL 60 SECOND
WHERE NOT EXISTS (
    SELECT 1 FROM `subscription_revenue_events` p
    WHERE p.`SubscriptionId` = k.`SubscriptionId`
      AND p.`Type` = k.`Type`
      AND p.`MrrBefore` = k.`MrrBefore`
      AND p.`MrrAfter` = k.`MrrAfter`
      AND p.`Id` <> k.`Id`
      AND (p.`OccurredAt` < k.`OccurredAt`
           OR (p.`OccurredAt` = k.`OccurredAt`
               AND (p.`CreatedAt` < k.`CreatedAt` OR (p.`CreatedAt` = k.`CreatedAt` AND p.`Id` < k.`Id`))))
      AND k.`OccurredAt` <= p.`OccurredAt` + INTERVAL 60 SECOND);";

        public const string DeleteCopiedSql = @"
DELETE e FROM `subscription_revenue_events` e
JOIN `revenue_events_duplicates_2026_12` x ON x.`Id` = e.`Id`;";

        // Down: the rows go back (those whose subscription still exists; the ledger has a foreign key).
        public const string TrimArchiveSql = @"
ALTER TABLE `revenue_events_duplicates_2026_12` DROP COLUMN `KeptEventId`, DROP COLUMN `MovedAt`;";

        public const string RestoreSql = @"
INSERT INTO `subscription_revenue_events`
SELECT x.* FROM `revenue_events_duplicates_2026_12` x
WHERE EXISTS (SELECT 1 FROM `subscriptions` s WHERE s.`Id` = x.`SubscriptionId`);";

        public const string DropArchiveSql = @"
DROP TABLE `revenue_events_duplicates_2026_12`;";

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "IdempotencyKey",
                table: "subscription_revenue_events",
                type: "varchar(128)",
                maxLength: 128,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            // Before the index, so the archive (CREATE TABLE ... LIKE) is a plain copy of the ledger's shape.
            migrationBuilder.Sql(CreateArchiveSql);
            migrationBuilder.Sql(ExtendArchiveSql);
            migrationBuilder.Sql(CopyDuplicatesSql);
            migrationBuilder.Sql(DeleteCopiedSql);

            migrationBuilder.CreateIndex(
                name: "ix_subscription_revenue_events_idempotency_key",
                table: "subscription_revenue_events",
                column: "IdempotencyKey",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_subscription_revenue_events_idempotency_key",
                table: "subscription_revenue_events");

            // While both tables still have the key column, so SELECT * lines up.
            migrationBuilder.Sql(TrimArchiveSql);
            migrationBuilder.Sql(RestoreSql);
            migrationBuilder.Sql(DropArchiveSql);

            migrationBuilder.DropColumn(
                name: "IdempotencyKey",
                table: "subscription_revenue_events");
        }
    }
}
