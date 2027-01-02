using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SwitchPowerAndToughnessInAGameTests
{
    [Theory]
    [InlineData(2, true, false)]
    [InlineData(4, true, true)]
    [InlineData(2, false, false)]
    [InlineData(4, false, true)]
    public async Task EntwineKeepsEachTargetsOwnSlot(int seats, bool same, bool losesShrinkTarget)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        game.SetTurn(you);
        var reflection = game.Place(you, "Twisted Reflection", ZoneType.Hand);
        var shrink = (Permanent)game.Place(game.Bob, "Horned Turtle");
        var swap = same ? shrink : (Permanent)game.Place(game.Players[^1], "Storm Crow");
        game.AddMana(you, "1UB");
        game.Script(you).QueueModes([1, 0]);
        game.Script(you).QueueTargets([shrink]);
        game.Script(you).QueueTargets([swap]);
        var option = OptionalCastPriceInAGameTests.PaidWay(game, reflection);
        Assert.True(await game.ActAsync(you, OptionalCastPriceInAGameTests.Action(option)));
        Assert.Equal(2, game.Script(you).TargetRequestsSeen.Count);
        Assert.True(you.ManaPool.IsEmpty);
        if (losesShrinkTarget) ScenarioKit.Leave(game, shrink, ZoneType.Exile);
        await game.ResolveAsync();

        if (!same) Assert.Equal((2, 1), Pair(swap));
        if (losesShrinkTarget) Assert.Equal(ZoneType.Exile, shrink.Zone);
        else if (same) Assert.Equal(ZoneType.Graveyard, shrink.Zone);
        else Assert.Equal((-5, 4), Pair(shrink));
    }
}
