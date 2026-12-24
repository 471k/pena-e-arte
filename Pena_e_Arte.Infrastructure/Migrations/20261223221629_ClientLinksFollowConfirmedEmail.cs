using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pena_e_Arte.Infrastructure.Migrations
{
    /// <summary>
    /// 23 Dec 2026: a studio's client record is linked to an account once the account's email is confirmed
    /// (ClientRecordLinker). This brings the records from before that rule in line with it. Data only: the schema doesn't
    /// change, nothing is deleted, and each record is linked again when its account confirms the email. See
    /// docs/claude/architecture.md, Decisions Log.
    /// <para>The SQL is public so the integration test runs exactly this statement. A second run changes nothing.</para>
    /// </summary>
    public partial class ClientLinksFollowConfirmedEmail : Migration
    {
        public const string UnlinkUnconfirmedSql = @"
UPDATE `clients` c
JOIN `AspNetUsers` u ON u.`Id` = c.`UserId`
SET c.`UserId` = NULL, c.`UpdatedAt` = UTC_TIMESTAMP(6)
WHERE u.`EmailConfirmed` = 0;";

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(UnlinkUnconfirmedSql);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Nothing to undo in the schema. Which records were linked before isn't kept here; confirming the email links them.
        }
    }
}
