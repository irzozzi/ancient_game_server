using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AncientServer.Migrations
{
    /// <inheritdoc />
    public partial class AddCombatSessions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Battles",
                columns: table => new
                {
                    Id = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    PlayerId = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    CommandId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    SquadId = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    CityId = table.Column<int>(type: "integer", nullable: false),
                    Kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    TargetId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Active = table.Column<bool>(type: "boolean", nullable: false),
                    Cancelled = table.Column<bool>(type: "boolean", nullable: false),
                    StartedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ReadyAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    FinishedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    SnapshotJson = table.Column<string>(type: "jsonb", nullable: false),
                    PlannedResultJson = table.Column<string>(type: "jsonb", nullable: false),
                    FinalResultJson = table.Column<string>(type: "jsonb", nullable: true),
                    ProfileId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Battles", x => x.Id);
                    table.CheckConstraint("CK_Battles_State", "\"Kind\" IN ('camp','dungeon') AND \"ReadyAtUtc\" >= \"StartedAtUtc\" AND ((\"Active\" AND \"FinishedAtUtc\" IS NULL AND \"FinalResultJson\" IS NULL AND NOT \"Cancelled\") OR (NOT \"Active\" AND \"FinishedAtUtc\" IS NOT NULL AND \"FinalResultJson\" IS NOT NULL))");
                    table.ForeignKey(
                        name: "FK_Battles_Players_PlayerId",
                        column: x => x.PlayerId,
                        principalTable: "Players",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "CombatTestWallets",
                columns: table => new
                {
                    PlayerId = table.Column<string>(type: "character varying(32)", nullable: false),
                    Tokens = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CombatTestWallets", x => x.PlayerId);
                    table.CheckConstraint("CK_CombatTestWallets_NonNegative", "\"Tokens\" >= 0");
                    table.ForeignKey(
                        name: "FK_CombatTestWallets_Players_PlayerId",
                        column: x => x.PlayerId,
                        principalTable: "Players",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "HeroCombatHealth",
                columns: table => new
                {
                    HeroId = table.Column<string>(type: "character varying(32)", nullable: false),
                    Health = table.Column<decimal>(type: "numeric", nullable: false),
                    MaxHealthAtSave = table.Column<decimal>(type: "numeric", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HeroCombatHealth", x => x.HeroId);
                    table.CheckConstraint("CK_HeroCombatHealth_Range", "\"MaxHealthAtSave\" > 0 AND \"Health\" >= 0 AND \"Health\" <= \"MaxHealthAtSave\"");
                    table.ForeignKey(
                        name: "FK_HeroCombatHealth_PlayerHeroes_HeroId",
                        column: x => x.HeroId,
                        principalTable: "PlayerHeroes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Battles_PlayerId",
                table: "Battles",
                column: "PlayerId",
                unique: true,
                filter: "\"Active\"");

            migrationBuilder.CreateIndex(
                name: "IX_Battles_PlayerId_CommandId",
                table: "Battles",
                columns: new[] { "PlayerId", "CommandId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Battles_TargetId",
                table: "Battles",
                column: "TargetId",
                unique: true,
                filter: "\"Active\" AND \"Kind\" = 'camp'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Battles");

            migrationBuilder.DropTable(
                name: "CombatTestWallets");

            migrationBuilder.DropTable(
                name: "HeroCombatHealth");
        }
    }
}
