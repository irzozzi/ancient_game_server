using System.Collections.Generic;
using System.IO;

namespace AncientServer.Tests;

/// <summary>
/// Путь к оригиналу «Города.xlsx» для D04. Файл не копируется в репозиторий: берётся из
/// переменной <see cref="PathVariable"/> или из соседней папки материалов проекта.
/// </summary>
public static class CityMaterials
{
    public const string PathVariable = "ANCIENT_CITY_XLSX";
    public const string FileName = "Города.xlsx";

    public static string? TryResolvePath()
    {
        string? fromEnvironment = Environment.GetEnvironmentVariable(PathVariable);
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
        // Поднимаемся от bin/Debug/net8.0 к корню репозитория и проверяем типовые места материалов.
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
/// Факт проверки на реальной книге: без доступного оригинала тест честно помечается
/// Skipped с инструкцией, а не проходит молча.
/// </summary>
public sealed class CityXlsxFactAttribute : FactAttribute
{
    public CityXlsxFactAttribute()
    {
        if (CityMaterials.TryResolvePath() is null)
        {
            Skip = $"Оригинал «{CityMaterials.FileName}» не найден: задайте " +
                   $"{CityMaterials.PathVariable}=путь к файлу.";
        }
    }
}
