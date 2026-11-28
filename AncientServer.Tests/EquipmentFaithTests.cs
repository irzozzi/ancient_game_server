using AncientServer.Models;
using AncientServer.Services;
using Microsoft.EntityFrameworkCore;
namespace AncientServer.Tests;

[Collection(PostgresFixture.CollectionName)]
public sealed class EquipmentFaithTests(PostgresFixture fixture) : IAsyncLifetime
{
    private readonly Clock _clock = new();
    private string _hero = "";
    private sealed class Clock : TimeProvider
    {
        public DateTime Now = new(2026,11,28,12,0,0,DateTimeKind.Utc);
        public override DateTimeOffset GetUtcNow() => new(Now);
    }
    public async Task InitializeAsync()
    {
        await fixture.ResetAsync();
        await using var db = fixture.CreateContext();
        Assert.Equal("OK", (await EstateProvisioning.ProvisionAsync(db,TestSeed.PlayerId,"init",_clock)).Code);
        var estate = await db.Estates.SingleAsync();
        db.Add(new Room { EstateId=estate.Id,SlotId="forge-1",Kind="forge",Level=5,CreatedAtUtc=_clock.Now });
        var t=HeroContent.Templates.First();
        var hero=PlayerHeroOwnership.Create(db,TestSeed.PlayerId,t.Id,t.Version,1,_clock.Now).Hero!;
        _hero=hero.Id;
        await db.SaveChangesAsync();
    }
    public Task DisposeAsync()=>Task.CompletedTask;
    private async Task<EstateReply> Cmd(string action,string id,string target="",string value="")
    {
        await using var db=fixture.CreateContext();
        return await EstateCommands.ExecuteAsync(db,TestSeed.PlayerId,action,new(id,target,value),_clock);
    }
    [PostgresFact]
    public async Task CraftEquipAndReplace_AreOwnerChecked_AndRetryDoesNotChargeTwice()
    {
        Assert.Equal("OK",(await Cmd("forge-craft","craft",value:"weapon")).Code);
        Assert.True((await Cmd("forge-craft","craft",value:"weapon")).Replayed);
        string item;
        await using(var db=fixture.CreateContext())
        {
            item=(await db.Set<EquipmentItem>().SingleAsync()).Id;
            Assert.Equal(1000,(await db.Players.SingleAsync()).Platinum);
        }
        Assert.Equal("NOT_FOUND",(await Cmd("equipment-equip","foreign",item,"unknown-hero")).Code);
        Assert.Equal("OK",(await Cmd("equipment-equip","equip",item,_hero)).Code);
        Assert.Equal("OK",(await Cmd("forge-craft","craft2",value:"weapon")).Code);
        string second;
        await using(var db=fixture.CreateContext()) second=(await db.Set<EquipmentItem>().SingleAsync(x=>x.Id!=item)).Id;
        Assert.Equal("OK",(await Cmd("equipment-equip","replace",second,_hero)).Code);
        await using var check=fixture.CreateContext();
        Assert.Single(await check.Set<EquipmentItem>().Where(x=>x.HeroId==_hero).ToListAsync());
        Assert.Null((await check.Set<EquipmentItem>().SingleAsync(x=>x.Id==item)).HeroId);
    }
    [PostgresFact]
    public async Task FaithOfflineCap_ClaimReplay_AndBlessingHaveRealEffects()
    {
        await Cmd("faith-claim","initial");
        _clock.Now=_clock.Now.AddHours(2000);
        Assert.Equal("OK",(await Cmd("faith-claim","claim")).Code);
        Assert.True((await Cmd("faith-claim","claim")).Replayed);
        Assert.Equal("OK",(await Cmd("faith-bless","bless",_hero,"0")).Code);
        Assert.True((await Cmd("faith-bless","bless",_hero,"0")).Replayed);
        Assert.Equal("LEVEL_MISMATCH",(await Cmd("faith-bless","stale",_hero,"0")).Code);
        await using var check=fixture.CreateContext();
        Assert.Equal(900,(await check.Set<FaithProgress>().SingleAsync()).Followers);
        var stats=HeroStatsCalculator.Calculate(HeroClass.Warrior,HeroRarity.Green,1,1);
        var boosted=await HeroEquipmentBonuses.ApplyAsync(check,TestSeed.PlayerId,_hero,stats,default);
        Assert.Equal(stats.Health*1.01m,boosted.Health);
    }
}
