using System;
using System.Data;
using System.Globalization;
using System.Threading.Tasks;
using AncientServer.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace AncientServer.Services
{
    /// <summary>
    /// S13: минимальная атомарная стратегия для добычи. Шахты лежат в JSONB-колонке
    /// <c>Cities.Mines</c>, поэтому частичное обновление JSONB «на месте» невозможно:
    /// сервер читает весь массив, меняет одну шахту и записывает колонку целиком.
    /// Два процесса, прочитавшие одинаковый остаток, иначе выдали бы ресурс дважды
    /// и затёрли обновление друг друга.
    ///
    /// S15/S16 переиспользуют <see cref="LockPlayerAsync"/>, а S16 добавил
    /// <see cref="LockPromoCodeAsync"/>: это общий примитив блокировки строки,
    /// единственная реализация <c>SELECT ... FOR UPDATE</c> в проекте.
    ///
    /// Защита строится на блокировках строк в PostgreSQL, а не на lock в памяти процесса:
    /// <list type="number">
    /// <item>транзакция открывается до первой блокировки;</item>
    /// <item><c>SELECT ... FOR UPDATE</c> по городу сериализует всех, кто добывает в этом городе,
    /// включая другие экземпляры сервера и другие процессы;</item>
    /// <item><c>SELECT ... FOR UPDATE</c> по игроку сериализует начисления одному игроку;</item>
    /// <item>сущности читаются заново уже под блокировкой, поэтому расчёт идёт по актуальному
    /// остатку, а не по устаревшей копии;</item>
    /// <item>шахта и игрок сохраняются одним <c>SaveChanges</c> в этой же транзакции,
    /// поэтому откат возвращает обе стороны.</item>
    /// </list>
    ///
    /// Порядок блокировок фиксирован (сначала город, затем игрок), поэтому взаимных
    /// блокировок между двумя сборами нет. Схема БД не меняется: <c>xmin</c>/
    /// <c>rowversion</c> и новая колонка не нужны, миграция для S13 не создаётся.
    /// </summary>
    internal static class GatheringLock
    {
        /// <summary>
        /// Найти город, в JSONB-массиве шахт которого есть шахта с указанным Id.
        /// Чтение без блокировки: результат используется только как подсказка, чтобы
        /// заблокировать нужную строку. После блокировки шахта ищется заново.
        /// </summary>
        /// <returns>Id города или null, если такой шахты нет ни в одном городе.</returns>
        public static async Task<int?> FindCityIdByMineAsync(AncientGameContext context, string mineId)
        {
            var connection = context.Database.GetDbConnection();
            // EF закрывает соединение после каждой неявной команды, поэтому перед прямой
            // ADO-командой его нужно открыть явно (контекст закроет его при освобождении).
            if (connection.State != ConnectionState.Open)
                await connection.OpenAsync();

            await using var command = connection.CreateCommand();
            command.CommandText = """
                SELECT "Id" FROM "Cities"
                WHERE "Mines" @> jsonb_build_array(jsonb_build_object('Id', @mine_id::text))
                ORDER BY "Id"
                LIMIT 1
                """;

            var parameter = command.CreateParameter();
            parameter.ParameterName = "mine_id";
            parameter.Value = mineId;
            command.Parameters.Add(parameter);

            var result = await command.ExecuteScalarAsync();
            return result is null or DBNull
                ? null
                : Convert.ToInt32(result, CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Заблокировать строку города до конца текущей транзакции. Пока блокировка удерживается,
        /// ни один другой процесс не прочитает этот город через <c>FOR UPDATE</c> и не запишет его.
        /// </summary>
        public static Task LockCityAsync(AncientGameContext context, int cityId) =>
            ExecuteRowLockAsync(
                context,
                """SELECT "Id" FROM "Cities" WHERE "Id" = @id FOR UPDATE""",
                cityId);

        internal static Task LockContinentAsync(AncientGameContext context, int continentId) =>
            ExecuteRowLockAsync(context,
                """SELECT "Id" FROM "Continents" WHERE "Id" = @id FOR UPDATE""", continentId);

        /// <summary>Заблокировать строку игрока до конца текущей транзакции.</summary>
        public static Task LockPlayerAsync(AncientGameContext context, string playerId) =>
            ExecuteRowLockAsync(
                context,
                """SELECT "Id" FROM "Players" WHERE "Id" = @id FOR UPDATE""",
                playerId);

        /// <summary>
        /// S16: заблокировать строку промокода до конца текущей транзакции.
        /// Блокировка сериализует проверку <c>MaxUses</c>, проверку списка
        /// <c>UsedByPlayerIds</c>, начисление награды и запись использования,
        /// поэтому одновременные активации не превышают лимит и не выдают награду дважды.
        /// </summary>
        public static Task LockPromoCodeAsync(AncientGameContext context, string promoId) =>
            ExecuteRowLockAsync(
                context,
                """SELECT "Id" FROM "PromoCodes" WHERE "Id" = @id FOR UPDATE""",
                promoId);

        private static async Task ExecuteRowLockAsync<TKey>(AncientGameContext context, string sql, TKey key)
        {
            var transaction = context.Database.CurrentTransaction
                ?? throw new InvalidOperationException(
                    "Блокировка строки возможна только внутри открытой транзакции: иначе PostgreSQL снимет её сразу после запроса.");

            var connection = context.Database.GetDbConnection();
            await using var command = connection.CreateCommand();
            // Команда должна участвовать в транзакции EF, иначе Npgsql выполнит её вне транзакции
            // и блокировка исчезнет вместе с неявной транзакцией команды.
            command.Transaction = transaction.GetDbTransaction();
            command.CommandText = sql;

            var parameter = command.CreateParameter();
            parameter.ParameterName = "id";
            parameter.Value = key;
            command.Parameters.Add(parameter);

            // Строка может отсутствовать (удалена другим процессом): тогда запрос вернёт 0 строк,
            // блокировать нечего, а повторное чтение ниже вернёт null и обработчик ответит 404.
            await command.ExecuteScalarAsync();
        }
    }
}
