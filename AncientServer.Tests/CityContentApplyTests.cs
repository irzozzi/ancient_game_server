using System;
using System.Linq;
using System.Threading.Tasks;
using AncientServer.Data;
using AncientServer.Models;
using AncientServer.Services;
using Microsoft.EntityFrameworkCore;

namespace AncientServer.Tests;

/// <summary>
/// D05: dry-run и применение городов на изолированной тестовой БД (S12). Проверяется:
/// dry-run не пишет; повторное применение не создаёт дублей и не меняет Cities.Id;
/// невалидный пакет и пакет с блокером БД не применяются даже частично; отчёт содержит
/// версию и изменения. Континенты 2–4 создаются тестом как синтетические TEST-* строки:
/// книга задаёт только номера континентов, а внешний ключ требует существующих записей.
/// </summary>
[Collection(PostgresFixture.CollectionName)]
[Trait("Category", "Integration")]
public class CityContentApplyTests : IAsyncLifetime
{
    private const string Sheet = CitySheetParser.SheetName;
    private const string SourceFile = "Города.xlsx";
    private const string SourceSha = "0e06e7634a5d867e5281e8d472f6ee10400922258b7c21df519a3bd56b758b16";
    private const string DefaultBuff = "сила атаки +4% воитель";

    private readonly PostgresFixture _db;

    public CityContentApplyTests(PostgresFixture db)
    {
        _db = db;
    }

    public Task InitializeAsync() => _db.ResetAsync();

    public Task DisposeAsync() => _db.ResetAsync();

    [PostgresFact]
    public async Task DryRun_ShowsAddedCities_AndDoesNotWrite()
    {
        await EnsureContinentsAsync(2, 3, 4);
        var batch = BuildFourCities();

        await using var context = _db.CreateContext();
        string before = await SnapshotAsync(context);

        var report = await new CityContentApplier(context).DryRunAsync(batch);

        Assert.True(report.IsDryRun);
        Assert.False(report.IsApplied);
        Assert.True(report.IsApplicable, string.Join("; ", report.Errors));
        Assert.Equal(4, report.AddedCount);
        Assert.Equal(0, report.UpdatedCount);
        Assert.Equal(0, report.UnchangedCount);
        Assert.All(report.Changes, change => Assert.Null(change.CityId));
        Assert.Contains("dry-run", report.ToText());
        Assert.Contains(batch.VersionLabel, report.ToText());
        Assert.Contains("формат 1.0", report.ToText());

        Assert.Equal(before, await SnapshotAsync(context));
    }

    [PostgresFact]
    public async Task Apply_AddsCities_AndSecondApplyChangesNothing()
    {
        await EnsureContinentsAsync(2, 3, 4);
        var batch = BuildFourCities();
        int[] assignedIds;

        await using (var context = _db.CreateContext())
        {
            var report = await new CityContentApplier(context).ApplyAsync(batch);

            Assert.True(report.IsApplied, string.Join("; ", report.Errors));
            Assert.False(report.IsDryRun);
            Assert.Equal(4, report.AddedCount);
            Assert.All(report.Changes, change => Assert.NotNull(change.CityId));
            assignedIds = report.Changes.Select(change => change.CityId!.Value).ToArray();
        }

        await using (var context = _db.CreateContext())
        {
            var cities = await context.Cities.AsNoTracking()
                .Where(city => city.ContentId != null)
                .OrderBy(city => city.Id)
                .ToListAsync();

            Assert.Equal(4, cities.Count);
            Assert.Equal(assignedIds, cities.Select(city => city.Id));

            var trigrad = Assert.Single(cities, city => city.ContentId == "cities.city.trigrad");
            Assert.Equal("Триград", trigrad.Name);
            Assert.Equal(1, trigrad.ContinentId);
            Assert.Equal(1, trigrad.Level);
            Assert.Equal(DefaultBuff, trigrad.Buff);

            // Существующий город тестового мира не переписан и не удалён.
            var seeded = await context.Cities.AsNoTracking().SingleAsync(city => city.Id == 1);
            Assert.Equal(TestSeed.CityName, seeded.Name);
            Assert.Null(seeded.ContentId);

            var second = await new CityContentApplier(context).ApplyAsync(batch);

            Assert.True(second.IsApplied);
            Assert.Equal(0, second.AddedCount);
            Assert.Equal(0, second.UpdatedCount);
            Assert.Equal(4, second.UnchangedCount);
            Assert.Equal(assignedIds, second.Changes.Select(change => change.CityId!.Value));
        }

        await using (var context = _db.CreateContext())
        {
            Assert.Equal(5, await context.Cities.CountAsync());
        }
    }

