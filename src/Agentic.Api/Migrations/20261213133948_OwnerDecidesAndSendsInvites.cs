using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Agentic.Api.Migrations
{
    /// <summary>Agents no longer decline weak matches unless the owner turns that on. It was on by default and nobody was
    /// asked, so it goes off for existing accounts too. Invitations are sent by the members themselves, so mail to
    /// imported contacts that is still queued is dropped. Plain SQL that runs on SQLite and Postgres.</summary>
    public partial class OwnerDecidesAndSendsInvites : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""UPDATE "Policies" SET "Json" = replace("Json", '"autoDecline":true', '"autoDecline":false') WHERE "Json" LIKE '%"autoDecline":true%';""");
            migrationBuilder.Sql("""
                UPDATE "Contacts" SET "Status" = 'new', "InvitedAt" = NULL, "InviteCount" = 0
                WHERE "Status" = 'invited' AND "InviteCount" <= 1
                  AND "Id" IN (SELECT "ContactId" FROM "Outbox" WHERE "Kind" = 'invite' AND "Status" = 'pending' AND "ContactId" IS NOT NULL);
                """);
            migrationBuilder.Sql("""DELETE FROM "Outbox" WHERE "Kind" = 'invite' AND "Status" = 'pending';""");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Which owners had it on isn't kept, and dropped mail can't be brought back.
        }
    }
}
