using System;

namespace AncientServer.Models
{
    /// <summary>
    /// E02-03: квитанция успешно применённой команды (SERVER-TIME-AND-COMMANDS.md §3–§4, §7).
    ///
    /// Ключ идемпотентности — <see cref="OwnerId"/> + <see cref="Scope"/> + <see cref="CommandId"/>:
    /// повтор с тем же отпечатком возвращает сохранённый бизнес-ответ, другой отпечаток даёт
    /// <c>COMMAND_REUSED</c>. Отказ квитанцию не создаёт, поэтому тот же ID можно повторить
    /// после устранения причины отказа.
    ///
    /// Строка неизменяема: квитанция и эффект пишутся одной транзакцией и одним
    /// <c>SaveChanges</c>; квитанции без эффекта и эффекта без квитанции не бывает.
    /// Сырой payload не хранится — только отпечаток и тело успешного ответа.
    /// </summary>
    public class CommandReceipt
    {
        /// <summary>ID квитанции: GUID в формате `N` (конвенция <see cref="Player.Id"/>).</summary>
        public string Id { get; set; } = Guid.NewGuid().ToString("N");

        /// <summary>Владелец команды: <see cref="Player.Id"/>, только из JWT, FK с каскадом.</summary>
        public string OwnerId { get; set; } = string.Empty;

        /// <summary>Литерал области команды (§3.2); клиент его не передаёт.</summary>
        public string Scope { get; set; } = string.Empty;

        /// <summary>`commandId` клиента как есть; регистр значим, длина ≤ 64.</summary>
        public string CommandId { get; set; } = string.Empty;

        /// <summary>Hex SHA-256 типизированного снимка входа (§3.3), 64 символа.</summary>
        public string Fingerprint { get; set; } = string.Empty;

        /// <summary>Изменённый объект для диагностики; у провижининга — ID поместья.</summary>
        public string? OperationId { get; set; }

        /// <summary>HTTP-статус первого успешного ответа (сейчас 200).</summary>
        public int ResponseStatus { get; set; }

        /// <summary>Тело успешного ответа для replay; волатильные поля сюда не входят (§5).</summary>
        public string ResponseJson { get; set; } = string.Empty;

        /// <summary>Серверный момент применения (UTC).</summary>
        public DateTime CreatedAtUtc { get; set; }
    }
}
