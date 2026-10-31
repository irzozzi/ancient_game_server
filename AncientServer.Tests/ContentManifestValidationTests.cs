using System;
using System.Collections.Generic;
using System.Linq;
using AncientServer.Models;
using AncientServer.Services;

namespace AncientServer.Tests;

/// <summary>
/// D12: проверки валидатора без XLSX и БД. Синтетические наборы проверяют digest, версию,
/// дубликаты ID/естественных ключей, ссылки, requires и разделение стадий.
/// </summary>
public class ContentManifestValidationTests
{
    private static ContentManifestItem Item(
        string id,
        string naturalKey = "key",
        string digestLine = "value") => new()
    {
        Id = id,
        Type = id.Split('.')[1],
        NaturalKey = naturalKey,
        DigestLine = digestLine,
        SourceCell = "A1"
    };

    private static ContentSetManifest Set(
        string contentSet,
        ContentSetStage stage,
        ContentSetStatus status,
        IReadOnlyList<ContentManifestItem> items,
        IReadOnlyList<ContentManifestRequirement>? requires = null,
        IReadOnlyList<ContentManifestNameReference>? nameReferences = null,
        IReadOnlyList<string>? namedKeys = null,
        IReadOnlyList<string>? unconfirmed = null,
        IReadOnlyList<ContentManifestDiagnostic>? diagnostics = null,
        string? digest = null,
        string? versionLabel = null)
    {
        string computed = ContentPackageValidator.ComputeDigest(items);
        return new ContentSetManifest
        {
            ContentSet = contentSet,
            Stage = stage,
            Status = status,
            ParsedCount = items.Count,
            Version = 1,
            VersionLabel = versionLabel ?? ContentPackageValidator.BuildVersionLabel(contentSet, computed),
            Digest = digest ?? computed,
            Items = items,
            Sources = new[]
            {
                new ContentManifestSource
                {
                    FileName = "book.xlsx",
                    Sheet = "Sheet",
                    Sha256 = new string('a', 64)
                }
            },
            Requires = requires ?? Array.Empty<ContentManifestRequirement>(),
            NameReferences = nameReferences ?? Array.Empty<ContentManifestNameReference>(),
            NamedKeys = namedKeys ?? Array.Empty<string>(),
            UnconfirmedPaths = unconfirmed ?? Array.Empty<string>(),
            Diagnostics = diagnostics ?? Array.Empty<ContentManifestDiagnostic>()
        };
    }

    private static ContentSetManifest Spec(string contentSet) => new()
    {
        ContentSet = contentSet,
        Stage = ContentSetStage.Spec,
        Status = ContentSetStatus.Draft,
        ParsedCount = 0,
        Version = 0,
        VersionLabel = string.Empty,
        Digest = string.Empty,
        Items = Array.Empty<ContentManifestItem>(),
        Sources = Array.Empty<ContentManifestSource>(),
        Requires = Array.Empty<ContentManifestRequirement>(),
        NameReferences = Array.Empty<ContentManifestNameReference>(),
        NamedKeys = Array.Empty<string>(),
        UnconfirmedPaths = Array.Empty<string>(),
        Diagnostics = Array.Empty<ContentManifestDiagnostic>(),
        Note = "только спецификация"
    };

    private static ContentValidationReport Validate(params ContentSetManifest[] sets) =>
        ContentPackageValidator.Validate(new ContentManifest { Sets = sets });

    [Fact]
    public void Validate_ValidVerifiedSet_IsValid()
    {
        var set = Set(
            ContentSetNames.Cities,
            ContentSetStage.Verified,
            ContentSetStatus.Verified,
            new[] { Item("cities.city.a"), Item("cities.city.b", "key-b", "value-b") });

        var report = Validate(set);

        Assert.True(report.IsValid);
        Assert.Empty(report.Issues);
        Assert.Equal(2, report.ParsedCount);
        Assert.Equal(2, report.CheckedCount);
        Assert.Equal(0, report.ImportedCount);
        Assert.Contains("digest проверен", report.ToText());
    }

    [Fact]
    public void Validate_DigestMismatch_IsError()
    {
        var set = Set(
            ContentSetNames.Cities,
            ContentSetStage.Verified,
            ContentSetStatus.Verified,
            new[] { Item("cities.city.a") },
            digest: new string('0', 64));

        var report = Validate(set);

        Assert.Contains(report.Issues, issue =>
            issue.Code == ContentValidationCodes.DigestMismatch &&
            issue.Severity == ContentValidationSeverity.Error);
    }

