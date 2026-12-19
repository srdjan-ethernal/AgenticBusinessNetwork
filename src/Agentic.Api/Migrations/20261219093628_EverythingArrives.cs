using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Agentic.Api.Migrations
{
    /// <summary>Every message arrives in the conversation; the AI assistant sorts it (focused, other, spam) and writes only
    /// when the owner lets it. Messages that waited with an agent are moved in at start (Program.cs).</summary>
    public partial class EverythingArrives : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "InThread",
                table: "Intents",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "ByAgent",
                table: "DirectMessages",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "AFolder",
                table: "Conversations",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "BFolder",
                table: "Conversations",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "LastByAgent",
                table: "Conversations",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            // The assistant asks senders questions only when the owner turns that on. It was on by default and nobody was asked.
            migrationBuilder.Sql("""UPDATE "Policies" SET "Json" = replace("Json", '"autoQuestion":true', '"autoQuestion":false') WHERE "Json" LIKE '%"autoQuestion":true%';""");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "InThread",
                table: "Intents");

            migrationBuilder.DropColumn(
                name: "ByAgent",
                table: "DirectMessages");

            migrationBuilder.DropColumn(
                name: "AFolder",
                table: "Conversations");

            migrationBuilder.DropColumn(
                name: "BFolder",
                table: "Conversations");

            migrationBuilder.DropColumn(
                name: "LastByAgent",
                table: "Conversations");
        }
    }
}
