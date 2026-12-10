using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pena_e_Arte.Infrastructure.Migrations
{
    /// <summary>
    /// 10 Dec 2026: <c>subscriptions.TrialWarningSentFor</c>, the trial end the owner's 48-hour warning was sent for
    /// (TrialExpiryWarningJob claims a warning by setting it; the hourly sweep sends one while it differs from the
    /// current end). Additive and nullable.
    /// <para>The backfill marks a Trialing row whose warning already went out for its CURRENT end before this column
    /// existed: a warning NotificationLog (same subject) for the studio, sent no earlier than 49 hours (48 plus the
    /// job's one-hour tolerance) before the end. Without it the first sweep after deploy would warn those trials a
    /// second time. A trial extended since its warning is not marked (the old warning is at least a day older than
    /// that), so it gets one for its new end. The SQL is public so the integration test runs exactly this statement.</para>
    /// </summary>
    public partial class AddSubscriptionTrialWarningSentFor : Migration
    {
        public const string BackfillSql = @"
UPDATE `subscriptions` s
SET s.`TrialWarningSentFor` = s.`TrialExpiresAt`
WHERE s.`Status` = 'Trialing'
  AND s.`TrialExpiresAt` IS NOT NULL
  AND s.`TrialWarningSentFor` IS NULL
  AND EXISTS (
      SELECT 1 FROM `notification_logs` n
      WHERE n.`StudioId` = s.`StudioId`
        AND n.`Subject` = 'Your TattooOS trial expires in 48 hours'
        AND n.`SentAt` >= s.`TrialExpiresAt` - INTERVAL 49 HOUR);";

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "TrialWarningSentFor",
                table: "subscriptions",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.Sql(BackfillSql);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "TrialWarningSentFor",
                table: "subscriptions");
        }
    }
}
