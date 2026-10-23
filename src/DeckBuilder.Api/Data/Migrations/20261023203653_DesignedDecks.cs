using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DeckBuilder.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class DesignedDecks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "PlanJson",
                table: "CustomDecks",
                type: "TEXT",
                nullable: true);

            // The changed theme decks a user kept become decks of their own (the themes are gone): same cards, format and dates.
            migrationBuilder.Sql("""
                INSERT INTO "CustomDecks" ("Id", "UserId", "Name", "Colors", "Format", "CardsJson", "PinnedJson", "PlanJson", "CreatedAt", "UpdatedAt")
                SELECT '00000000-0000-4000-8000-' || printf('%012d', "Id"), "UserId", substr('Saved deck ' || "UnitId", 1, 100), '', COALESCE("Format", ''),
                       "CardsJson", '[]', NULL, "CreatedAt", "UpdatedAt"
                FROM "SavedDecks";
                """);

            migrationBuilder.DropTable(
                name: "SavedDecks");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PlanJson",
                table: "CustomDecks");

            migrationBuilder.CreateTable(
                name: "SavedDecks",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    CardsJson = table.Column<string>(type: "TEXT", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    Format = table.Column<string>(type: "TEXT", maxLength: 20, nullable: true),
                    UnitId = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SavedDecks", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SavedDecks_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SavedDecks_UserId_UnitId",
                table: "SavedDecks",
                columns: new[] { "UserId", "UnitId" },
                unique: true);
        }
    }
}
