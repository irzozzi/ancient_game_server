using System;
using System.Collections.Generic;
using System.Linq;
using AncientServer.Models;

namespace AncientServer.Services;

/// <summary>
/// E02-01: стартовое состояние поместья по E-OWNER-DECISIONS-20261106 («Поместье и комнаты»):
/// готовое Капище 1, 1000 платины, 1000 энергии духа, 100 донатных монет. Это решение владельца,
/// а не ячейка книги, поэтому оно живёт в коде, а не в каталоге.
/// </summary>
internal sealed record EstateStartState(int KapishcheLevel, int Platinum, int SpiritEnergy, int DonationCoins)
{
    public static EstateStartState NewPlayer { get; } = new(1, 1000, 1000, 100);
}

/// <summary>
/// Один шаг плана стройки Капища 2. Стоимость в платине/донате — null, если валюта не названа
/// (тогда сумма попадает в <see cref="KapishcheTwoPlan.UnconfirmedCostAmount"/>, а не в платину).
/// </summary>
internal sealed record KapishcheTwoStep(
    string ItemId,
    int Level,
    int? PlatinumCost,
    int? DonationCost,
    int? InstantDonationCost,
    int? BuildTime,
    bool CostCurrencyUnconfirmed);

/// <summary>
/// Проверка достижимости Капища 2 из старта. <see cref="FullyConfirmed"/> = true только когда
/// все стоимости названы в источнике, требования разрешены и подтверждённых ресурсов хватает.
/// </summary>
internal sealed record KapishcheTwoPlan(
    bool RequirementsResolved,
    bool ResourcesSufficient,
    bool FullyConfirmed,
    int ConfirmedPlatinumCost,
    int ConfirmedDonationCost,
    int UnconfirmedCostAmount,
    int ProjectedPlatinumCost,
    long TotalBuildSeconds,
    IReadOnlyList<KapishcheTwoStep> Steps,
    IReadOnlyList<BuildingDiagnostic> Blockers);

/// <summary>
/// E02-01: достижимость Капища 2 и минимальный план шагов. Ничего не додумывает: валюта, которую
/// источник не назвал, остаётся неподтверждённой (blocker UNIT_UNCONFIRMED), а не превращается
/// в платину. <see cref="KapishcheTwoPlan.ProjectedPlatinumCost"/> — только справочная оценка
/// «если бы все неподтверждённые суммы были платиной»; она не является игровым правилом.
/// </summary>
internal static class BuildingReachability
{
    public const string PlatinumResource = "resource.platinum";
    public const string DonationResource = "resource.donation-coins";

    public static KapishcheTwoPlan KapishcheTwo(EstateStartState start) =>
        KapishcheTwo(start, out _);

    public static KapishcheTwoPlan KapishcheTwo(
        EstateStartState start,
        out IReadOnlyList<BuildingDiagnostic> blockers)
    {
        var problems = new List<BuildingDiagnostic>();
        blockers = problems;

        bool resolved = true;
        var order = new List<BuildingCatalogItem>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var visiting = new HashSet<string>(StringComparer.Ordinal);

        void Collect(string id)
        {
            if (seen.Contains(id)) return;
            if (!visiting.Add(id))
            {
                resolved = false;
                problems.Add(new BuildingDiagnostic(
                    BuildingCatalogCodes.RequirementCycle, id, "requirements", string.Empty,
                    $"Цикл требований вокруг {id}; порядок шагов не определён."));
                return;
            }

            if (!BuildingCatalog.TryGet(id, out var item))
            {
                resolved = false;
                problems.Add(new BuildingDiagnostic(
                    BuildingCatalogCodes.RequirementUnresolved, id, "requirements", string.Empty,
                    "Требование отсутствует в каталоге; достижимость не подтверждена."));
                visiting.Remove(id);
                return;
            }

            foreach (var requirement in item.Requirements ?? Array.Empty<BuildingCatalogRequirement>())
            {
                if (requirement is null || requirement.Building is null) continue;
                Collect(requirement.Building);
            }

            visiting.Remove(id);
            if (seen.Add(id)) order.Add(item);
        }

        Collect(BuildingCatalog.KapishcheTwoId);

        if (start.KapishcheLevel < 1)
        {
            resolved = false;
            problems.Add(new BuildingDiagnostic(
                BuildingCatalogCodes.LevelOutOfRange, BuildingCatalog.KapishcheOneId, "level",
                StartStateProvenance,
                "Стартовое поместье без Капища 1: постройки начать нельзя."));
        }

        int platinum = 0;
        int donation = 0;
        int unconfirmed = 0;
        long seconds = 0;
        var steps = new List<KapishcheTwoStep>();

        foreach (var item in order)
        {
            int? platinumCost = null;
            int? donationCost = null;
            bool costUnconfirmed = false;

            foreach (var cost in item.Cost ?? Array.Empty<BuildingCatalogCost>())
            {
                if (cost is null) continue;

                if (cost.Resource is null)
                {
                    costUnconfirmed = true;
                    unconfirmed = checked(unconfirmed + cost.Amount);
                    problems.Add(new BuildingDiagnostic(
                        BuildingCatalogCodes.UnitUnconfirmed, item.Id, "cost.amount",
                        BuildingCatalog.Provenance(item, "cost.amount"),
                        $"Стоимость {cost.Amount} без названного ресурса: в платину не включена."));
                    continue;
                }

                if (string.Equals(cost.Resource, PlatinumResource, StringComparison.Ordinal))
                {
                    platinum = checked(platinum + cost.Amount);
                    platinumCost = checked((platinumCost ?? 0) + cost.Amount);
                }
                else if (string.Equals(cost.Resource, DonationResource, StringComparison.Ordinal))
                {
                    donation = checked(donation + cost.Amount);
                    donationCost = checked((donationCost ?? 0) + cost.Amount);
                }
                else
                {
                    problems.Add(new BuildingDiagnostic(
                        BuildingCatalogCodes.UnitUnconfirmed, item.Id, "cost.amount",
                        BuildingCatalog.Provenance(item, "cost.amount"),
                        $"Ресурс {cost.Resource} не входит в стартовый кошелёк; расход не оценён."));
                }
            }

            if (item.BuildTime is null)
            {
                problems.Add(new BuildingDiagnostic(
                    BuildingCatalogCodes.ContentUnavailable, item.Id, "buildTime",
                    BuildingCatalog.Provenance(item, "buildTime"),
                    "Время шага в источнике не задано; 0 секунд не подставляется."));
            }
            else
            {
                seconds = checked(seconds + item.BuildTime.Value);
            }

            steps.Add(new KapishcheTwoStep(item.Id, item.Level, platinumCost, donationCost,
                item.InstantCost?.Amount, item.BuildTime, costUnconfirmed));
        }

        bool resources = platinum <= start.Platinum && donation <= start.DonationCoins;
        int projected = checked(platinum + unconfirmed);
        bool fullyConfirmed = resolved && resources && problems.Count == 0;

        return new KapishcheTwoPlan(resolved, resources, fullyConfirmed, platinum, donation,
            unconfirmed, projected, seconds, steps.AsReadOnly(), problems.AsReadOnly());
    }

    private const string StartStateProvenance = "decisions:E-OWNER-DECISIONS-20261106#rooms";
}
