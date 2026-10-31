using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AncientServer.Migrations
{
    /// <summary>
    /// H02: таблица экземпляров героев игрока (ai-memory/HERO-OWNERSHIP.md §4, §5, §9).
    ///
    /// Миграция только добавляет таблицу <c>PlayerHeroes</c> и не меняет существующие таблицы:
    /// данные старых игроков не переписываются и не удаляются. Проверено на изолированном
    /// PostgreSQL (S12) — таблица создаётся на базе, где уже есть игроки (см.
    /// AncientServer.Tests/PlayerHeroMigrationTests.cs), к рабочей БД миграция не применялась.
    ///
    /// Уникального индекса (PlayerId, TemplateId) нет: вопрос Q1 не утверждён (§5 O-7, §8).
    /// Ограничения CK_PlayerHeroes_* дублируют диапазоны из книг (уровень 1…250, звёзды 1…12)
    /// и CONTENT-SCHEMA.md §5.2 (версия набора ≥ 1).
    /// </summary>
    public partial class AddPlayerHeroes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PlayerHeroes",
                columns: table => new
                {
                    Id = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    PlayerId = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    TemplateId = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    TemplateVersion = table.Column<int>(type: "integer", nullable: false),
                    Level = table.Column<int>(type: "integer", nullable: false),
                    Stars = table.Column<int>(type: "integer", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlayerHeroes", x => x.Id);
                    table.CheckConstraint("CK_PlayerHeroes_Level", "\"Level\" >= 1 AND \"Level\" <= 250");
                    table.CheckConstraint("CK_PlayerHeroes_Stars", "\"Stars\" >= 1 AND \"Stars\" <= 12");
                    table.CheckConstraint("CK_PlayerHeroes_TemplateVersion", "\"TemplateVersion\" >= 1");
                    table.ForeignKey(
                        name: "FK_PlayerHeroes_Players_PlayerId",
                        column: x => x.PlayerId,
                        principalTable: "Players",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PlayerHeroes_PlayerId",
                table: "PlayerHeroes",
                column: "PlayerId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PlayerHeroes");
        }
    }
}
