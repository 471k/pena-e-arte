using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pena_e_Arte.Infrastructure.Migrations
{
    /// <summary>
    /// W1 S5a: the launch-offer flag on POK plan rows, added to the lookup index. The lookup index is also the one MySQL
    /// uses for fk_pok_subscription_plans_plans (PlanId leads it), so it can't be dropped first, as EF scaffolds it
    /// ("Cannot drop index ...: needed in a foreign key constraint"). The new shape is built under a temporary name, the
    /// old index dropped, and the new one renamed into place; Down does the same in reverse.
    /// </summary>
    public partial class AddPokPlanIsLaunchOffer : Migration
    {
        private const string Table = "pok_subscription_plans";
        private const string Lookup = "ix_pok_subscription_plans_lookup";
        private const string LookupTemp = "ix_pok_subscription_plans_lookup_tmp";

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsLaunchOffer",
                table: Table,
                type: "tinyint(1)",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: LookupTemp,
                table: Table,
                columns: new[] { "PlanId", "BillingInterval", "Currency", "IsFounding", "IsLaunchOffer", "IsActive" });

            migrationBuilder.DropIndex(name: Lookup, table: Table);

            migrationBuilder.RenameIndex(name: LookupTemp, newName: Lookup, table: Table);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: LookupTemp,
                table: Table,
                columns: new[] { "PlanId", "BillingInterval", "Currency", "IsFounding", "IsActive" });

            migrationBuilder.DropIndex(name: Lookup, table: Table);

            migrationBuilder.RenameIndex(name: LookupTemp, newName: Lookup, table: Table);

            migrationBuilder.DropColumn(name: "IsLaunchOffer", table: Table);
        }
    }
}
