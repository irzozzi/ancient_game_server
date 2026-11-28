using System;
using System.Threading;
using System.Threading.Tasks;
using AncientServer.Data;
using AncientServer.Models;
using Microsoft.EntityFrameworkCore;

namespace AncientServer.Services
{
    /// <summary>
    /// H04: одна операция развития героя — повышение уровня на один за осколки и значки.
    ///
    /// Что делает служба:
    /// <list type="number">
    /// <item>проверяет владельца: герой ищется только через <see cref="PlayerHeroOwnership"/>,
    /// поэтому чужой экземпляр неотличим от несуществующего (HERO-OWNERSHIP §5 O-3, §10 E6);</item>
    /// <item>сверяет ожидаемый уровень с текущим: повтор того же запроса после успеха получает
    /// <see cref="HeroLevelUpStatus.LevelMismatch"/> и второй раз ничего не списывает;</item>
    /// <item>берёт цену из <see cref="HeroLevelUpCost"/>; цены 2–220 взяты из книги, 221–250 — из временной формулы владельца;
    /// неизвестная версия шаблона отклоняется, а не оценивается догадкой;</item>
    /// <item>списывает осколки нужного тира и значки, повышает уровень на 1 и сохраняет всё
    /// одним <c>SaveChanges</c> в одной транзакции.</item>
    /// </list>
    ///
    /// Атомарность и конкурентные запросы: транзакция открывается до блокировки, затем
    /// блокируется строка игрока (<see cref="GatheringLock.LockPlayerAsync"/> — единственная
    /// реализация <c>SELECT ... FOR UPDATE</c> в проекте). Все изменения героя и его кошелька
    /// сериализуются по владельцу: второй параллельный запрос ждёт коммита первого, читает уже
    /// новый уровень и получает <see cref="HeroLevelUpStatus.LevelMismatch"/>. Порядок
    /// «сначала игрок» не нарушает порядок S13/S14 («сначала город, затем игрок»): город здесь
    /// не блокируется. Частичного списания нет: при любой ошибке транзакция не коммитится.
    ///
    /// Опыт игрока и героя не смешивается: уровень героя оплачивается ресурсами, поля
    /// <see cref="Player.Level"/> и <see cref="Player.Experience"/> служба не читает и не
    /// изменяет (HERO-OWNERSHIP §6.1, ловушка 10). Опыта героя в книгах нет.
    /// </summary>
    internal static class HeroLevelUp
    {
        /// <summary>
        /// Выполнить шаг повышения уровня. Ничего не сохраняет при отказе; при успехе
        /// транзакция уже закоммичена, а <see cref="HeroLevelUpResult.Hero"/> — сохранённая строка.
        /// </summary>
        /// <param name="expectedLevel">Уровень, который клиент видел перед запросом (защита от повтора).</param>
        public static async Task<HeroLevelUpResult> ExecuteAsync(
            AncientGameContext context,
            string? playerId,
            string? heroId,
            int? expectedLevel,
            CancellationToken cancellationToken = default)
        {
            if (context is null) throw new ArgumentNullException(nameof(context));

            // Владелец приходит только из JWT (O-2); без него операция невозможна.
            if (string.IsNullOrWhiteSpace(playerId))
                return HeroLevelUpResult.PlayerMissing();

            // Без ожидаемого уровня повтор запроса неотличим от нового — отказываем до БД.
            if (expectedLevel is null || expectedLevel < PlayerHero.MinLevel)
                return HeroLevelUpResult.InvalidExpectedLevel();

            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

            // Единственная блокировка — строка владельца. Она сериализует и кошелёк, и героев
            // этого игрока, и действует для всех экземпляров сервера.
            await GatheringLock.LockPlayerAsync(context, playerId);

            var player = await context.Players
                .SingleOrDefaultAsync(p => p.Id == playerId, cancellationToken);
            if (player is null)
                return HeroLevelUpResult.PlayerMissing();

            // Под блокировкой читаем заново: проверка идёт по актуальному уровню.
            var hero = await PlayerHeroOwnership.FindOwnedAsync(context, playerId, heroId, cancellationToken);
            if (hero is null)
                return HeroLevelUpResult.HeroNotFound();

            if (await context.Set<Battle>().AnyAsync(b => b.PlayerId == playerId && b.Active, cancellationToken))
                return HeroLevelUpResult.BattleActive(); // C05: no progression during the frozen combat snapshot.

            if (await MarchJourney.BusyAsync(context, playerId, cancellationToken)) return HeroLevelUpResult.BattleActive();
            if (await context.Set<BattleReservation>().AnyAsync(x => x.OwnerId == playerId, cancellationToken)) return HeroLevelUpResult.BattleActive();
            if (hero.Level != expectedLevel.Value)
                return HeroLevelUpResult.Mismatch(hero.Level);

            if (hero.Level >= PlayerHero.MaxLevel) return HeroLevelUpResult.MaxLevelReached();
            int targetLevel = hero.Level + 1;
            var capital = await (from room in context.Rooms.AsNoTracking()
                join estate in context.Estates.AsNoTracking() on room.EstateId equals estate.Id
                where estate.OwnerId == playerId && room.Kind == "kapishche"
                select room.Level).FirstOrDefaultAsync(cancellationToken);
            if (capital > 0 && targetLevel > EstateExtraContent.Level(capital).HeroLevelLimit)
                return HeroLevelUpResult.EstateLevelRequired(EstateExtraContent.Level(capital).HeroLevelLimit);
            if (!HeroLevelUpCost.TryGetForHero(targetLevel, hero.TemplateId, hero.TemplateVersion, out HeroLevelCost cost))
                return HeroLevelUpResult.CostUnresolved();

            // Кошелёк читается под той же блокировкой игрока. Отсутствие строки — это нули,
            // а не повод создать её при списании: выдачей ресурсов H04 не занимается.
            var resources = await context.PlayerHeroLevelResources
                .SingleOrDefaultAsync(r => r.PlayerId == playerId, cancellationToken);

            var fragments = cost.Fragments > 0
                ? await context.PlayerHeroFragments.SingleOrDefaultAsync(f => f.HeroId == hero.Id, cancellationToken)
                : null;
            int availableFragments = fragments?.Amount ?? 0;
            var template = HeroContent.Find(hero.TemplateId, hero.TemplateVersion);
            string shardKind = template?.Kind switch { "миф" => "myth", "бог" => "divine", _ => "ordinary" };
            var special = shardKind == "ordinary" ? null : await context.Set<EstateInventory>().SingleOrDefaultAsync(
                x => x.OwnerId == playerId && x.Item == $"shards:{shardKind}:{cost.ShardTier}", cancellationToken);
            int availableShards = shardKind == "ordinary" ? (resources is null ? 0 : ShardsOf(resources, cost.ShardTier)) : special?.Amount ?? 0;
            int availableBadges = resources?.Badges ?? 0;
            if (resources is null || availableShards < cost.Shards || availableBadges < cost.Badges || availableFragments < cost.Fragments)
                return HeroLevelUpResult.Insufficient(cost, availableShards, availableBadges, availableFragments, shardKind);

            // Все проверки пройдены: списание и награда (уровень +1) идут одной записью.
            if (shardKind == "ordinary") SetShards(resources, cost.ShardTier, availableShards - cost.Shards);
            else special!.Amount = availableShards - cost.Shards;
            resources.Badges -= cost.Badges;
            if (cost.Fragments > 0) fragments!.Amount -= cost.Fragments;
            hero.Level = targetLevel;

            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            return HeroLevelUpResult.Succeeded(hero, cost, shardKind);
        }

        /// <summary>Баланс осколков указанного тира. Тир вне 1…6 — ошибка кода, а не «0».</summary>
        private static int ShardsOf(PlayerHeroLevelResources resources, int tier) => tier switch
        {
            1 => resources.ShardsTier1,
            2 => resources.ShardsTier2,
            3 => resources.ShardsTier3,
            4 => resources.ShardsTier4,
            5 => resources.ShardsTier5,
            6 => resources.ShardsTier6,
            _ => throw new ArgumentOutOfRangeException(nameof(tier), tier, "Тир осколков должен быть 1…6.")
        };

        /// <summary>Записать баланс осколков указанного тира.</summary>
        private static void SetShards(PlayerHeroLevelResources resources, int tier, int value)
        {
            switch (tier)
            {
                case 1: resources.ShardsTier1 = value; break;
                case 2: resources.ShardsTier2 = value; break;
                case 3: resources.ShardsTier3 = value; break;
                case 4: resources.ShardsTier4 = value; break;
                case 5: resources.ShardsTier5 = value; break;
                case 6: resources.ShardsTier6 = value; break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(tier), tier, "Тир осколков должен быть 1…6.");
            }
        }
    }
}
