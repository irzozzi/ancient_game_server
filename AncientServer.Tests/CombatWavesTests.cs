using AncientServer.Services.Combat;
namespace AncientServer.Tests;
public sealed class CombatWavesTests
{
    private static CombatFighter Fighter(CombatSide side,string id,decimal attack,decimal hp) => new(side,1,id,new(attack,60,0,0,0,0,hp,hp));
    [Fact]
    public void WavesCarryHealth_AndRequireWinningEveryWave()
    {
        var attacker=Fighter(CombatSide.Attacker,"a",10,100);
        var first=Fighter(CombatSide.Defender,"d1",1,10);
        var second=Fighter(CombatSide.Defender,"d2",200,1000);
        var result=CombatWaves.Run(new[]{attacker},new[]{new[]{first},new[]{second}},1,false);
        Assert.Equal(CombatOutcome.DefenderWin,result.Outcome);
        Assert.Equal(0,result.FinalStateOf(CombatSide.Defender,1,1).Health);
        Assert.True(result.FinalStateOf(CombatSide.Defender,1,2).Health>0);
        Assert.Contains(result.Events,x=>x.Wave==2);
        Assert.Equal(0,result.FinalStateOf(CombatSide.Attacker,1).Health);
    }
    [Fact]
    public void WinningEveryWaveIsDeterministic_AndUnusedWavesStayUntouchedAfterDefeat()
    {
        var attacker=Fighter(CombatSide.Attacker,"a",200,1000);
        var waves=new[]{new[]{Fighter(CombatSide.Defender,"d1",1,10)},new[]{Fighter(CombatSide.Defender,"d2",1,10)}};
        var one=CombatWaves.Run(new[]{attacker},waves,8,true);
        Assert.Equal(CombatOutcome.AttackerWin,one.Outcome);
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(one),System.Text.Json.JsonSerializer.Serialize(CombatWaves.Run(new[]{attacker},waves,8,true)));
        var lost=CombatWaves.Run(new[]{Fighter(CombatSide.Attacker,"weak",0,1)},waves,1,false);
        Assert.Equal(10,lost.FinalStateOf(CombatSide.Defender,1,2).Health);
    }
}