    [Fact]
    public void Validate_DuplicateId_IsError()
    {
        var set = Set(
            ContentSetNames.Cities,
            ContentSetStage.Parsed,
            ContentSetStatus.Draft,
            new[] { Item("cities.city.a", "one"), Item("cities.city.a", "two") });

        var report = Validate(set);

        Assert.Contains(report.Issues, issue =>
            issue.Code == ContentValidationCodes.IdDuplicate &&
            issue.Severity == ContentValidationSeverity.Error);
    }

    [Fact]
    public void Validate_DuplicateNaturalKey_IsError()
    {
        var set = Set(
            ContentSetNames.Cities,
            ContentSetStage.Parsed,
            ContentSetStatus.Draft,
            new[] { Item("cities.city.a", "same"), Item("cities.city.b", "same") });

        var report = Validate(set);

        Assert.Contains(report.Issues, issue =>
            issue.Code == ContentValidationCodes.NaturalKeyDuplicate &&
            issue.Severity == ContentValidationSeverity.Error);
    }

    [Fact]
    public void Validate_CrossSetIdCollision_IsError()
    {
        var cities = Set(
            ContentSetNames.Cities,
            ContentSetStage.Verified,
            ContentSetStatus.Verified,
            new[] { Item("cities.city.same") });
        var mobs = Set(
            ContentSetNames.Mobs,
            ContentSetStage.Parsed,
            ContentSetStatus.Draft,
            new[] { Item("cities.city.same") });

        var report = Validate(cities, mobs);

        Assert.Contains(report.Issues, issue =>
            issue.Code == ContentValidationCodes.IdCollision &&
            issue.Severity == ContentValidationSeverity.Error);
    }

    [Fact]
    public void Validate_UnresolvedNameReference_IsWarningForParsedSet()
    {
        var cities = Set(
            ContentSetNames.Cities,
            ContentSetStage.Parsed,
            ContentSetStatus.Draft,
            new[] { Item("cities.city.a") },
            namedKeys: new[] { "Матория" });
        var mobs = Set(
            ContentSetNames.Mobs,
            ContentSetStage.Parsed,
            ContentSetStatus.Draft,
            new[] { Item("mobs.mob.warrior-territory-1-camp-1") },
            requires: new[]
            {
                new ContentManifestRequirement { ContentSet = ContentSetNames.Cities, Version = 1 }
            },
            nameReferences: new[]
            {
                new ContentManifestNameReference
                {
                    Field = "continentGroup",
                    TargetContentSet = ContentSetNames.Cities,
                    TargetName = "Лумания",
                    ItemCount = 2,
                    SourceCell = "E2"
                }
            });

        var report = Validate(cities, mobs);

        Assert.Contains(report.Issues, issue =>
            issue.Code == ContentValidationCodes.LinkUnresolved &&
            issue.Severity == ContentValidationSeverity.Warning);
        Assert.True(report.IsValid);
    }

    [Fact]
    public void Validate_UnresolvedNameReference_IsErrorForVerifiedSet()
    {
        var cities = Set(
            ContentSetNames.Cities,
            ContentSetStage.Verified,
            ContentSetStatus.Verified,
            new[] { Item("cities.city.a") },
            namedKeys: new[] { "Матория" });
        var mobs = Set(
            ContentSetNames.Mobs,
            ContentSetStage.Verified,
            ContentSetStatus.Verified,
            new[] { Item("mobs.mob.warrior-territory-1-camp-1") },
            requires: new[]
            {
                new ContentManifestRequirement { ContentSet = ContentSetNames.Cities, Version = 1 }
            },
            nameReferences: new[]
            {
                new ContentManifestNameReference
                {
                    Field = "continentGroup",
                    TargetContentSet = ContentSetNames.Cities,
                    TargetName = "Лумания",
                    ItemCount = 2
                }
            });

        var report = Validate(cities, mobs);

        Assert.Contains(report.Issues, issue =>
            issue.Code == ContentValidationCodes.LinkUnresolved &&
            issue.Severity == ContentValidationSeverity.Error);
    }

    [Fact]
    public void Validate_RequiresMissing_IsErrorForVerifiedSet()
    {
        var set = Set(
            ContentSetNames.Mobs,
            ContentSetStage.Verified,
            ContentSetStatus.Verified,
            new[] { Item("mobs.mob.warrior-territory-1-camp-1") },
            requires: new[]
            {
                new ContentManifestRequirement { ContentSet = ContentSetNames.Heroes, Version = 1 }
            });

        var report = Validate(set);

        Assert.Contains(report.Issues, issue =>
            issue.Code == ContentValidationCodes.RequiresMissing &&
            issue.Severity == ContentValidationSeverity.Error);
    }

