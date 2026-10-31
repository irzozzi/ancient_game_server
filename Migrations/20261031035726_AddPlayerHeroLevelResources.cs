using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AncientServer.Migrations
{
    /// <inheritdoc />
    public partial class AddPlayerHeroLevelResources : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PlayerHeroLevelResources",
                columns: table => new
                {
                    PlayerId = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    ShardsTier1 = table.Column<int>(type: "integer", nullable: false),
                    ShardsTier2 = table.Column<int>(type: "integer", nullable: false),
                    ShardsTier3 = table.Column<int>(type: "integer", nullable: false),
                    ShardsTier4 = table.Column<int>(type: "integer", nullable: false),
                    ShardsTier5 = table.Column<int>(type: "integer", nullable: false),
                    ShardsTier6 = table.Column<int>(type: "integer", nullable: false),
                    Badges = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlayerHeroLevelResources", x => x.PlayerId);
                    table.CheckConstraint("CK_PlayerHeroLevelResources_NonNegative", "\"ShardsTier1\" >= 0 AND \"ShardsTier2\" >= 0 AND \"ShardsTier3\" >= 0 AND \"ShardsTier4\" >= 0 AND \"ShardsTier5\" >= 0 AND \"ShardsTier6\" >= 0 AND \"Badges\" >= 0");
                    table.ForeignKey(
                        name: "FK_PlayerHeroLevelResources_Players_PlayerId",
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
                name: "PlayerHeroLevelResources");
        }
    }
}
