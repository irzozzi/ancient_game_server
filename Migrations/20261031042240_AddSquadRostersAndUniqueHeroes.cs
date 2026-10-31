using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AncientServer.Migrations
{
    /// <inheritdoc />
    public partial class AddSquadRostersAndUniqueHeroes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Fail safely instead of deleting/converting existing duplicates with an invented price.
            migrationBuilder.Sql("""
                DO $guard$ BEGIN
                    IF EXISTS (SELECT 1 FROM "PlayerHeroes" GROUP BY "PlayerId", "TemplateId" HAVING count(*) > 1) THEN
                        RAISE EXCEPTION 'Duplicate owned hero templates found. Resolve explicitly before applying roster migration; no data was deleted.';
                    END IF;
                END $guard$;
                """);
            migrationBuilder.AddUniqueConstraint(
                name: "AK_PlayerHeroes_Id_PlayerId",
                table: "PlayerHeroes",
                columns: new[] { "Id", "PlayerId" });

            migrationBuilder.CreateTable(
                name: "Squads",
                columns: table => new
                {
                    Id = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    PlayerId = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Squads", x => x.Id);
                    table.UniqueConstraint("AK_Squads_Id_PlayerId", x => new { x.Id, x.PlayerId });
                    table.ForeignKey(
                        name: "FK_Squads_Players_PlayerId",
                        column: x => x.PlayerId,
                        principalTable: "Players",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SquadMembers",
                columns: table => new
                {
                    SquadId = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Position = table.Column<int>(type: "integer", nullable: false),
                    PlayerId = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    PlayerHeroId = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SquadMembers", x => new { x.SquadId, x.Position });
                    table.CheckConstraint("CK_SquadMembers_Position", "\"Position\" >= 1 AND \"Position\" <= 5");
                    table.ForeignKey(
                        name: "FK_SquadMembers_PlayerHeroes_PlayerHeroId_PlayerId",
                        columns: x => new { x.PlayerHeroId, x.PlayerId },
                        principalTable: "PlayerHeroes",
                        principalColumns: new[] { "Id", "PlayerId" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_SquadMembers_Squads_SquadId_PlayerId",
                        columns: x => new { x.SquadId, x.PlayerId },
                        principalTable: "Squads",
                        principalColumns: new[] { "Id", "PlayerId" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PlayerHeroes_PlayerId_TemplateId",
                table: "PlayerHeroes",
                columns: new[] { "PlayerId", "TemplateId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SquadMembers_PlayerHeroId",
                table: "SquadMembers",
                column: "PlayerHeroId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SquadMembers_PlayerHeroId_PlayerId",
                table: "SquadMembers",
                columns: new[] { "PlayerHeroId", "PlayerId" });

            migrationBuilder.CreateIndex(
                name: "IX_SquadMembers_SquadId_PlayerId",
                table: "SquadMembers",
                columns: new[] { "SquadId", "PlayerId" });

            migrationBuilder.CreateIndex(
                name: "IX_Squads_PlayerId",
                table: "Squads",
                column: "PlayerId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SquadMembers");

            migrationBuilder.DropTable(
                name: "Squads");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_PlayerHeroes_Id_PlayerId",
                table: "PlayerHeroes");

            migrationBuilder.DropIndex(
                name: "IX_PlayerHeroes_PlayerId_TemplateId",
                table: "PlayerHeroes");
        }
    }
}