    [Fact]
    public void Validate_UnconfirmedPath_KeepsDraftAndIsWarning()
    {
        var set = Set(
            ContentSetNames.Mobs,
            ContentSetStage.Parsed,
            ContentSetStatus.Draft,
            new[] { Item("mobs.mob.warrior-territory-1-camp-1") },
            unconfirmed: new[] { "strength" });

        var report = Validate(set);

        Assert.True(report.IsValid);
        Assert.Contains(report.Issues, issue =>
            issue.Code == ContentValidationCodes.UnconfirmedPath &&
            issue.Severity == ContentValidationSeverity.Warning);
    }

    [Fact]
    public void Validate_VerifiedWithUnconfirmed_IsError()
    {
        var set = Set(
            ContentSetNames.Mobs,
            ContentSetStage.Verified,
            ContentSetStatus.Verified,
            new[] { Item("mobs.mob.warrior-territory-1-camp-1") },
            unconfirmed: new[] { "strength" });

        var report = Validate(set);

        Assert.Contains(report.Issues, issue =>
            issue.Code == ContentValidationCodes.VerifiedWithUnconfirmed &&
            issue.Severity == ContentValidationSeverity.Error);
    }

    [Fact]
    public void Validate_ImportedWithoutVerified_IsError()
    {
        var set = Set(
            ContentSetNames.Cities,
            ContentSetStage.Imported,
            ContentSetStatus.Draft,
            new[] { Item("cities.city.a") });

        var report = Validate(set);

        Assert.Contains(report.Issues, issue =>
            issue.Code == ContentValidationCodes.ImportedWithoutVerified &&
            issue.Severity == ContentValidationSeverity.Error);
        Assert.Equal(0, report.ImportedCount);
    }

    [Fact]
    public void Validate_SpecSet_IsNotImported()
    {
        var report = Validate(Spec(ContentSetNames.Skills), Spec(ContentSetNames.Buildings));

        Assert.True(report.IsValid);
        Assert.Equal(0, report.ParsedCount);
        Assert.Equal(0, report.CheckedCount);
        Assert.Equal(0, report.ImportedCount);
        Assert.Equal(2, report.Issues.Count(issue =>
            issue.Code == ContentValidationCodes.SetSpecOnly &&
            issue.Severity == ContentValidationSeverity.Info));
        Assert.Contains("spec", report.ToText());
    }

    [Fact]
    public void Validate_SpecWithItems_IsError()
    {
        var set = new ContentSetManifest
        {
            ContentSet = ContentSetNames.Skills,
            Stage = ContentSetStage.Spec,
            Status = ContentSetStatus.Draft,
            Items = new[] { Item("skills.skill.a") }
        };

        var report = Validate(set);

        Assert.Contains(report.Issues, issue =>
            issue.Code == ContentValidationCodes.SpecHasItems &&
            issue.Severity == ContentValidationSeverity.Error);
    }

    [Fact]
    public void ComputeDigest_IgnoresItemOrder()
    {
        var first = new[] { Item("cities.city.a", "a", "1"), Item("cities.city.b", "b", "2") };
        var second = first.Reverse().ToArray();

        Assert.Equal(
            ContentPackageValidator.ComputeDigest(first),
            ContentPackageValidator.ComputeDigest(second));
    }

    [Fact]
    public void Validate_VersionLabelMismatch_IsError()
    {
        var set = Set(
            ContentSetNames.Cities,
            ContentSetStage.Verified,
            ContentSetStatus.Verified,
            new[] { Item("cities.city.a") },
            versionLabel: "cities-not-a-digest");

        var report = Validate(set);

        Assert.Contains(report.Issues, issue =>
            issue.Code == ContentValidationCodes.VersionLabelInvalid &&
            issue.Severity == ContentValidationSeverity.Error);
    }

    [Fact]
    public void Validate_SourceHashMismatch_IsError()
    {
        var set = Set(
            ContentSetNames.Cities,
            ContentSetStage.Verified,
            ContentSetStatus.Verified,
            new[] { Item("cities.city.a") });
        var report = ContentPackageValidator.Validate(
            new ContentManifest { Sets = new[] { set } },
            new Dictionary<string, string> { ["book.xlsx"] = new string('b', 64) });

        Assert.Contains(report.Issues, issue =>
            issue.Code == ContentValidationCodes.SourceHashMismatch &&
            issue.Severity == ContentValidationSeverity.Error);
    }

    [Fact]
    public void ToText_ShowsParsedCheckedImportedColumns()
    {
        var report = Validate(Set(
            ContentSetNames.Cities,
            ContentSetStage.Parsed,
            ContentSetStatus.Draft,
            new[] { Item("cities.city.a") }));

        string text = report.ToText();

        Assert.Contains("Разобрано", text);
        Assert.Contains("Проверено", text);
        Assert.Contains("Подключено", text);
        Assert.Contains("digest проверен", text);
    }
}
