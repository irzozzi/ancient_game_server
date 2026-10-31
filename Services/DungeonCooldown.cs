using System;
using System.Data;
using System.Globalization;
using System.Threading.Tasks;
using AncientServer.Data;
using Microsoft.EntityFrameworkCore;

namespace AncientServer.Services
{
    /// <summary>
    /// S15: правило допуска в подземелье и поиск города, в котором лежит подземелье.
    ///
    /// Источник правила: /Users/yarul/Downloads/логика мира.docx, §3.4 —
    /// «любой игрок может побывать в каждом подземелье раз в сутки, обновляются
    /// с началом нового дня». Поэтому:
    /// <list type="bullet">
    /// <item>ограничение считается на пару «игрок + подземелье», а не на объект города:
    /// прохождение одного игрока не закрывает подземелье остальным;</item>
    /// <item>граница — начало новых суток (UTC, как и все прочие метки времени сервера),
    /// а не скользящие 24 часа от момента прохождения.</item>
    /// </list>
    ///
    /// Подземелья лежат в JSONB-колонке <c>Cities.Dungeons</c> (Models/City.cs,
    /// AncientGameContext), а отметки прохождения — в таблице <c>DungeonCompletions</c>.
    /// </summary>
    internal static class DungeonCooldown
    {
        /// <summary>Сутки прохождения в UTC: ключ персональной отметки.</summary>
        public static DateOnly CurrentDayUtc(DateTime nowUtc) => DateOnly.FromDateTime(nowUtc);

        /// <summary>Начало следующих суток в UTC — момент, когда допуск обновляется.</summary>
        public static DateTime NextDayStartUtc(DateTime nowUtc) =>
            DateTime.SpecifyKind(nowUtc.Date.AddDays(1), DateTimeKind.Utc);

        /// <summary>Полных (округлённых вверх) часов до обновления допуска; не меньше нуля.</summary>
        public static int HoursUntil(DateTime nowUtc, DateTime availableAtUtc)
        {
            var hours = (int)Math.Ceiling((availableAtUtc - nowUtc).TotalHours);
            return Math.Max(0, hours);
        }

        /// <summary>
        /// Найти город, в JSONB-массиве подземелий которого есть подземелье с указанным Id.
        /// Чтение без блокировки: результат нужен только для проверки «игрок в том городе»
        /// и повторного чтения подземелья. Город при прохождении не изменяется, поэтому
        /// блокировка строки города не берётся — иначе разные игроки одного города
        /// сериализовались бы друг за другом без основания.
        /// </summary>
        /// <returns>Id города или null, если такого подземелья нет ни в одном городе.</returns>
        public static async Task<int?> FindCityIdByDungeonAsync(AncientGameContext context, string dungeonId)
        {
            var connection = context.Database.GetDbConnection();
            // EF закрывает соединение после каждой неявной команды, поэтому перед прямой
            // ADO-командой его нужно открыть явно (контекст закроет его при освобождении).
            if (connection.State != ConnectionState.Open)
                await connection.OpenAsync();

            await using var command = connection.CreateCommand();
            command.CommandText = """
                SELECT "Id" FROM "Cities"
                WHERE "Dungeons" @> jsonb_build_array(jsonb_build_object('Id', @dungeon_id::text))
                ORDER BY "Id"
                LIMIT 1
                """;

            var parameter = command.CreateParameter();
            parameter.ParameterName = "dungeon_id";
            parameter.Value = dungeonId;
            command.Parameters.Add(parameter);

            var result = await command.ExecuteScalarAsync();
            return result is null or DBNull
                ? null
                : Convert.ToInt32(result, CultureInfo.InvariantCulture);
        }
    }
}
