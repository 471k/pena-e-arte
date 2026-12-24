using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pena_e_Arte.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddCashPlanNoticeColumns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "CashNoticeAt",
                table: "subscriptions",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "CashNoticeFor",
                table: "subscriptions",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "CashReminderFor",
                table: "subscriptions",
                type: "datetime(6)",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CashNoticeAt",
                table: "subscriptions");

            migrationBuilder.DropColumn(
                name: "CashNoticeFor",
                table: "subscriptions");

            migrationBuilder.DropColumn(
                name: "CashReminderFor",
                table: "subscriptions");
        }
    }
}
