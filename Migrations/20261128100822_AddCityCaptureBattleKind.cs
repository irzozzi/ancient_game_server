using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AncientServer.Migrations
{
    /// <inheritdoc />
    public partial class AddCityCaptureBattleKind : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Battles_State",
                table: "Battles");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Battles_State",
                table: "Battles",
                sql: "\"Kind\" IN ('camp','dungeon','city') AND \"ReadyAtUtc\" >= \"StartedAtUtc\" AND ((\"Active\" AND \"FinishedAtUtc\" IS NULL AND \"FinalResultJson\" IS NULL AND NOT \"Cancelled\") OR (NOT \"Active\" AND \"FinishedAtUtc\" IS NOT NULL AND \"FinalResultJson\" IS NOT NULL))");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Battles_State",
                table: "Battles");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Battles_State",
                table: "Battles",
                sql: "\"Kind\" IN ('camp','dungeon') AND \"ReadyAtUtc\" >= \"StartedAtUtc\" AND ((\"Active\" AND \"FinishedAtUtc\" IS NULL AND \"FinalResultJson\" IS NULL AND NOT \"Cancelled\") OR (NOT \"Active\" AND \"FinishedAtUtc\" IS NOT NULL AND \"FinalResultJson\" IS NOT NULL))");
        }
    }
}
