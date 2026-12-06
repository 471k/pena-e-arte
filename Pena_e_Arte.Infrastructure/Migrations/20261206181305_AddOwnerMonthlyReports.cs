using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pena_e_Arte.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddOwnerMonthlyReports : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Kind",
                table: "notification_logs",
                type: "varchar(32)",
                maxLength: 32,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<bool>(
                name: "BookedByClient",
                table: "appointments",
                type: "tinyint(1)",
                nullable: false,
                defaultValue: false);

            // W6: tag the reminder rows already sent, so the first monthly summary counts them. Only the shapes the
            // reminder jobs write exactly: the appointment reminder's email subject and text, and a scheduled
            // reminder's email-instead subject. A scheduled reminder's own text has no fixed shape and stays untagged.
            migrationBuilder.Sql(
                "UPDATE notification_logs SET Kind = 'Reminder' WHERE Kind IS NULL AND ("
                + "(Channel = 'Email' AND Subject LIKE 'Appointment Reminder %') "
                + "OR (Channel = 'Sms' AND Body LIKE 'Reminder: Your tattoo session is in %') "
                + "OR (Channel = 'Email' AND Subject LIKE 'Reminder from %' AND RecipientType IN ('Client', 'ExternalContact')));");

            migrationBuilder.CreateTable(
                name: "owner_monthly_reports",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                    Month = table.Column<DateOnly>(type: "date", nullable: false),
                    DepositsKeptCount = table.Column<int>(type: "int", nullable: false),
                    DepositsKeptAmount = table.Column<decimal>(type: "decimal(12,2)", precision: 12, scale: 2, nullable: false),
                    Currency = table.Column<string>(type: "varchar(3)", maxLength: 3, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    DepositsOtherCurrencyCount = table.Column<int>(type: "int", nullable: false),
                    AfterHoursBookingsCount = table.Column<int>(type: "int", nullable: false),
                    RemindersSentSms = table.Column<int>(type: "int", nullable: false),
                    RemindersSentEmail = table.Column<int>(type: "int", nullable: false),
                    GeneratedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    EmailedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    StudioId = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_owner_monthly_reports", x => x.Id);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "ix_notification_logs_studio_kind_sent_at",
                table: "notification_logs",
                columns: new[] { "StudioId", "Kind", "SentAt" });

            migrationBuilder.CreateIndex(
                name: "ix_owner_monthly_reports_studio_id",
                table: "owner_monthly_reports",
                column: "StudioId");

            migrationBuilder.CreateIndex(
                name: "ix_owner_monthly_reports_studio_month",
                table: "owner_monthly_reports",
                columns: new[] { "StudioId", "Month" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "owner_monthly_reports");

            migrationBuilder.DropIndex(
                name: "ix_notification_logs_studio_kind_sent_at",
                table: "notification_logs");

            migrationBuilder.DropColumn(
                name: "Kind",
                table: "notification_logs");

            migrationBuilder.DropColumn(
                name: "BookedByClient",
                table: "appointments");
        }
    }
}
