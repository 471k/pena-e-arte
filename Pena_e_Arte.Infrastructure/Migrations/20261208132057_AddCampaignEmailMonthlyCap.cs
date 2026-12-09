using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pena_e_Arte.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddCampaignEmailMonthlyCap : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "MaxCampaignEmailsPerMonth",
                table: "plans",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FailureReason",
                table: "campaigns",
                type: "varchar(500)",
                maxLength: 500,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "MaxCampaignEmailsPerMonth",
                table: "plans");

            migrationBuilder.DropColumn(
                name: "FailureReason",
                table: "campaigns");
        }
    }
}
