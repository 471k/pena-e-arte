using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pena_e_Arte.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ExtendSupportRequests : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<Guid>(
                name: "SubmitterUserId",
                table: "FeedbackReports",
                type: "char(36)",
                nullable: true,
                collation: "ascii_general_ci",
                oldClrType: typeof(Guid),
                oldType: "char(36)")
                .OldAnnotation("Relational:Collation", "ascii_general_ci");

            migrationBuilder.AlterColumn<Guid>(
                name: "StudioId",
                table: "FeedbackReports",
                type: "char(36)",
                nullable: true,
                collation: "ascii_general_ci",
                oldClrType: typeof(Guid),
                oldType: "char(36)")
                .OldAnnotation("Relational:Collation", "ascii_general_ci");

            migrationBuilder.AddColumn<bool>(
                name: "AboutStudioOwner",
                table: "FeedbackReports",
                type: "tinyint(1)",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<Guid>(
                name: "AssignedToUserId",
                table: "FeedbackReports",
                type: "char(36)",
                nullable: true,
                collation: "ascii_general_ci");

            migrationBuilder.AddColumn<string>(
                name: "Category",
                table: "FeedbackReports",
                type: "varchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Other")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "GuestEmail",
                table: "FeedbackReports",
                type: "varchar(254)",
                maxLength: 254,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<DateTime>(
                name: "RequesterReadAt",
                table: "FeedbackReports",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RoutedTo",
                table: "FeedbackReports",
                type: "varchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "PlatformAdmin")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "Source",
                table: "FeedbackReports",
                type: "varchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Form")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<Guid>(
                name: "SupportConversationId",
                table: "FeedbackReports",
                type: "char(36)",
                nullable: true,
                collation: "ascii_general_ci");

            migrationBuilder.CreateIndex(
                name: "IX_FeedbackReports_SubmitterUserId",
                table: "FeedbackReports",
                column: "SubmitterUserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_FeedbackReports_SubmitterUserId",
                table: "FeedbackReports");

            migrationBuilder.DropColumn(
                name: "AboutStudioOwner",
                table: "FeedbackReports");

            migrationBuilder.DropColumn(
                name: "AssignedToUserId",
                table: "FeedbackReports");

            migrationBuilder.DropColumn(
                name: "Category",
                table: "FeedbackReports");

            migrationBuilder.DropColumn(
                name: "GuestEmail",
                table: "FeedbackReports");

            migrationBuilder.DropColumn(
                name: "RequesterReadAt",
                table: "FeedbackReports");

            migrationBuilder.DropColumn(
                name: "RoutedTo",
                table: "FeedbackReports");

            migrationBuilder.DropColumn(
                name: "Source",
                table: "FeedbackReports");

            migrationBuilder.DropColumn(
                name: "SupportConversationId",
                table: "FeedbackReports");

            migrationBuilder.AlterColumn<Guid>(
                name: "SubmitterUserId",
                table: "FeedbackReports",
                type: "char(36)",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                collation: "ascii_general_ci",
                oldClrType: typeof(Guid),
                oldType: "char(36)",
                oldNullable: true)
                .OldAnnotation("Relational:Collation", "ascii_general_ci");

            migrationBuilder.AlterColumn<Guid>(
                name: "StudioId",
                table: "FeedbackReports",
                type: "char(36)",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                collation: "ascii_general_ci",
                oldClrType: typeof(Guid),
                oldType: "char(36)",
                oldNullable: true)
                .OldAnnotation("Relational:Collation", "ascii_general_ci");
        }
    }
}
