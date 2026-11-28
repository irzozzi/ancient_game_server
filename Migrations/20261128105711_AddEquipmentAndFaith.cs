using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AncientServer.Migrations
{
    /// <inheritdoc />
    public partial class AddEquipmentAndFaith : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "EquipmentItems",
                columns: table => new
                {
                    Id = table.Column<string>(type: "text", nullable: false),
                    OwnerId = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    HeroId = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    Slot = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Level = table.Column<int>(type: "integer", nullable: false),
                    Attack = table.Column<decimal>(type: "numeric", nullable: false),
                    Health = table.Column<decimal>(type: "numeric", nullable: false),
                    Armor = table.Column<int>(type: "integer", nullable: false),
                    BalanceVersion = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EquipmentItems", x => x.Id);
                    table.CheckConstraint("CK_EquipmentItems_Stats", "\"Level\" BETWEEN 1 AND 35 AND \"Attack\" >= 0 AND \"Health\" >= 0 AND \"Armor\" >= 0");
                    table.ForeignKey(
                        name: "FK_EquipmentItems_PlayerHeroes_HeroId_OwnerId",
                        columns: x => new { x.HeroId, x.OwnerId },
                        principalTable: "PlayerHeroes",
                        principalColumns: new[] { "Id", "PlayerId" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_EquipmentItems_Players_OwnerId",
                        column: x => x.OwnerId,
                        principalTable: "Players",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "FaithProgress",
                columns: table => new
                {
                    OwnerId = table.Column<string>(type: "character varying(32)", nullable: false),
                    Followers = table.Column<int>(type: "integer", nullable: false),
                    Buffer = table.Column<decimal>(type: "numeric(28,12)", precision: 28, scale: 12, nullable: false),
                    PerHour = table.Column<decimal>(type: "numeric(28,12)", precision: 28, scale: 12, nullable: false),
                    BufferCapacity = table.Column<int>(type: "integer", nullable: false),
                    AccruedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    BalanceVersion = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FaithProgress", x => x.OwnerId);
                    table.CheckConstraint("CK_FaithProgress_Amounts", "\"Followers\" >= 0 AND \"Buffer\" >= 0 AND \"Buffer\" <= \"BufferCapacity\" AND \"BufferCapacity\" > 0 AND \"PerHour\" >= 0");
                    table.ForeignKey(
                        name: "FK_FaithProgress_Players_OwnerId",
                        column: x => x.OwnerId,
                        principalTable: "Players",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_EquipmentItems_HeroId_OwnerId",
                table: "EquipmentItems",
                columns: new[] { "HeroId", "OwnerId" });

            migrationBuilder.CreateIndex(
                name: "IX_EquipmentItems_HeroId_Slot",
                table: "EquipmentItems",
                columns: new[] { "HeroId", "Slot" },
                unique: true,
                filter: "\"HeroId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_EquipmentItems_OwnerId",
                table: "EquipmentItems",
                column: "OwnerId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "EquipmentItems");

            migrationBuilder.DropTable(
                name: "FaithProgress");
        }
    }
}
