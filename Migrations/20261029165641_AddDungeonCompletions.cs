using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AncientServer.Migrations
{
    /// <inheritdoc />
    public partial class AddDungeonCompletions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "DungeonCompletions",
                columns: table => new
                {
                    PlayerId = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    DungeonId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    CompletedOn = table.Column<DateOnly>(type: "date", nullable: false),
                    CompletedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DungeonCompletions", x => new { x.PlayerId, x.DungeonId, x.CompletedOn });
                    table.ForeignKey(
                        name: "FK_DungeonCompletions_Players_PlayerId",
                        column: x => x.PlayerId,
                        principalTable: "Players",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DungeonCompletions");
        }
    }
}
