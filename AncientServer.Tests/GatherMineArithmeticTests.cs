using System.Text.Json;
using AncientServer.Controllers;
using AncientServer.Models;
using AncientServer.Services;

namespace AncientServer.Tests;

/// <summary>
/// Арифметика добычи и ответ после респавна (задача S11).
/// Проверяется критерий: <c>0 &lt;= остаток &lt;= MaxAmount</c>, награда соответствует
/// сохранённому правилу (10% бонуса с усечением, не больше остатка шахты), после респавна
/// в ответе есть Id и остаток новой шахты, переполнение int обрабатывается.
/// Тесты не обращаются к БД: считаются только числа, а замена шахты и форма ответа —
/// внутренние методы контроллера над обычными объектами.
/// </summary>
public class GatherMineArithmeticTests
{
    private const int MineMaxAmount = 1200;

    [Fact]
    public void Apply_WithBonus_AddsTenPercent_AndKeepsRemainder()
    {
        var outcome = MineGathering.Apply(100, 1000, MineMaxAmount, "platinum", "defense");

        Assert.Equal(100, outcome.Requested);
        Assert.Equal(1000, outcome.RemainingBefore);
        Assert.Equal(110, outcome.Gathered);
        Assert.Equal(890, outcome.RemainingAfter);
        Assert.False(outcome.Respawned);
    }

    [Fact]
    public void Apply_WithBonus_CapsGatheredByRemaining_SoRemainderIsNeverNegative()
    {
        // Прежний дефект: остаток 50, запрос 100, бонус 10% давал 55 и остаток -5.
        var outcome = MineGathering.Apply(100, 50, MineMaxAmount, "platinum", "defense");

        Assert.Equal(50, outcome.Gathered);
        Assert.Equal(0, outcome.RemainingAfter);
        Assert.True(outcome.Respawned);
    }

    [Fact]
    public void Apply_WithoutContinentBonus_ReturnsRequestedAmount()
    {
        var outcome = MineGathering.Apply(100, 1000, MineMaxAmount, "platinum", null);

        Assert.Equal(100, outcome.Gathered);
        Assert.Equal(900, outcome.RemainingAfter);
    }

    [Theory]
    [InlineData("platinum", "speed")]
    [InlineData("spirit", "defense")]
    [InlineData("platinum", "other")]
    public void Apply_WithMismatchedBonusType_DoesNotAddBonus(string mineType, string continentBonusType)
    {
        var outcome = MineGathering.Apply(100, 1000, MineMaxAmount, mineType, continentBonusType);

        Assert.Equal(100, outcome.Gathered);
        Assert.Equal(900, outcome.RemainingAfter);
    }

    [Fact]
    public void Apply_ForSpiritWithSpeedBonus_AddsTenPercent()
    {
        var outcome = MineGathering.Apply(100, 1000, MineMaxAmount, "spirit", "speed");

        Assert.Equal(110, outcome.Gathered);
        Assert.Equal(890, outcome.RemainingAfter);
    }

    [Fact]
    public void Apply_WithFullRemainder_RequestsRespawn()
    {
        var outcome = MineGathering.Apply(MineMaxAmount, MineMaxAmount, MineMaxAmount, "platinum", null);

        Assert.Equal(MineMaxAmount, outcome.Gathered);
        Assert.Equal(0, outcome.RemainingAfter);
        Assert.True(outcome.Respawned);
    }

    [Fact]
    public void Apply_WhenRequestedAboveRemaining_TakesOnlyRemainder()
    {
        var outcome = MineGathering.Apply(int.MaxValue, 30, MineMaxAmount, "spirit", "speed");

        Assert.Equal(30, outcome.Gathered);
        Assert.Equal(0, outcome.RemainingAfter);
        Assert.True(outcome.Respawned);
    }

