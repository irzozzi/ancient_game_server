using System.Collections.Generic;
using System.IO;

namespace AncientServer.Tests;

/// <summary>
/// Путь к оригиналу `стройка_ресурсы_производство_05_июля_26.xlsx` для H04. Файл не
/// копируется в репозиторий: берётся из переменной <see cref="PathVariable"/> или из
/// соседней папки материалов проекта (как <see cref="CityMaterials"/> и <see cref="MobMaterials"/>).
/// </summary>
public static class HeroMaterials
{
    public const string PathVariable = "ANCIENT_HERO_XLSX";
    public const string FileName = "стройка_ресурсы_производство_05_июля_26.xlsx";

    public static string? TryResolvePath()
    {
        string? fromEnvironment = System.Environment.GetEnvironmentVariable(PathVariable);
        if (!string.IsNullOrWhiteSpace(fromEnvironment))
            return File.Exists(fromEnvironment) ? fromEnvironment : null;

        foreach (string candidate in Candidates())
        {
            if (File.Exists(candidate))
                return candidate;
        }

        return null;
    }

    public static string RequirePath() => TryResolvePath()
        ?? throw new InvalidOperationException(
            $"Оригинал «{FileName}» не найден. Задайте {PathVariable}=путь к файлу.");

    private static IEnumerable<string> Candidates()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        for (int level = 0; level < 6 && directory is not null; level++)
        {
            string sibling = Path.Combine(directory.FullName, "..", "ancient_game", "materials", FileName);
            if (File.Exists(sibling))
                yield return sibling;

            string inside = Path.Combine(directory.FullName, "materials", FileName);
            if (File.Exists(inside))
                yield return inside;

            directory = directory.Parent;
        }
    }
}

/// <summary>
/// Факт проверки на реальной книге H04: без доступного оригинала тест помечается Skipped,
/// а не проходит молча.
/// </summary>
public sealed class HeroXlsxFactAttribute : FactAttribute
{
    public HeroXlsxFactAttribute()
    {
        if (HeroMaterials.TryResolvePath() is null)
        {
            Skip = $"Оригинал «{HeroMaterials.FileName}» не найден: задайте " +
                   $"{HeroMaterials.PathVariable}=путь к файлу.";
        }
    }
}
