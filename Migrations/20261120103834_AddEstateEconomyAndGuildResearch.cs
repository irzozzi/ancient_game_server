using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AncientServer.Migrations
{
    /// <inheritdoc />
    public partial class AddEstateEconomyAndGuildResearch : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "EstateInventories",
                columns: table => new
                {
                    OwnerId = table.Column<string>(type: "character varying(32)", nullable: false),
                    Item = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Amount = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EstateInventories", x => new { x.OwnerId, x.Item });
                    table.CheckConstraint("CK_EstateInventories_Amount", "\"Amount\" >= 0");
                    table.ForeignKey(
                        name: "FK_EstateInventories_Players_OwnerId",
                        column: x => x.OwnerId,
                        principalTable: "Players",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "EstateOperations",
                columns: table => new
                {
                    Id = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    OwnerId = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    EstateId = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    TargetId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    RoomKind = table.Column<string>(type: "text", nullable: false),
                    TargetLevel = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    StartedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ReadyAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    SnapshotJson = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EstateOperations", x => x.Id);
                    table.CheckConstraint("CK_EstateOperations_State", "\"Kind\" IN ('build','shards','heal') AND \"Status\" IN ('running','ready','claimed')");
                    table.CheckConstraint("CK_EstateOperations_Time", "\"ReadyAtUtc\" >= \"StartedAtUtc\"");
                    table.ForeignKey(
                        name: "FK_EstateOperations_Estates_EstateId",
                        column: x => x.EstateId,
                        principalTable: "Estates",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_EstateOperations_Players_OwnerId",
                        column: x => x.OwnerId,
                        principalTable: "Players",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Guilds",
                columns: table => new
                {
                    Id = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Name = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ResearchJson = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Guilds", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "RoomProductions",
                columns: table => new
                {
                    RoomId = table.Column<string>(type: "character varying(32)", nullable: false),
                    OwnerId = table.Column<string>(type: "character varying(32)", nullable: false),
                    Resource = table.Column<string>(type: "text", nullable: false),
                    Buffer = table.Column<decimal>(type: "numeric(28,12)", precision: 28, scale: 12, nullable: false),
                    PerHour = table.Column<decimal>(type: "numeric(28,12)", precision: 28, scale: 12, nullable: false),
                    BufferCapacity = table.Column<int>(type: "integer", nullable: false),
                    AccruedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ContentVersion = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RoomProductions", x => x.RoomId);
                    table.CheckConstraint("CK_RoomProductions_Amounts", "\"Buffer\" >= 0 AND \"PerHour\" >= 0 AND \"BufferCapacity\" > 0 AND \"Buffer\" <= \"BufferCapacity\"");
                    table.ForeignKey(
                        name: "FK_RoomProductions_Players_OwnerId",
                        column: x => x.OwnerId,
                        principalTable: "Players",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_RoomProductions_Rooms_RoomId",
                        column: x => x.RoomId,
                        principalTable: "Rooms",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "GuildMemberships",
                columns: table => new
                {
                    PlayerId = table.Column<string>(type: "character varying(32)", nullable: false),
                    GuildId = table.Column<string>(type: "character varying(32)", nullable: false),
                    Role = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GuildMemberships", x => x.PlayerId);
                    table.CheckConstraint("CK_GuildMemberships_Role", "\"Role\" IN ('leader','officer','member')");
                    table.ForeignKey(
                        name: "FK_GuildMemberships_Guilds_GuildId",
                        column: x => x.GuildId,
                        principalTable: "Guilds",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_GuildMemberships_Players_PlayerId",
                        column: x => x.PlayerId,
                        principalTable: "Players",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_EstateOperations_EstateId",
                table: "EstateOperations",
                column: "EstateId",
                unique: true,
                filter: "\"Kind\" = 'build' AND \"Status\" <> 'claimed'");

            migrationBuilder.CreateIndex(
                name: "IX_EstateOperations_OwnerId_Kind_TargetId",
                table: "EstateOperations",
                columns: new[] { "OwnerId", "Kind", "TargetId" },
                unique: true,
                filter: "\"Status\" <> 'claimed'");

            migrationBuilder.CreateIndex(
                name: "IX_GuildMemberships_GuildId",
                table: "GuildMemberships",
                column: "GuildId",
                unique: true,
                filter: "\"Role\" = 'leader'");

            migrationBuilder.CreateIndex(
                name: "IX_GuildMemberships_GuildId_Role",
                table: "GuildMemberships",
                columns: new[] { "GuildId", "Role" });

            migrationBuilder.CreateIndex(
                name: "IX_RoomProductions_OwnerId",
                table: "RoomProductions",
                column: "OwnerId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "EstateInventories");

            migrationBuilder.DropTable(
                name: "EstateOperations");

            migrationBuilder.DropTable(
                name: "GuildMemberships");

            migrationBuilder.DropTable(
                name: "RoomProductions");

            migrationBuilder.DropTable(
                name: "Guilds");
        }
    }
}
