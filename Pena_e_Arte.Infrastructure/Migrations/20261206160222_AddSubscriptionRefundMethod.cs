using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pena_e_Arte.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddSubscriptionRefundMethod : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Method",
                table: "subscription_refunds",
                type: "varchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Stripe")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<DateTime>(
                name: "PaidAt",
                table: "subscription_refunds",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "PaidByUserId",
                table: "subscription_refunds",
                type: "char(36)",
                nullable: true,
                collation: "ascii_general_ci");

            migrationBuilder.AddColumn<string>(
                name: "TransferReference",
                table: "subscription_refunds",
                type: "varchar(64)",
                maxLength: 64,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "ix_subscription_refunds_method_status",
                table: "subscription_refunds",
                columns: new[] { "Method", "Status" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_subscription_refunds_method_status",
                table: "subscription_refunds");

            migrationBuilder.DropColumn(
                name: "Method",
                table: "subscription_refunds");

            migrationBuilder.DropColumn(
                name: "PaidAt",
                table: "subscription_refunds");

            migrationBuilder.DropColumn(
                name: "PaidByUserId",
                table: "subscription_refunds");

            migrationBuilder.DropColumn(
                name: "TransferReference",
                table: "subscription_refunds");
        }
    }
}