    [PostgresFact]
    public async Task Apply_ChangedBuff_KeepsCityIdAndOtherCityData()
    {
        await EnsureContinentsAsync(2, 3, 4);
        var first = BuildFourCities();
        int cityId;

        await using (var context = _db.CreateContext())
        {
            await new CityContentApplier(context).ApplyAsync(first);

            var city = await context.Cities.SingleAsync(item => item.ContentId == "cities.city.trigrad");
            cityId = city.Id;
            city.Mines.Add(new Mine
            {
                Id = "test-mine-d05",
                Type = "platinum",
                LocalX = 0.3f,
                LocalZ = 0.4f,
                Amount = 5,
                MaxAmount = 5
            });
            city.Settlements.Add(new PlayerSettlement
            {
                PlayerId = TestSeed.PlayerId,
                LocalX = 0.1f,
                LocalZ = 0.2f,
                Level = 1
            });

            // jsonb-колонки EF не отслеживает по элементам (см. GameController): помечаем изменёнными.
            context.Entry(city).Property(item => item.Mines).IsModified = true;
            context.Entry(city).Property(item => item.Settlements).IsModified = true;
            await context.SaveChangesAsync();
        }

        var changed = BuildFourCities("макс здоровье +4%  воитель");

        await using (var context = _db.CreateContext())
        {
            var dryRun = await new CityContentApplier(context).DryRunAsync(changed);

            Assert.Equal(0, dryRun.AddedCount);
            Assert.Equal(4, dryRun.UpdatedCount);
            var change = Assert.Single(dryRun.Changes, item => item.Id == "cities.city.trigrad");
            Assert.Equal(CityContentChangeKind.Updated, change.Kind);
            Assert.Equal(cityId, change.CityId!.Value);
            Assert.Contains(change.Fields, field => field.Field == "Buff");

            var applied = await new CityContentApplier(context).ApplyAsync(changed);
            Assert.True(applied.IsApplied, string.Join("; ", applied.Errors));
            Assert.Equal(4, applied.UpdatedCount);
        }

        await using (var context = _db.CreateContext())
        {
            var city = await context.Cities.AsNoTracking()
                .SingleAsync(item => item.ContentId == "cities.city.trigrad");

            Assert.Equal(cityId, city.Id);
            Assert.Equal("макс здоровье +4%  воитель", city.Buff);
            Assert.Equal("test-mine-d05", Assert.Single(city.Mines).Id);
            Assert.Equal(TestSeed.PlayerId, Assert.Single(city.Settlements).PlayerId);
            Assert.Equal(5, await context.Cities.CountAsync());
        }
    }

    [PostgresFact]
    public async Task Apply_PackageWithMissingContinent_WritesNothing()
    {
        // Континенты 2–4 не создаются: в БД есть только континент 1 из TestSeed.
        var batch = BuildFourCities();

        await using var context = _db.CreateContext();
        string before = await SnapshotAsync(context);

        var report = await new CityContentApplier(context).ApplyAsync(batch);

        Assert.False(report.IsApplied);
        Assert.Equal(3, report.Errors.Count(error => error.Code == CityContentErrorCodes.ContinentMissing));
        Assert.Equal(4, report.Changes.Count);
        Assert.Equal(before, await SnapshotAsync(context));
    }

    [CityApplyFact]
    public async Task RealWorkbook_TwoSlugCollisions_RejectsWholePackageAndWritesNothing()
    {
        // Книга содержит две пары названий, различающихся только «ь»:
        // Стрибоград (V11) / Стрибоградь (V33) и Пылеград (W36) / Пылеградь (W107).
        // По CONTENT-SCHEMA.md §4.3 «ь» не транслитерируется, по §4.2.5 коллизия ID — ошибка,
        // автоматические суффиксы запрещены. Поэтому пакет отклоняется целиком, а вопрос
        // дискриминатора ID остаётся открытым (см. отчёт D05).
        await EnsureContinentsAsync(2, 3, 4);
        var batch = CityContentBatchBuilder.BuildFromFile(CityMaterials.RequirePath());

        Assert.False(batch.IsValid);
        Assert.Equal(478, batch.Items.Count);
        Assert.Equal(2, batch.Errors.Count(error => error.Code == CityContentErrorCodes.SlugDuplicate));
        Assert.Contains(batch.Errors, error =>
            error.Code == CityContentErrorCodes.SlugDuplicate && error.Cell == "V33");
        Assert.Contains(batch.Errors, error =>
            error.Code == CityContentErrorCodes.SlugDuplicate && error.Cell == "W107");

        await using var context = _db.CreateContext();
        string before = await SnapshotAsync(context);

        var dryRun = await new CityContentApplier(context).DryRunAsync(batch);
        Assert.False(dryRun.IsApplicable);
        Assert.Empty(dryRun.Changes);

        var report = await new CityContentApplier(context).ApplyAsync(batch);
        Assert.False(report.IsApplied);
        Assert.Equal(2, report.Errors.Count(error => error.Code == CityContentErrorCodes.SlugDuplicate));

        Assert.Equal(before, await SnapshotAsync(context));
        Assert.Equal(1, await context.Cities.CountAsync());
    }

