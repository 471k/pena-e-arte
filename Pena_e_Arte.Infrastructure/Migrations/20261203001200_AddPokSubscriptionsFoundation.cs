using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pena_e_Arte.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddPokSubscriptionsFoundation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "PokMerchantId",
                table: "subscriptions",
                type: "varchar(64)",
                maxLength: 64,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "PokSubscriptionId",
                table: "subscriptions",
                type: "varchar(64)",
                maxLength: 64,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<Guid>(
                name: "PokSubscriptionPlanId",
                table: "subscriptions",
                type: "char(36)",
                nullable: true,
                collation: "ascii_general_ci");

            migrationBuilder.CreateTable(
                name: "pok_subscription_events",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                    EventId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    EventType = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    PokSubscriptionId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    PokPlanId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    SubscriptionStatus = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    EventCreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    ReceivedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    RawBody = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    ProcessedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    ProcessingAttempts = table.Column<int>(type: "int", nullable: false),
                    LastError = table.Column<string>(type: "varchar(255)", maxLength: 255, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pok_subscription_events", x => x.Id);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "pok_subscription_plans",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                    PlanId = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                    BillingInterval = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    Currency = table.Column<string>(type: "varchar(3)", maxLength: 3, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    Amount = table.Column<decimal>(type: "decimal(10,2)", precision: 10, scale: 2, nullable: false),
                    TotalCycles = table.Column<int>(type: "int", nullable: true),
                    IsFounding = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    PokMerchantId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    PokPlanId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    WebhookSecretPath = table.Column<string>(type: "varchar(255)", maxLength: 255, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    IsActive = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    ArchivedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pok_subscription_plans", x => x.Id);
                    table.ForeignKey(
                        name: "fk_pok_subscription_plans_plans",
                        column: x => x.PlanId,
                        principalTable: "plans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "ix_subscriptions_pok_subscription_id",
                table: "subscriptions",
                column: "PokSubscriptionId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_subscriptions_PokSubscriptionPlanId",
                table: "subscriptions",
                column: "PokSubscriptionPlanId");

            migrationBuilder.CreateIndex(
                name: "ix_pok_subscription_events_event_id",
                table: "pok_subscription_events",
                column: "EventId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_pok_subscription_events_processed_at",
                table: "pok_subscription_events",
                column: "ProcessedAt");

            migrationBuilder.CreateIndex(
                name: "ix_pok_subscription_events_subscription_created",
                table: "pok_subscription_events",
                columns: new[] { "PokSubscriptionId", "EventCreatedAt" });

            migrationBuilder.CreateIndex(
                name: "ix_pok_subscription_plans_lookup",
                table: "pok_subscription_plans",
                columns: new[] { "PlanId", "BillingInterval", "Currency", "IsFounding", "IsActive" });

            migrationBuilder.CreateIndex(
                name: "ix_pok_subscription_plans_pok_plan_id",
                table: "pok_subscription_plans",
                column: "PokPlanId",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "fk_subscriptions_pok_subscription_plans",
                table: "subscriptions",
                column: "PokSubscriptionPlanId",
                principalTable: "pok_subscription_plans",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_subscriptions_pok_subscription_plans",
                table: "subscriptions");

            migrationBuilder.DropTable(
                name: "pok_subscription_events");

            migrationBuilder.DropTable(
                name: "pok_subscription_plans");

            migrationBuilder.DropIndex(
                name: "ix_subscriptions_pok_subscription_id",
                table: "subscriptions");

            migrationBuilder.DropIndex(
                name: "IX_subscriptions_PokSubscriptionPlanId",
                table: "subscriptions");

            migrationBuilder.DropColumn(
                name: "PokMerchantId",
                table: "subscriptions");

            migrationBuilder.DropColumn(
                name: "PokSubscriptionId",
                table: "subscriptions");

            migrationBuilder.DropColumn(
                name: "PokSubscriptionPlanId",
                table: "subscriptions");
        }
    }
}
