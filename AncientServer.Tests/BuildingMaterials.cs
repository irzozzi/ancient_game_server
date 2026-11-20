using System.Collections.Generic;
using System.IO;

namespace AncientServer.Tests;

/// <summary>
/// Путь к оригиналу `бафы комнат.xlsx` для E02-01. Книга не копируется в репозиторий: берётся
/// из переменной <see cref="PathVariable"/> или из соседней папки материалов проекта
/// (как <see cref="HeroMaterials"/>).
/// </summary>
public static class BuildingMaterials
{
    public const string PathVariable = "ANCIENT_BUILDING_XLSX";
    public const string FileName = "бафы комнат.xlsx";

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
        ?? throw new System.InvalidOperationException(
            $"Оригинал «{FileName}» не найден. Задайте {PathVariable}=путь к файлу.");

    private static IEnumerable<string> Candidates()
    {
        DirectoryInfo? directory = new(System.AppContext.BaseDirectory);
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
/// Факт проверки на реальной книге: без доступного оригинала тест помечается Skipped,
/// а не проходит молча.
/// </summary>
public sealed class BuildingXlsxFactAttribute : FactAttribute
{
    public BuildingXlsxFactAttribute()
    {
        if (BuildingMaterials.TryResolvePath() is null)
        {
            Skip = $"Оригинал «{BuildingMaterials.FileName}» не найден: задайте " +
                   $"{BuildingMaterials.PathVariable}=путь к файлу.";
        }
    }
}
