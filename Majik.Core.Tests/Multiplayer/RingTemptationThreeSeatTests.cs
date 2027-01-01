using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class RingTemptationThreeSeatTests
{
    [Fact]
    [ThreeSeatProof("The Black Breath", 1, OpponentWordings.AnOpponent)]
    public async Task TheBlackBreathShrinksBothOpponentsCreaturesBeforeTempting()
    {
        using var game = new TestGame(carol: new());
        var caster = game.Carol;
        var creatures = game.Players.Select(player => (Permanent)game.Place(player, "Grizzly Bears")).ToArray();
        var spell = game.Place(caster, "The Black Breath", ZoneType.Hand);
        game.SetTurn(caster);
        game.AddMana(caster, "2B");
        int[]? powersWhenTempted = null;
        game.Services.EventBus.Subscribe<RingTemptedEvent>(_ =>
            powersWhenTempted = creatures.Select(creature => creature.GetEffectivePower()).ToArray());

        Assert.True(await game.CastAsync(caster, spell));
        await game.ResolveAsync();

        Assert.NotNull(powersWhenTempted);
        Assert.Equal([1, 1, 2], powersWhenTempted);
        Assert.Same(creatures[2], caster.Ring?.RingBearer);
        Assert.All(game.Players.Take(2), opponent => Assert.Null(opponent.Ring));
    }

    [Fact]
    [ThreeSeatProof("Fiery Inscription", 2, OpponentWordings.EachOpponent)]
    public async Task FieryInscriptionHitsBothOpponentsWhenItsControllerCasts()
    {
        using var game = new TestGame(carol: new());
        var caster = game.Carol;
        game.Place(caster, "Fiery Inscription");
        var spell = game.Place(caster, "Lightning Bolt", ZoneType.Hand);
        var target = game.Place(caster, "Grizzly Bears");
        game.SetTurn(caster);
        game.AddMana(caster, "R");

        Assert.True(await game.CastAsync(caster, spell, target));
        await game.ResolveAsync();

        Assert.Equal(20, caster.LifeTotal);
        Assert.All(game.Players.Take(2), opponent => Assert.Equal(18, opponent.LifeTotal));
    }
}
