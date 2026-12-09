using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pena_e_Arte.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddPokPeriodEndChargeRetriesAndStepUpEndRequest : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "FailedAt",
                table: "pok_period_end_charges",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "NextRetryAt",
                table: "pok_period_end_charges",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "PlanKeptAt",
                table: "pok_period_end_charges",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RetryCount",
                table: "pok_period_end_charges",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "EndRequestedAt",
                table: "launch_offer_step_ups",
                type: "datetime(6)",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "FailedAt",
                table: "pok_period_end_charges");

            migrationBuilder.DropColumn(
                name: "NextRetryAt",
                table: "pok_period_end_charges");

            migrationBuilder.DropColumn(
                name: "PlanKeptAt",
                table: "pok_period_end_charges");

            migrationBuilder.DropColumn(
                name: "RetryCount",
                table: "pok_period_end_charges");

            migrationBuilder.DropColumn(
                name: "EndRequestedAt",
                table: "launch_offer_step_ups");
        }
    }
}
