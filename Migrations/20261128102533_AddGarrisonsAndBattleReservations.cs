using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AncientServer.Migrations
{
    /// <inheritdoc />
    public partial class AddGarrisonsAndBattleReservations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "BattleReservation",
                columns: table => new
                {
                    HeroId = table.Column<string>(type: "character varying(32)", nullable: false),
                    OwnerId = table.Column<string>(type: "character varying(32)", nullable: false),
                    BattleId = table.Column<string>(type: "character varying(32)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BattleReservation", x => x.HeroId);
                    table.ForeignKey(
                        name: "FK_BattleReservation_Battles_BattleId",
                        column: x => x.BattleId,
                        principalTable: "Battles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_BattleReservation_PlayerHeroes_HeroId",
                        column: x => x.HeroId,
                        principalTable: "PlayerHeroes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_BattleReservation_Players_OwnerId",
                        column: x => x.OwnerId,
                        principalTable: "Players",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "CityGarrison",
                columns: table => new
                {
                    CityId = table.Column<int>(type: "integer", nullable: false),
                    OwnerId = table.Column<string>(type: "character varying(32)", nullable: false),
                    SquadId = table.Column<string>(type: "character varying(32)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CityGarrison", x => x.CityId);
                    table.ForeignKey(
                        name: "FK_CityGarrison_Cities_CityId",
                        column: x => x.CityId,
                        principalTable: "Cities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_CityGarrison_Players_OwnerId",
                        column: x => x.OwnerId,
                        principalTable: "Players",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_CityGarrison_Squads_SquadId",
                        column: x => x.SquadId,
                        principalTable: "Squads",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_BattleReservation_BattleId",
                table: "BattleReservation",
                column: "BattleId");

            migrationBuilder.CreateIndex(
                name: "IX_BattleReservation_OwnerId",
                table: "BattleReservation",
                column: "OwnerId");

            migrationBuilder.CreateIndex(
                name: "IX_CityGarrison_OwnerId",
                table: "CityGarrison",
                column: "OwnerId");

            migrationBuilder.CreateIndex(
                name: "IX_CityGarrison_SquadId",
                table: "CityGarrison",
                column: "SquadId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "BattleReservation");

            migrationBuilder.DropTable(
                name: "CityGarrison");
        }
    }
}
