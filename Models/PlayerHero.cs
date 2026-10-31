using System;
using System.Text.RegularExpressions;
using AncientServer.Services;

namespace AncientServer.Models
{
    /// <summary>
    /// H02: экземпляр героя, принадлежащий игроку.
    ///
    /// Правила — ai-memory/HERO-OWNERSHIP.md (задача H01): шаблон героя (контент
    /// <c>heroes.hero.&lt;slug&gt;</c>) и экземпляр игрока — разные сущности (§2, R-1).
    /// Экземпляр отвечает на вопросы «чей он» и «насколько развит», а не «что это за герой»:
    /// имя, класс, редкость, вид и сезон остаются в шаблоне и здесь не копируются (§4, I-3).
    /// Характеристики не хранятся — они считаются <see cref="HeroStatsCalculator"/>
    /// из класса, редкости, уровня и звёзд (§2, R-2; D07).
    ///
    /// Связь с версией шаблона: <see cref="TemplateId"/> — стабильный ID контента
    /// (ai-memory/CONTENT-SCHEMA.md §4), <see cref="TemplateVersion"/> — версия набора
    /// <c>heroes</c>, из которого взят шаблон (§5.2: целое ≥ 1). Обновление набора
    /// не переписывает выданные экземпляры автоматически (§4, I-2).
    ///
    /// Границы полей из книг проекта, а не из похожей игры:
    /// <list type="bullet">
    /// <item><see cref="Level"/> 1…250 — уровни блоков класса в
    /// `характеристики new  — 01.07.26.xlsx` (HERO-STATS-SPEC §6.3, HERO-OWNERSHIP §6.1);</item>
    /// <item><see cref="Stars"/> 1…12 — шкала `Инструкция` A1:B13 и `V3:W15` той же книги
    /// (HERO-OWNERSHIP §6.2). Стартовое значение зависит от редкости шаблона
    /// (`стройка_ресурсы_производство_05_июля_26.xlsx` → `Рост персонажа и звезд` G3:H6) и
    /// задаётся при создании экземпляра, а не здесь.</item>
    /// </list>
    ///
    /// Владение (HERO-OWNERSHIP §5): ровно один владелец <see cref="PlayerId"/> на экземпляр (O-1);
    /// владелец берётся только из JWT-claims (O-2); выборки фильтруются по владельцу (O-3, см.
    /// PlayerHeroOwnership); обмен и передача не реализуются (O-4); при удалении игрока
    /// экземпляры удаляются каскадом (O-6).
    ///
    /// Решение владельца от 2026-10-31: один экземпляр каждого TemplateId на игрока.
    /// Уникальность (PlayerId, TemplateId) обеспечена БД независимо от TemplateVersion.
    /// Повторная выдача должна давать фрагменты; количество задаёт будущая служба призыва.
    /// </summary>
    public class PlayerHero
    {
        /// <summary>Длина <see cref="TemplateId"/> по ai-memory/CONTENT-SCHEMA.md §4.1 (≤ 80).</summary>
        public const int TemplateIdMaxLength = 80;

        /// <summary>Минимальная версия набора контента (CONTENT-SCHEMA.md §5.2: целое ≥ 1).</summary>
        public const int MinTemplateVersion = 1;

        /// <summary>Минимальный уровень экземпляра (D-2: создаётся с уровнем 1).</summary>
        public const int MinLevel = HeroStatsCalculator.MinLevel;

        /// <summary>Максимальный уровень экземпляра — предел статов книги (250), см. §6.1 и Q2.</summary>
        public const int MaxLevel = HeroStatsCalculator.MaxLevel;

        /// <summary>Минимальное число звёзд (шкала 1…12).</summary>
        public const int MinStars = HeroStatsCalculator.MinStars;

        /// <summary>Максимальное число звёзд (шкала 1…12).</summary>
        public const int MaxStars = HeroStatsCalculator.MaxStars;

        /// <summary>
        /// Формат стабильного ID контента для шаблона героя: префикс набора и типа
        /// `heroes.hero.` и slug только из латиницы в нижнем регистре, цифр и дефисов
        /// (CONTENT-SCHEMA.md §4.1). Пример формы (не данные каталога) — `heroes.hero.medvedko`.
        /// </summary>
        private static readonly Regex TemplateIdPattern = new(
            @"^heroes\.hero\.[a-z0-9]+(-[a-z0-9]+)*$",
            RegexOptions.CultureInvariant | RegexOptions.Compiled);

        /// <summary>
        /// ID экземпляра: GUID в формате `N` (32 hex), генерирует сервер
        /// (конвенция проекта: <see cref="Player.Id"/>, <see cref="PromoCode.Id"/>).
        /// Не выводится ни из строки XLSX, ни из шаблона (§4, I-1).
        /// </summary>
        public string Id { get; set; } = Guid.NewGuid().ToString("N");

        /// <summary>Владелец: <see cref="Player.Id"/>; внешний ключ с каскадным удалением (O-1, O-6).</summary>
        public string PlayerId { get; set; } = string.Empty;

        /// <summary>Стабильный ID шаблона `heroes.hero.&lt;slug&gt;` (CONTENT-SCHEMA.md §4, §4.2).</summary>
        public string TemplateId { get; set; } = string.Empty;

        /// <summary>
        /// Версия набора `heroes`, из которого взят шаблон на момент выдачи (CONTENT-SCHEMA.md §5.2).
        /// Значение по умолчанию намеренно не задано: забытая версия должна упасть, а не стать «1».
        /// </summary>
        public int TemplateVersion { get; set; }

        /// <summary>Уровень экземпляра 1…250; создаётся с 1 (D-2). Развитие — задача H04.</summary>
        public int Level { get; set; } = MinLevel;

        /// <summary>
        /// Число звёзд 1…12. Стартовое значение по редкости шаблона задаёт создание экземпляра;
        /// значение по умолчанию не задано, чтобы пропуск стартовых звёзд не стал «нулём».
        /// </summary>
        public int Stars { get; set; }

        /// <summary>Момент выдачи экземпляра (UTC): для разбора и порядка отображения.</summary>
        public DateTime CreatedAtUtc { get; set; }

        /// <summary>
        /// true — строка вида `heroes.hero.&lt;slug&gt;` длиной ≤ 80 (CONTENT-SCHEMA.md §4.1).
        /// Строка не обрезается и не исправляется: неверный ID — ошибка вызывающего кода.
        /// </summary>
        public static bool IsValidTemplateId(string? templateId)
        {
            if (string.IsNullOrEmpty(templateId)) return false;
            if (templateId.Length > TemplateIdMaxLength) return false;
            return TemplateIdPattern.IsMatch(templateId);
        }
    }
}
