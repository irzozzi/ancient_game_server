using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AncientServer.Migrations
{
    /// <inheritdoc />
    public partial class AddHeroFragments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PlayerHeroFragments",
                columns: table => new
                {
                    HeroId = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Amount = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlayerHeroFragments", x => x.HeroId);
                    table.CheckConstraint("CK_PlayerHeroFragments_Amount", "\"Amount\" >= 0");
                    table.ForeignKey(
                        name: "FK_PlayerHeroFragments_PlayerHeroes_HeroId",
                        column: x => x.HeroId,
                        principalTable: "PlayerHeroes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PlayerHeroFragments");
        }
    }
}