    [PostgresFact]
    public async Task Apply_InvalidPackage_WritesNothing()
    {
        // «Еж» и «Ёж» дают один ID: пакет невалиден и должен быть отклонён целиком.
        var batch = BuildFourCities(DefaultBuff, "Еж", "Ёж", "В", "Г");

        await using var context = _db.CreateContext();
        string before = await SnapshotAsync(context);

        var report = await new CityContentApplier(context).ApplyAsync(batch);

        Assert.False(report.IsApplied);
        Assert.Contains(report.Errors, error => error.Code == CityContentErrorCodes.SlugDuplicate);
        Assert.Equal(before, await SnapshotAsync(context));
    }

    /// <summary>Создаёт отсутствующие континенты синтетическими TEST-* строками (не контент).</summary>
    private async Task EnsureContinentsAsync(params int[] continentIds)
    {
        await using var context = _db.CreateContext();

        foreach (int id in continentIds)
        {
            if (await context.Continents.AnyAsync(continent => continent.Id == id))
                continue;

            context.Continents.Add(new Continent
            {
                Id = id,
                Name = $"TEST-CONTINENT-{id}",
                Element = "test",
                Description = "Synthetic D05 scaffolding, not game content",
                CenterX = 0,
                CenterZ = 0,
                MaxPlayers = 1,
                CurrentPlayers = 0,
                IsAvailable = true,
                IsStarter = false,
                IsCentral = false,
                LevelRequirement = 1,
                BonusType = "none"
            });
        }

        await context.SaveChangesAsync();
    }

    /// <summary>Пакет из одной строки листа с четырьмя городами (континенты 1–4).</summary>
    private static CityContentBatch BuildFourCities(
        string buff = DefaultBuff,
        string matoria = "Триград",
        string granivent = "Вихревод",
        string termalia = "Топливин",
        string lumaria = "Радомирск")
    {
        var grid = new SheetGrid().Row(3, "1 уровень", "1", matoria, granivent, termalia, lumaria, buff);
        var parseResult = CitySheetParser.ParseRows(Sheet, grid.Build());
        return CityContentBatchBuilder.Build(parseResult, SourceFile, SourceSha);
    }

    /// <summary>Слепок всех городов: доказывает, что dry-run и отказ не изменили ни строки.</summary>
    private static async Task<string> SnapshotAsync(AncientGameContext context)
    {
        var cities = await context.Cities.AsNoTracking()
            .OrderBy(city => city.Id)
            .Select(city => new { city.Id, city.ContentId, city.Level, city.ContinentId, city.Name, city.Buff })
            .ToListAsync();

        return string.Join("\n", cities.Select(city =>
            $"{city.Id}|{city.ContentId ?? "-"}|{city.Level}|{city.ContinentId}|{city.Name}|{city.Buff}"));
    }
}

/// <summary>
/// D05: факт применения реальной книги требует и изолированной БД, и оригинала XLSX.
/// Без любого из них тест помечается Skipped с причиной, а не проходит молча.
/// </summary>
public sealed class CityApplyFactAttribute : FactAttribute
{
    public CityApplyFactAttribute()
    {
        if (!TestPostgres.IsConfigured)
        {
            Skip = $"Тестовая БД не настроена: задайте {TestPostgres.ConnectionStringVariable} " +
                   "(scripts/test-db.sh test).";
        }
        else if (CityMaterials.TryResolvePath() is null)
        {
            Skip = $"Оригинал «{CityMaterials.FileName}» не найден: задайте " +
                   $"{CityMaterials.PathVariable}=путь к файлу.";
        }
    }
}
