using System;
using System.Data;
using System.Globalization;
using System.Threading.Tasks;
using AncientServer.Data;
using Microsoft.EntityFrameworkCore;

namespace AncientServer.Services
{
    /// <summary>
    /// S14: поиск строки города, в JSONB-массиве мобов которой лежит атакуемый моб.
    /// Мобы хранятся в <c>Cities.MobCamps</c> (<c>Models/City.cs</c>, <c>AncientGameContext</c>),
    /// поэтому EF обновляет колонку целиком: без блокировки строки два одновременных удара
    /// прочитали бы живого моба, оба посчитали его убитым и оба выдали награду.
    ///
    /// Сама блокировка выполняется общими методами <see cref="GatheringLock.LockCityAsync"/>
    /// и <see cref="GatheringLock.LockPlayerAsync"/>: они не зависят от вида контента и держат
    /// единый порядок «сначала город, затем игрок». Общий порядок исключает взаимные блокировки
    /// между сбором (S13) и атакой в одном городе.
    /// </summary>
    internal static class MobAttackLock
    {
        /// <summary>
        /// Найти город, в JSONB-массиве мобов которого есть моб с указанным Id.
        /// Чтение без блокировки: результат используется только как подсказка, какую строку
        /// заблокировать. После блокировки город и моб ищутся заново.
        /// </summary>
        /// <returns>Id города или null, если такого моба нет ни в одном городе.</returns>
        public static async Task<int?> FindCityIdByMobAsync(AncientGameContext context, string mobId)
        {
            var connection = context.Database.GetDbConnection();
            // EF закрывает соединение после каждой неявной команды, поэтому перед прямой
            // ADO-командой его нужно открыть явно (контекст закроет его при освобождении).
            if (connection.State != ConnectionState.Open)
                await connection.OpenAsync();

            await using var command = connection.CreateCommand();
            command.CommandText = """
                SELECT "Id" FROM "Cities"
                WHERE "MobCamps" @> jsonb_build_array(jsonb_build_object('Id', @mob_id::text))
                ORDER BY "Id"
                LIMIT 1
                """;

            var parameter = command.CreateParameter();
            parameter.ParameterName = "mob_id";
            parameter.Value = mobId;
            command.Parameters.Add(parameter);

            var result = await command.ExecuteScalarAsync();
            return result is null or DBNull
                ? null
                : Convert.ToInt32(result, CultureInfo.InvariantCulture);
        }
    }
}
