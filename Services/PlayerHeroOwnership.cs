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
    /// H02: коды ошибок создания экземпляра героя. Стабильны для тестов и отчётов
    /// (тот же приём, что у <see cref="CityContentErrorCodes"/>).
    /// </summary>
    internal static class PlayerHeroErrorCodes
    {
        /// <summary>Владелец не задан: экземпляр без владельца не создаётся (HERO-OWNERSHIP §5 O-1, O-2).</summary>
        public const string OwnerRequired = "OWNER_REQUIRED";

        /// <summary>ID шаблона не в форме `heroes.hero.&lt;slug&gt;` (CONTENT-SCHEMA.md §4.1).</summary>
        public const string TemplateIdInvalid = "TEMPLATE_ID_INVALID";

        /// <summary>Версия набора контента меньше 1 (CONTENT-SCHEMA.md §5.2).</summary>
        public const string TemplateVersionInvalid = "TEMPLATE_VERSION_INVALID";

        /// <summary>Число звёзд вне 1…12 (E7: значение не «исправляется», а отклоняется).</summary>
        public const string StarsInvalid = "STARS_INVALID";
    }

    /// <summary>
    /// H02: результат создания экземпляра. При непустом <see cref="Errors"/> в контекст ничего
    /// не добавлено; значения не подменяются значениями по умолчанию (HERO-OWNERSHIP §10 E7).
    /// </summary>
    internal sealed class PlayerHeroCreationResult
    {
        private PlayerHeroCreationResult(PlayerHero? hero, IReadOnlyList<string> errors)
        {
            Hero = hero;
            Errors = errors;
        }

        /// <summary>Созданный (но ещё не сохранённый) экземпляр; null при ошибках.</summary>
        public PlayerHero? Hero { get; }

        /// <summary>Коды ошибок из <see cref="PlayerHeroErrorCodes"/>; пусто — создание допустимо.</summary>
        public IReadOnlyList<string> Errors { get; }

        public bool Succeeded => Errors.Count == 0;

        public static PlayerHeroCreationResult Failed(IReadOnlyList<string> errors) =>
            new(null, errors);

        public static PlayerHeroCreationResult Created(PlayerHero hero) =>
            new(hero, Array.Empty<string>());
    }

    /// <summary>
    /// H02: владение и доступ к экземплярам героев игрока (ai-memory/HERO-OWNERSHIP.md §4, §5, §9).
    ///
    /// Правила, которые реализует этот класс:
    /// <list type="bullet">
    /// <item>O-1: у экземпляра ровно один владелец — <c>Player.Id</c>;</item>
    /// <item>O-2: владелец приходит только из JWT-claims (в H03 — <c>User.FindFirst("playerId")</c>);
    /// значения из query/body этим кодом не принимаются вообще, поэтому подмена невозможна;</item>
    /// <item>O-3: любая выборка фильтруется по владельцу, и чужой экземпляр выглядит как
    /// отсутствующий (H03 отвечает 404, а не 403 с чужим ID) — поэтому методы возвращают null,
    /// а не исключение «доступ запрещён»;</item>
    /// <item>R-3: сервер сам создаёт экземпляр и сам назначает ID и владельца.</item>
    /// </list>
    ///
    /// Чего здесь нет и почему: прокачки (уровень, звёзды, навыки — H04), отрядов (H05 заблокирована
    /// вопросами Q3–Q5), выдачи/призыва героев (Q9), чтения шаблона из пакета контента (набор
    /// `heroes` к БД ещё не применяется; шаблон адресуется стабильным ID).
    /// </summary>
    internal static class PlayerHeroOwnership
    {
        /// <summary>Новый ID экземпляра: 32 hex (конвенция <c>Player.Id</c>).</summary>
        public static string NewId() => Guid.NewGuid().ToString("N");

        /// <summary>
        /// Экземпляры указанного игрока. Пустой или отсутствующий <paramref name="playerId"/>
        /// даёт пустой набор, а не всех героев: ошибка в токене не должна открывать чужие данные.
        /// </summary>
        public static IQueryable<PlayerHero> OwnedBy(AncientGameContext context, string? playerId)
        {
            if (context is null) throw new ArgumentNullException(nameof(context));

            return string.IsNullOrWhiteSpace(playerId)
                ? context.PlayerHeroes.Where(_ => false)
                : context.PlayerHeroes.Where(hero => hero.PlayerId == playerId);
        }

        /// <summary>
        /// Экземпляр по его ID, только если он принадлежит <paramref name="playerId"/>.
        /// Чужой и несуществующий ID неразличимы (оба — null): H03 отвечает на оба 404 (O-3, E6).
        /// </summary>
        public static Task<PlayerHero?> FindOwnedAsync(
            AncientGameContext context,
            string? playerId,
            string? heroId,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(heroId))
                return Task.FromResult<PlayerHero?>(null);

            return OwnedBy(context, playerId)
                .SingleOrDefaultAsync(hero => hero.Id == heroId, cancellationToken);
        }

        /// <summary>Коллекция игрока для списка (H03): новые экземпляры первыми, без чужих.</summary>
        public static async Task<List<PlayerHero>> ListOwnedAsync(
            AncientGameContext context,
            string? playerId,
            CancellationToken cancellationToken = default)
        {
            return await OwnedBy(context, playerId)
                .OrderByDescending(hero => hero.CreatedAtUtc)
                .ThenBy(hero => hero.Id)
                .ToListAsync(cancellationToken);
        }

        /// <summary>
        /// Создать экземпляр героя для игрока: ID и владелец назначаются сервером (R-3),
        /// уровень — 1 (D-2), звёзды и версия шаблона обязательны и проверяются (E7).
        /// Метод ничего не сохраняет: <c>SaveChangesAsync</c> вызывает вызывающий код,
        /// чтобы экземпляр попал в общую транзакцию выдачи.
        /// </summary>
        /// <param name="stars">
        /// Стартовые звёзды по редкости шаблона: `Рост персонажа и звезд` G3:H6 —
        /// зелёный 1, синий 2, фиолетовый 3, золотой 4 (HERO-OWNERSHIP §6.2, E1–E2).
        /// </param>
        /// <param name="nowUtc">Момент выдачи; для колонки `timestamp with time zone` нужен UTC.</param>
        public static PlayerHeroCreationResult Create(
            AncientGameContext context,
            string? playerId,
            string? templateId,
            int templateVersion,
            int stars,
            DateTime nowUtc)
        {
            if (context is null) throw new ArgumentNullException(nameof(context));

            var errors = new List<string>(4);

            if (string.IsNullOrWhiteSpace(playerId)) errors.Add(PlayerHeroErrorCodes.OwnerRequired);
            if (!PlayerHero.IsValidTemplateId(templateId)) errors.Add(PlayerHeroErrorCodes.TemplateIdInvalid);
            if (templateVersion < PlayerHero.MinTemplateVersion)
                errors.Add(PlayerHeroErrorCodes.TemplateVersionInvalid);
            if (stars < PlayerHero.MinStars || stars > PlayerHero.MaxStars)
                errors.Add(PlayerHeroErrorCodes.StarsInvalid);

            if (errors.Count > 0) return PlayerHeroCreationResult.Failed(errors);

            var hero = new PlayerHero
            {
                Id = NewId(),
                PlayerId = playerId!,
                TemplateId = templateId!,
                TemplateVersion = templateVersion,
                Level = PlayerHero.MinLevel,
                Stars = stars,
                CreatedAtUtc = nowUtc
            };

            context.PlayerHeroes.Add(hero);
            return PlayerHeroCreationResult.Created(hero);
        }
    }
}
