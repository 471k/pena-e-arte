using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pena_e_Arte.Infrastructure.Migrations
{
    /// <summary>
    /// W1 S3: POK charges are recorded as subscription payments. StripeInvoiceId becomes nullable and PokChargeId
    /// (unique) is added; exactly one of the two is set per row (enforced in code). Additive and safe with old pods
    /// running: they always write StripeInvoiceId.
    /// </summary>
    public partial class AddPokChargeIdToSubscriptionInvoicePayments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "StripeInvoiceId",
                table: "subscription_invoice_payments",
                type: "varchar(255)",
                maxLength: 255,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "varchar(255)",
                oldMaxLength: 255)
                .Annotation("MySql:CharSet", "utf8mb4")
                .OldAnnotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "PokChargeId",
                table: "subscription_invoice_payments",
                type: "varchar(80)",
                maxLength: 80,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "ix_subscription_invoice_payments_pok_charge_id",
                table: "subscription_invoice_payments",
                column: "PokChargeId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_subscription_invoice_payments_pok_charge_id",
                table: "subscription_invoice_payments");

            // POK charge rows keep their id in StripeInvoiceId ("pok:" + charge id: unique, never a real Stripe id), so
            // a rollback neither loses payments nor breaks the unique index. Must run before PokChargeId is dropped.
            migrationBuilder.Sql(
                "UPDATE `subscription_invoice_payments` SET `StripeInvoiceId` = CONCAT('pok:', `PokChargeId`) " +
                "WHERE `StripeInvoiceId` IS NULL AND `PokChargeId` IS NOT NULL;");
            migrationBuilder.Sql(
                "UPDATE `subscription_invoice_payments` SET `StripeInvoiceId` = CONCAT('none:', `Id`) " +
                "WHERE `StripeInvoiceId` IS NULL;");

            migrationBuilder.DropColumn(
                name: "PokChargeId",
                table: "subscription_invoice_payments");

            migrationBuilder.AlterColumn<string>(
                name: "StripeInvoiceId",
                table: "subscription_invoice_payments",
                type: "varchar(255)",
                maxLength: 255,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "varchar(255)",
                oldMaxLength: 255,
                oldNullable: true)
                .Annotation("MySql:CharSet", "utf8mb4")
                .OldAnnotation("MySql:CharSet", "utf8mb4");
        }
    }
}
