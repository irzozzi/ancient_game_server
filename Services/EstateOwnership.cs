using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AncientServer.Data;
using AncientServer.Models;
using Microsoft.EntityFrameworkCore;

namespace AncientServer.Services
{
    /// <summary>
    /// E02-02: владение поместьями и комнатами при чтении.
    ///
    /// Правила (SERVER-TIME-AND-COMMANDS.md §12.1 п.4, §9):
    /// <list type="bullet">
    /// <item>владелец приходит только из JWT-claims и передаётся сюда строкой; значения из
    /// query/body этот код не принимает;</item>
    /// <item>любая выборка фильтруется по владельцу, поэтому чужой объект выглядит как
    /// отсутствующий (null / пустой набор), а вызывающий слой отвечает 404, не подтверждая
    /// существование чужих данных;</item>
    /// <item>пустой или отсутствующий владелец даёт пустой набор, а не все поместья.</item>
    /// </list>
    ///
    /// Команд старта/получения, создания поместья и изменения уровня здесь нет: это E02-03
    /// (provisioning) и E03/E04 (стройка). Класс только читает.
    /// </summary>
    internal static class EstateOwnership
    {
        /// <summary>
        /// Поместья указанного владельца. Пустой или отсутствующий
        /// <paramref name="playerId"/> даёт пустой набор, а не все поместья.
        /// </summary>
        public static IQueryable<Estate> OwnedBy(AncientGameContext context, string? playerId)
        {
            if (context is null) throw new ArgumentNullException(nameof(context));

            return string.IsNullOrWhiteSpace(playerId)
                ? context.Estates.Where(_ => false)
                : context.Estates.Where(estate => estate.OwnerId == playerId);
        }

        /// <summary>
        /// Поместье по ID только если оно принадлежит <paramref name="playerId"/>,
        /// вместе с комнатами и строительным слотом. Чужой и несуществующий ID
        /// неразличимы (оба — null).
        /// </summary>
        public static Task<Estate?> FindOwnedAsync(
            AncientGameContext context,
            string? playerId,
            string? estateId,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(estateId))
                return Task.FromResult<Estate?>(null);

            return OwnedBy(context, playerId)
                .Include(estate => estate.Rooms)
                .Include(estate => estate.BuildSlot)
                .SingleOrDefaultAsync(estate => estate.Id == estateId, cancellationToken);
        }

        /// <summary>Поместья владельца с комнатами и слотом; порядок — от старых к новым.</summary>
        public static Task<List<Estate>> ListOwnedAsync(
            AncientGameContext context,
            string? playerId,
            CancellationToken cancellationToken = default)
        {
            return OwnedBy(context, playerId)
                .Include(estate => estate.Rooms)
                .Include(estate => estate.BuildSlot)
                .OrderBy(estate => estate.CreatedAtUtc)
                .ThenBy(estate => estate.Id)
                .ToListAsync(cancellationToken);
        }

        /// <summary>
        /// Комнаты владельца. Принадлежность комнаты определяется через её поместье
        /// (у комнаты нет отдельного PlayerId): копия владельца в комнате не хранится,
        /// чтобы не появилось второго источника истины.
        /// </summary>
        public static IQueryable<Room> OwnedRooms(AncientGameContext context, string? playerId)
        {
            if (context is null) throw new ArgumentNullException(nameof(context));

            if (string.IsNullOrWhiteSpace(playerId))
                return context.Rooms.Where(_ => false);

            return from room in context.Rooms
                   join estate in context.Estates on room.EstateId equals estate.Id
                   where estate.OwnerId == playerId
                   select room;
        }

        /// <summary>
        /// Комната по ID только если её поместье принадлежит <paramref name="playerId"/>.
        /// Чужая и несуществующая комната неразличимы (оба — null).
        /// </summary>
        public static Task<Room?> FindOwnedRoomAsync(
            AncientGameContext context,
            string? playerId,
            string? roomId,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(roomId))
                return Task.FromResult<Room?>(null);

            return OwnedRooms(context, playerId)
                .SingleOrDefaultAsync(room => room.Id == roomId, cancellationToken);
        }

        /// <summary>
        /// Комнаты одного своего поместья; чужой или несуществующий
        /// <paramref name="estateId"/> даёт пустой набор.
        /// </summary>
        public static Task<List<Room>> ListOwnedRoomsAsync(
            AncientGameContext context,
            string? playerId,
            string? estateId,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(estateId))
                return Task.FromResult(new List<Room>());

            return OwnedRooms(context, playerId)
                .Where(room => room.EstateId == estateId)
                .OrderBy(room => room.SlotId)
                .ThenBy(room => room.Id)
                .ToListAsync(cancellationToken);
        }
    }
}
