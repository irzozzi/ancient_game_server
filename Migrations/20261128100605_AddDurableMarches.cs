using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AncientServer.Migrations
{
    /// <inheritdoc />
    public partial class AddDurableMarches : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Marches",
                columns: table => new
                {
                    Id = table.Column<string>(type: "text", nullable: false),
                    OwnerId = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    SquadId = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    OriginCityId = table.Column<int>(type: "integer", nullable: false),
                    TargetCityId = table.Column<int>(type: "integer", nullable: false),
                    Kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    TargetId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    CommandId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Status = table.Column<string>(type: "text", nullable: false),
                    Active = table.Column<bool>(type: "boolean", nullable: false),
                    StartedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ArrivesAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ReturnedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    BattleId = table.Column<string>(type: "text", nullable: true),
                    TravelTicks = table.Column<long>(type: "bigint", nullable: false),
                    CargoResource = table.Column<string>(type: "text", nullable: true),
                    CargoAmount = table.Column<int>(type: "integer", nullable: false),
                    ResultCode = table.Column<string>(type: "text", nullable: true),
                    BalanceVersion = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Marches", x => x.Id);
                    table.CheckConstraint("CK_Marches_State", "(\"Active\" AND \"Status\" IN ('outbound','arrived','gathering','battling','returning') AND \"ReturnedAtUtc\" IS NULL) OR (NOT \"Active\" AND \"Status\" = 'returned' AND \"ReturnedAtUtc\" IS NOT NULL)");
                    table.CheckConstraint("CK_Marches_Time", "\"ArrivesAtUtc\" >= \"StartedAtUtc\"");
                    table.ForeignKey(
                        name: "FK_Marches_Players_OwnerId",
                        column: x => x.OwnerId,
                        principalTable: "Players",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Marches_Squads_SquadId",
                        column: x => x.SquadId,
                        principalTable: "Squads",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Marches_OwnerId_CommandId",
                table: "Marches",
                columns: new[] { "OwnerId", "CommandId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Marches_SquadId",
                table: "Marches",
                column: "SquadId",
                unique: true,
                filter: "\"Active\"");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Marches");
        }
    }
}
