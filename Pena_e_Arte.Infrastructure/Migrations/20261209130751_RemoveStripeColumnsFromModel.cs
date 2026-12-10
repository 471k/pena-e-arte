using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pena_e_Arte.Infrastructure.Migrations
{
    // W9-COL step 3a (9 Dec 2026), hand-edited: drops nothing. The nine Stripe properties left the model, so EF
    // scaffolded two DropIndex and nine DropColumn calls. They are withheld on purpose: during this deploy's rollout the
    // old pods still map those columns, so the drop waits for step 3b (DropStripeColumns), once no running code maps
    // them (zero-downtime, two steps). The snapshot and the Designer stay as generated: they describe the model, which
    // no longer has the columns.
    //
    // The one change: subscription_refunds.StripeInvoiceId was NOT NULL with no default. The new model omits it from
    // every INSERT, which MySQL strict mode refuses, so it becomes nullable here. The other eight columns were already
    // nullable.
    /// <inheritdoc />
    public partial class RemoveStripeColumnsFromModel : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "StripeInvoiceId",
                table: "subscription_refunds",
                type: "varchar(255)",
                maxLength: 255,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "varchar(255)",
                oldMaxLength: 255)
                .Annotation("MySql:CharSet", "utf8mb4")
                .OldAnnotation("MySql:CharSet", "utf8mb4");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // MySQL refuses to make a column NOT NULL while a row holds NULL (error 1138, strict mode), and a default
            // does not fill existing rows. Rows written after 3a store NULL, so they get "" first: what every POK refund
            // stored before 3a.
            migrationBuilder.Sql(
                "UPDATE `subscription_refunds` SET `StripeInvoiceId` = '' WHERE `StripeInvoiceId` IS NULL;");

            migrationBuilder.AlterColumn<string>(
                name: "StripeInvoiceId",
                table: "subscription_refunds",
                type: "varchar(255)",
                maxLength: 255,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "varchar(255)",
                oldMaxLength: 255,
                oldNullable: true)
                .Annotation("MySql:CharSet", "utf8mb4")
                .OldAnnotation("MySql:CharSet", "utf8mb4");
        }
    }
}
