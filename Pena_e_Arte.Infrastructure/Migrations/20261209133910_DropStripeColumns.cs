using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pena_e_Arte.Infrastructure.Migrations
{
    // W9-COL step 3b (9 Dec 2026), hand-authored: `dotnet ef migrations add` scaffolded this empty, because step 3a
    // (RemoveStripeColumnsFromModel) already took the nine Stripe properties out of the model and the snapshot. These
    // are the two DropIndex and nine DropColumn calls 3a withheld on purpose (precedent: DropLegacyPlanBillingFields).
    // Apply only after 3a is deployed and verified: then no running pod maps these columns.
    //
    // Production held 1 studio and 1 subscription with all nine columns empty when Phi gave the go (9 Dec 2026). Down
    // re-creates the columns nullable and EMPTY, with their old types and both indexes; the values themselves come back
    // only from DigitalOcean's backups.
    /// <inheritdoc />
    public partial class DropStripeColumns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_subscriptions_stripe_id",
                table: "subscriptions");

            migrationBuilder.DropIndex(
                name: "ix_subscription_invoice_payments_stripe_invoice_id",
                table: "subscription_invoice_payments");

            migrationBuilder.DropColumn(
                name: "RecurringDiscountPercent",
                table: "subscriptions");

            migrationBuilder.DropColumn(
                name: "StripeSubscriptionId",
                table: "subscriptions");

            migrationBuilder.DropColumn(
                name: "StripeInvoiceId",
                table: "subscription_refunds");

            migrationBuilder.DropColumn(
                name: "StripeRefundId",
                table: "subscription_refunds");

            migrationBuilder.DropColumn(
                name: "StripeInvoiceId",
                table: "subscription_invoice_payments");

            migrationBuilder.DropColumn(
                name: "StripePaymentIntentId",
                table: "subscription_invoice_payments");

            migrationBuilder.DropColumn(
                name: "StripeCustomerId",
                table: "studios");

            migrationBuilder.DropColumn(
                name: "ReferrerRewardCouponId",
                table: "referral_redemptions");

            migrationBuilder.DropColumn(
                name: "StripePriceId",
                table: "plan_prices");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // All nullable, as 3a left them (subscription_refunds.StripeInvoiceId included: 3a's own Down restores its
            // NOT NULL after filling the NULLs).
            migrationBuilder.AddColumn<decimal>(
                name: "RecurringDiscountPercent",
                table: "subscriptions",
                type: "decimal(5,2)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "StripeSubscriptionId",
                table: "subscriptions",
                type: "varchar(255)",
                maxLength: 255,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "StripeInvoiceId",
                table: "subscription_refunds",
                type: "varchar(255)",
                maxLength: 255,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "StripeRefundId",
                table: "subscription_refunds",
                type: "varchar(255)",
                maxLength: 255,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "StripeInvoiceId",
                table: "subscription_invoice_payments",
                type: "varchar(255)",
                maxLength: 255,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "StripePaymentIntentId",
                table: "subscription_invoice_payments",
                type: "varchar(255)",
                maxLength: 255,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "StripeCustomerId",
                table: "studios",
                type: "varchar(255)",
                maxLength: 255,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "ReferrerRewardCouponId",
                table: "referral_redemptions",
                type: "varchar(255)",
                maxLength: 255,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "StripePriceId",
                table: "plan_prices",
                type: "varchar(255)",
                maxLength: 255,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "ix_subscriptions_stripe_id",
                table: "subscriptions",
                column: "StripeSubscriptionId");

            migrationBuilder.CreateIndex(
                name: "ix_subscription_invoice_payments_stripe_invoice_id",
                table: "subscription_invoice_payments",
                column: "StripeInvoiceId",
                unique: true);
        }
    }
}