    [Fact]
    public void Apply_TruncatesBonusPercent_AsBefore()
    {
        // 15 + 10% = 16.5 -> 16 (усечение, как (int)(15 * 1.1f)).
        var outcome = MineGathering.Apply(15, 100, MineMaxAmount, "platinum", "defense");

        Assert.Equal(16, outcome.Gathered);
        Assert.Equal(84, outcome.RemainingAfter);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(int.MinValue)]
    public void Apply_RejectsNonPositiveRequested(int requested)
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => MineGathering.Apply(requested, 1000, MineMaxAmount, "platinum", "defense"));
    }

    [Fact]
    public void Apply_WithEmptyMine_ReturnsNothing_AndDoesNotRespawn()
    {
        var outcome = MineGathering.Apply(50, 0, MineMaxAmount, "platinum", "defense");

        Assert.Equal(0, outcome.Gathered);
        Assert.Equal(0, outcome.RemainingAfter);
        Assert.False(outcome.Respawned);
    }

    [Fact]
    public void Apply_AlwaysKeepsRemainderWithinBoundsAndGatheredWithinRemainder()
    {
        int[] requests = { 1, 15, 100, 1200, int.MaxValue };
        string[] mineTypes = { "platinum", "spirit" };
        string?[] bonusTypes = { "defense", "speed", null };

        for (int remaining = 0; remaining <= MineMaxAmount; remaining += 13)
        {
            foreach (var request in requests)
            {
                foreach (var mineType in mineTypes)
                {
                    foreach (var bonusType in bonusTypes)
                    {
                        var outcome = MineGathering.Apply(request, remaining, MineMaxAmount, mineType, bonusType);

                        Assert.InRange(outcome.RemainingAfter, 0, MineMaxAmount);
                        Assert.InRange(outcome.Gathered, 0, outcome.RemainingBefore);
                        Assert.Equal(remaining, outcome.RemainingBefore);
                        Assert.Equal(outcome.RemainingBefore - outcome.Gathered, outcome.RemainingAfter);
                        Assert.Equal(outcome.RemainingAfter == 0 && remaining > 0, outcome.Respawned);
                    }
                }
            }
        }
    }

    [Fact]
    public void Apply_WithIntMaxValues_DoesNotReturnNegativeRemainder()
    {
        var outcome = MineGathering.Apply(int.MaxValue, int.MaxValue, int.MaxValue, "platinum", "defense");

        Assert.Equal(int.MaxValue, outcome.Gathered);
        Assert.Equal(0, outcome.RemainingAfter);
        Assert.True(outcome.Respawned);
    }

    [Fact]
    public void Apply_WhenStoredRemainderAboveMax_ClampsRemainderToMax()
    {
        // Защита от уже несогласованных данных: остаток не может превышать максимум шахты.
        var outcome = MineGathering.Apply(10, 1300, MineMaxAmount, "platinum", null);

        Assert.Equal(10, outcome.Gathered);
        Assert.Equal(MineMaxAmount, outcome.RemainingAfter);
        Assert.False(outcome.Respawned);
    }

    [Theory]
    [InlineData(100, 10, 110)]
    [InlineData(15, 10, 16)]
    [InlineData(1, 0, 1)]
    [InlineData(int.MaxValue, 10, int.MaxValue)]
    public void BonusAward_KeepsIntegerTruncation_AndClampsOverflow(int amount, int bonusPercent, int expected)
    {
        Assert.Equal(expected, MineGathering.BonusAward(amount, bonusPercent));
    }

    [Theory]
    [InlineData(0, 110, 110)]
    [InlineData(int.MaxValue - 5, 10, int.MaxValue)]
    [InlineData(int.MaxValue, 100, int.MaxValue)]
    public void AddClamped_SaturatesAtIntMax(int current, int delta, int expected)
    {
        Assert.Equal(expected, MineGathering.AddClamped(current, delta));
    }

    [Fact]
    public void RespawnMine_ReplacesMineWithNewIdAndFullAmount()
    {
        var city = new City { Id = 1, Level = 1 };
        var oldMine = new Mine
        {
            Id = "mine-old",
            Type = "spirit",
            Amount = 0,
            MaxAmount = MineMaxAmount,
            LocalX = 0.9f,
            LocalZ = 0.9f
        };
        city.Mines.Add(oldMine);

        var newMine = GameController.RespawnMine(city, oldMine);

        Assert.Single(city.Mines);
        Assert.Same(newMine, city.Mines[0]);
        Assert.NotEqual(oldMine.Id, newMine.Id);
        Assert.False(string.IsNullOrEmpty(newMine.Id));
        Assert.Equal("spirit", newMine.Type);
        Assert.Equal(MineMaxAmount, newMine.Amount);
        Assert.Equal(MineMaxAmount, newMine.MaxAmount);
        Assert.InRange(newMine.LocalX, 0f, 1f);
        Assert.InRange(newMine.LocalZ, 0f, 1f);

        // Новая шахта не появляется в центре города (CENTER_RADIUS = 0.15).
        float dx = newMine.LocalX - 0.5f;
        float dz = newMine.LocalZ - 0.5f;
        Assert.True(
            MathF.Sqrt(dx * dx + dz * dz) >= 0.15f,
            $"Новая шахта слишком близко к центру: {newMine.LocalX};{newMine.LocalZ}");
    }

    [Fact]
    public void BuildGatherResponse_AfterRespawn_ReportsZeroRemainingAndNewMineId()
    {
        var city = new City { Id = 1, Level = 1 };
        var mine = new Mine { Id = "mine-1", Type = "platinum", Amount = 100, MaxAmount = MineMaxAmount };
        city.Mines.Add(mine);

        var outcome = MineGathering.Apply(1000, mine.Amount, mine.MaxAmount, mine.Type, "defense");
        Assert.True(outcome.Respawned, "Остаток 100 при запросе 1000 должен выработать шахту");

        mine.Amount = outcome.RemainingAfter;
        var newMine = GameController.RespawnMine(city, mine);

        var body = JsonOf(GameController.BuildGatherResponse(
            outcome, mine.Type, newMine, platinum: 1234, spiritEnergy: 42));

        Assert.True(body.GetProperty("success").GetBoolean());
        Assert.Equal(100, body.GetProperty("gathered").GetInt32());
        Assert.Equal("platinum", body.GetProperty("resourceType").GetString());
        Assert.Equal(0, body.GetProperty("remaining").GetInt32());
        Assert.True(body.GetProperty("respawned").GetBoolean());
        Assert.Equal(newMine.Id, body.GetProperty("newMineId").GetString());
        Assert.NotEqual(mine.Id, body.GetProperty("newMineId").GetString());
        Assert.Equal(MineMaxAmount, body.GetProperty("newMineAmount").GetInt32());
        Assert.Equal(1234, body.GetProperty("playerResources").GetProperty("platinum").GetInt32());
        Assert.Equal(42, body.GetProperty("playerResources").GetProperty("spiritEnergy").GetInt32());
    }

    [Fact]
    public void BuildGatherResponse_WithoutRespawn_ReportsRemainderAndNoNewMine()
    {
        var outcome = MineGathering.Apply(100, 1000, MineMaxAmount, "platinum", null);

        var body = JsonOf(GameController.BuildGatherResponse(outcome, "platinum", null, 100, 0));

        Assert.Equal(100, body.GetProperty("gathered").GetInt32());
        Assert.Equal(900, body.GetProperty("remaining").GetInt32());
        Assert.False(body.GetProperty("respawned").GetBoolean());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("newMineId").ValueKind);
        Assert.Equal(JsonValueKind.Null, body.GetProperty("newMineAmount").ValueKind);
    }

    private static JsonElement JsonOf(object value) =>
        JsonDocument.Parse(JsonSerializer.Serialize(value)).RootElement.Clone();
}
