using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace AncientServer.Migrations
{
    /// <inheritdoc />
    public partial class AddAccountCampaignAndGuildActivity : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Battles_State",
                table: "Battles");

            migrationBuilder.AddColumn<string>(
                name: "AccountId",
                table: "Players",
                type: "character varying(32)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CreationCommand",
                table: "Players",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Announcement",
                table: "Guilds",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<DateTime>(
                name: "JoinedAtUtc",
                table: "GuildMemberships",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "CampaignClears",
                columns: table => new
                {
                    PlayerId = table.Column<string>(type: "character varying(32)", nullable: false),
                    StageId = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    BattleId = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    ClearedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CampaignClears", x => new { x.PlayerId, x.StageId });
                    table.ForeignKey(
                        name: "FK_CampaignClears_Players_PlayerId",
                        column: x => x.PlayerId,
                        principalTable: "Players",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "GameAccounts",
                columns: table => new
                {
                    Id = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Login = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    LoginKey = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    PasswordHash = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GameAccounts", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "GuildEvents",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    GuildId = table.Column<string>(type: "character varying(32)", nullable: false),
                    Category = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Text = table.Column<string>(type: "character varying(350)", maxLength: 350, nullable: false),
                    OccurredAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GuildEvents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_GuildEvents_Guilds_GuildId",
                        column: x => x.GuildId,
                        principalTable: "Guilds",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Players_AccountId_CreationCommand",
                table: "Players",
                columns: new[] { "AccountId", "CreationCommand" },
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Battles_State",
                table: "Battles",
                sql: "\"Kind\" IN ('camp','dungeon','city','campaign') AND \"ReadyAtUtc\" >= \"StartedAtUtc\" AND ((\"Active\" AND \"FinishedAtUtc\" IS NULL AND \"FinalResultJson\" IS NULL AND NOT \"Cancelled\") OR (NOT \"Active\" AND \"FinishedAtUtc\" IS NOT NULL AND \"FinalResultJson\" IS NOT NULL))");

            migrationBuilder.CreateIndex(
                name: "IX_GameAccounts_LoginKey",
                table: "GameAccounts",
                column: "LoginKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_GuildEvents_GuildId_OccurredAtUtc",
                table: "GuildEvents",
                columns: new[] { "GuildId", "OccurredAtUtc" });

            migrationBuilder.AddForeignKey(
                name: "FK_Players_GameAccounts_AccountId",
                table: "Players",
                column: "AccountId",
                principalTable: "GameAccounts",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Players_GameAccounts_AccountId",
                table: "Players");

            migrationBuilder.DropTable(
                name: "CampaignClears");

            migrationBuilder.DropTable(
                name: "GameAccounts");

            migrationBuilder.DropTable(
                name: "GuildEvents");

            migrationBuilder.DropIndex(
                name: "IX_Players_AccountId_CreationCommand",
                table: "Players");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Battles_State",
                table: "Battles");

            migrationBuilder.DropColumn(
                name: "AccountId",
                table: "Players");

            migrationBuilder.DropColumn(
                name: "CreationCommand",
                table: "Players");

            migrationBuilder.DropColumn(
                name: "Announcement",
                table: "Guilds");

            migrationBuilder.DropColumn(
                name: "JoinedAtUtc",
                table: "GuildMemberships");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Battles_State",
                table: "Battles",
                sql: "\"Kind\" IN ('camp','dungeon','city') AND \"ReadyAtUtc\" >= \"StartedAtUtc\" AND ((\"Active\" AND \"FinishedAtUtc\" IS NULL AND \"FinalResultJson\" IS NULL AND NOT \"Cancelled\") OR (NOT \"Active\" AND \"FinishedAtUtc\" IS NOT NULL AND \"FinalResultJson\" IS NOT NULL))");
        }
    }
}
