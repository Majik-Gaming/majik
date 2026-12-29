using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class StaticClauseThreeSeatTests
{
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [ThreeSeatCase("Azorius Skyguard", 2, OpponentWordings.AnOpponent)]
    [ThreeSeatCase("Cumber Stone", 1, OpponentWordings.AnOpponent)]
    [ThreeSeatCase("Dampening Pulse", 1, OpponentWordings.AnOpponent)]
    [ThreeSeatCase("Haunter of Nightveil", 1, OpponentWordings.AnOpponent)]
    public void TheReductionFollowsTheControllersOpponents(string name)
    {
        using var game = new TestGame(carol: new());
        var mine = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var first = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var second = (Permanent)game.Place(game.Carol, "Grizzly Bears");
        var source = (Permanent)game.Place(game.Alice, name);
        Assert.Equal((2, 1, 1), Sizes());

        game.Services.Effects.Register(ControlEffects.Gain(source, game.Bob));
        Assert.Equal((1, 2, 1), Sizes());
        game.Leave(source, ZoneType.Exile);
        Assert.Equal((2, 2, 2), Sizes());
        Assert.All(new[] { mine, first, second }, bear => Assert.Equal(2, bear.GetEffectiveToughness()));

        (int, int, int) Sizes() => (mine.GetEffectivePower(), first.GetEffectivePower(), second.GetEffectivePower());
    }

    [Fact]
    [ThreeSeatProof("Shao Jun", 2, OpponentWordings.EachOpponent)]
    public async Task RopeDartReachesBothOpponentsAfterTwoArtifactsTap()
    {
        using var game = new TestGame(carol: new());
        game.SetTurn(game.Alice);
        var source = game.Place(game.Alice, "Shao Jun");
        var first = (Permanent)game.Place(game.Alice, "Sol Ring");
        var second = (Permanent)game.Place(game.Alice, "Mind Stone");
        var third = (Permanent)game.Place(game.Carol, "Sol Ring");
        var dart = Assert.Single(source.Abilities.OfType<IActivatedAbility>());
        Assert.True(await game.ActivateAsync(game.Alice, dart));
        await game.ResolveAsync();

        Assert.True(first.IsTapped);
        Assert.True(second.IsTapped);
        Assert.False(third.IsTapped);
        Assert.Equal(20, game.Alice.LifeTotal);
        Assert.Equal(19, game.Bob.LifeTotal);
        Assert.Equal(19, game.Carol.LifeTotal);
    }
}
