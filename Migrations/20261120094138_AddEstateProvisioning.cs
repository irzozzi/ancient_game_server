using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AncientServer.Migrations
{
    /// <inheritdoc />
    public partial class AddEstateProvisioning : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Estates_OwnerId",
                table: "Estates");

            migrationBuilder.AddColumn<int>(
                name: "DonationCoins",
                table: "Players",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "CommandReceipts",
                columns: table => new
                {
                    Id = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    OwnerId = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Scope = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    CommandId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Fingerprint = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    OperationId = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    ResponseStatus = table.Column<int>(type: "integer", nullable: false),
                    ResponseJson = table.Column<string>(type: "text", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CommandReceipts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CommandReceipts_Players_OwnerId",
                        column: x => x.OwnerId,
                        principalTable: "Players",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_Players_DonationCoins_NonNegative",
                table: "Players",
                sql: "\"DonationCoins\" >= 0");

            migrationBuilder.CreateIndex(
                name: "UX_Estates_OwnerId",
                table: "Estates",
                column: "OwnerId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CommandReceipts_OperationId",
                table: "CommandReceipts",
                column: "OperationId");

            migrationBuilder.CreateIndex(
                name: "UX_CommandReceipts_Owner_Scope_Command",
                table: "CommandReceipts",
                columns: new[] { "OwnerId", "Scope", "CommandId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CommandReceipts");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Players_DonationCoins_NonNegative",
                table: "Players");

            migrationBuilder.DropIndex(
                name: "UX_Estates_OwnerId",
                table: "Estates");

            migrationBuilder.DropColumn(
                name: "DonationCoins",
                table: "Players");

            migrationBuilder.CreateIndex(
                name: "IX_Estates_OwnerId",
                table: "Estates",
                column: "OwnerId");
        }
    }
}
