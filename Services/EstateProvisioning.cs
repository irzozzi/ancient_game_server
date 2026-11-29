using System;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using AncientServer.Data;
using AncientServer.Models;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace AncientServer.Services
{
    /// <summary>
    /// E02-03: результат однократной выдачи стартового поместья. Тело ответа неизменяемо и
    /// хранится в квитанции; <see cref="Replayed"/> — волатильный флаг транспорта (§5).
    /// </summary>
    internal sealed record EstateProvisionView(
        string EstateId,
        string KapishcheRoomId,
        string KapishcheSlotId,
        int KapishcheLevel,
        string SquadId,
        int Platinum,
        int SpiritEnergy,
        int DonationCoins,
        DateTime IssuedAtUtc,
        string StartStatePolicy,
        int StartStateVersion);

    /// <summary>Код доменного результата и (для успеха) сохранённое тело ответа.</summary>
    internal sealed record EstateProvisioningReply(string Code, EstateProvisionView? View = null, bool Replayed = false)
    {
        public static EstateProvisioningReply Error(string code) => new(code);
    }

    /// <summary>
    /// E02-03: отдельная атомарная команда `estate.provision`.
    ///
    /// Один результат: готовое Капище 1, стартовые 1000 платины / 1000 энергии духа /
    /// 100 златников ровно один раз, один доступный отряд и единственный строительный слот.
    /// Состав набора — <see cref="EstateStartState.NewPlayer"/>, решение владельца
    /// E-OWNER-DECISIONS-20261106 («Поместье и комнаты B1–B5»), а не ячейка книги.
    ///
    /// CODEX E review: выдача разрешена после заселения; заработанные балансы сохраняются.
    /// Автоматический вызов подключён к новому заселению; массовой выдачи старым аккаунтам нет.
    /// Восстановление после сбоя доступно отдельным повторяемым запросом. Повтор с другим `commandId` после
    /// выдачи блокируется уникальным поместьем, с тем же `commandId` — replay квитанции.
    ///
    /// Атомарность (SERVER-TIME-AND-COMMANDS.md §7): короткая транзакция, блокировка
    /// строки игрока (канонический порядок Players → Estates, §10.1), повторное чтение
    /// квитанции под блокировкой, один `SaveChanges` для поместья, комнаты, слота, отряда,
    /// баланса и квитанции. Отказ не создаёт квитанцию и ничего не меняет.
    /// </summary>
    internal static class EstateProvisioning
    {
        /// <summary>Литерал области команды (§3.2); клиент его не передаёт.</summary>
        public const string CommandScope = "estate.provision";

        /// <summary>Тип главной комнаты поместья (BUILDING-DATA-SPEC.md §2, slug каталога).</summary>
        public const string KapishcheKind = "kapishche";

        /// <summary>Стабильный слот главной комнаты (пример формы — §13).</summary>
        public const string KapishcheSlotId = "capital-1";

        /// <summary>Источник состава стартового набора: решение владельца, не XLSX.</summary>
        public const string StartStatePolicy = "STAGE5-E-RUNTIME-20261120#settlement-grant";

        /// <summary>Версия состава набора; меняется только вместе с решением владельца.</summary>
        public const int StartStateVersion = 2;

        private const int CommandIdMaxLength = 64;
        private const string FingerprintPayload = "estate.provision|payload-v1";

        /// <summary>
        /// Отпечаток типизированного входа (§3.3). У команды нет полей, кроме `commandId`,
        /// который в отпечаток не входит; версия строки фиксирует схему payload.
        /// </summary>
        public static string Fingerprint { get; } = Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes(FingerprintPayload))).ToLowerInvariant();

        private static readonly JsonSerializerOptions ResponseJsonOptions = new(JsonSerializerDefaults.Web);

        public static async Task<EstateProvisioningReply> ProvisionAsync(
            AncientGameContext db,
            string owner,
            string? commandId,
            TimeProvider clock,
            CancellationToken ct = default)
        {
            if (db is null) throw new ArgumentNullException(nameof(db));
            if (clock is null) throw new ArgumentNullException(nameof(clock));

            if (string.IsNullOrWhiteSpace(owner))
                return EstateProvisioningReply.Error("INVALID_REQUEST");
            if (!Valid(commandId))
                return EstateProvisioningReply.Error("INVALID_REQUEST");

            var fingerprint = Fingerprint;

            // Подсказка до транзакции: повтор того же commandId не требует блокировок.
            var prior = await FindReceiptAsync(db, owner, commandId!, ct);
            if (prior is not null)
                return FromReceipt(prior, fingerprint);

            await using var tx = db.Database.CurrentTransaction is null
                ? await db.Database.BeginTransactionAsync(ct) : null;

            // Канонический порядок §10.1: сначала игрок. Блокировка сериализует выдачу
            // одному владельцу между процессами, поэтому два разных commandId не создадут
            // два поместья и не начислят баланс дважды.
            await GatheringLock.LockPlayerAsync(db, owner);

            // Окно гонки: второй процесс мог пройти проверку выше до нашей блокировки.
            prior = await FindReceiptAsync(db, owner, commandId!, ct);
            if (prior is not null)
                return FromReceipt(prior, fingerprint);

            var player = await db.Players.SingleOrDefaultAsync(p => p.Id == owner, ct);
            if (player is null)
                return EstateProvisioningReply.Error("NOT_FOUND");

            // Уникальность OwnerId — вторая линия защиты; под блокировкой игрока она
            // превращает повторную выдачу в доменный отказ, а не в 500.
            if (await db.Estates.AnyAsync(estate => estate.OwnerId == owner, ct))
                return EstateProvisioningReply.Error("ALREADY_CLAIMED");

            if (player.CityId <= 0)
                return EstateProvisioningReply.Error("SETTLEMENT_REQUIRED");

            var now = clock.GetUtcNow().UtcDateTime;
            var start = EstateStartState.NewPlayer;
            if (player.Platinum > int.MaxValue - start.Platinum || player.SpiritEnergy > int.MaxValue - start.SpiritEnergy || player.DonationCoins > int.MaxValue - start.DonationCoins)
                return EstateProvisioningReply.Error("BALANCE_LIMIT");

            var estate = new Estate
            {
                OwnerId = owner,
                CreatedAtUtc = now
            };

            var kapishche = new Room
            {
                EstateId = estate.Id,
                SlotId = KapishcheSlotId,
                Kind = KapishcheKind,
                Level = start.KapishcheLevel,
                CreatedAtUtc = now
            };
            estate.Rooms.Add(kapishche);

            estate.BuildSlot = new EstateBuildSlot
            {
                EstateId = estate.Id,
                CreatedAtUtc = now
            };

            var existingSquad = await db.Squads.OrderBy(x => x.Id).FirstOrDefaultAsync(x => x.PlayerId == owner, ct);
            var squad = existingSquad ?? new Squad { PlayerId = owner };

            // Повторная выдача запрещена поместьем и квитанцией.
            // CODEX E review: preserve earned balances; never reset an existing wallet.
            player.Platinum = checked(player.Platinum + start.Platinum);
            player.SpiritEnergy = checked(player.SpiritEnergy + start.SpiritEnergy);
            player.DonationCoins = checked(player.DonationCoins + start.DonationCoins);

            var view = new EstateProvisionView(
                estate.Id,
                kapishche.Id,
                KapishcheSlotId,
                start.KapishcheLevel,
                squad.Id,
                player.Platinum,
                player.SpiritEnergy,
                player.DonationCoins,
                now,
                StartStatePolicy,
                StartStateVersion);

            var receipt = new CommandReceipt
            {
                OwnerId = owner,
                Scope = CommandScope,
                CommandId = commandId!,
                Fingerprint = fingerprint,
                OperationId = estate.Id,
                ResponseStatus = 200,
                ResponseJson = JsonSerializer.Serialize(view, ResponseJsonOptions),
                CreatedAtUtc = now
            };

            db.Estates.Add(estate);
            if (existingSquad is null) db.Squads.Add(squad);
            db.CommandReceipts.Add(receipt);

            try
            {
                // Один SaveChanges: поместье, комната, слот, отряд, баланс и квитанция
                // фиксируются вместе (§7). Любая ошибка откатывает всё.
                await db.SaveChangesAsync(ct);
                if (tx is not null) await tx.CommitAsync(ct);
            }
            catch (DbUpdateException error) when (tx is not null)
            {
                await tx.RollbackAsync(CancellationToken.None);
                db.ChangeTracker.Clear();

                return UniqueViolationConstraint(error) switch
                {
                    "UX_Estates_OwnerId" => EstateProvisioningReply.Error("ALREADY_CLAIMED"),
                    "UX_CommandReceipts_Owner_Scope_Command" => EstateProvisioningReply.Error("COMMAND_REUSED"),
                    _ => EstateProvisioningReply.Error("INTERNAL")
                };
            }

            return new EstateProvisioningReply("OK", view);
        }

        private static Task<CommandReceipt?> FindReceiptAsync(
            AncientGameContext db,
            string owner,
            string commandId,
            CancellationToken ct) =>
            db.CommandReceipts
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    receipt => receipt.OwnerId == owner
                        && receipt.Scope == CommandScope
                        && receipt.CommandId == commandId,
                    ct);

        private static EstateProvisioningReply FromReceipt(CommandReceipt receipt, string fingerprint)
        {
            if (!string.Equals(receipt.Fingerprint, fingerprint, StringComparison.Ordinal))
                return EstateProvisioningReply.Error("COMMAND_REUSED");

            try
            {
                var view = JsonSerializer.Deserialize<EstateProvisionView>(
                    receipt.ResponseJson, ResponseJsonOptions);
                return view is null
                    ? EstateProvisioningReply.Error("INTERNAL")
                    : new EstateProvisioningReply("OK", view, Replayed: true);
            }
            catch (JsonException)
            {
                return EstateProvisioningReply.Error("INTERNAL");
            }
        }

        private static bool Valid(string? commandId) =>
            !string.IsNullOrWhiteSpace(commandId) && commandId!.Length <= CommandIdMaxLength;

        private static string? UniqueViolationConstraint(Exception error)
        {
            for (Exception? current = error; current is not null; current = current.InnerException)
            {
                if (current is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } postgres)
                    return postgres.ConstraintName;
            }

            return null;
        }
    }
}
