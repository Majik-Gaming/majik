using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class ReleasedCreatureTriggersThreeSeatTests
{
    // CR 102.2, 603.6a: a creature entering for the controller triggers damage to both opposing seats.
    [Fact]
    [ThreeSeatProof("Agate Instigator", 2, OpponentWordings.EachOpponent)]
    public async Task AnotherControlledCreatureDamagesBothOpponents()
    {
        using var game = new TestGame(carol: new());
        var controller = game.Carol;
        game.Enter(controller, "Agate Instigator");
        game.Enter(game.Alice, "Grizzly Bears");
        await game.ResolveAsync();
        Assert.Equal(new[] { 20, 20, 20 }, game.Players.Select(seat => seat.LifeTotal));

        game.Enter(controller, "Grizzly Bears");
        await game.ResolveAsync();
        Assert.Equal(new[] { 19, 19, 20 }, game.Players.Select(seat => seat.LifeTotal));
    }

    // CR 102.2, 508.1m, 611.3a: an artifact creature attacks one opponent and its granted trigger reaches both.
    [Fact]
    [ThreeSeatProof("Bio-Asset Allocator", 1, OpponentWordings.EachOpponent)]
    public async Task AGrantedAttackTriggerDrainsBothOpponents()
    {
        using var game = new TestGame(carol: new(Deck: ["Forest", "Forest"]));
        var controller = game.Carol;
        game.Place(controller, "Bio-Asset Allocator");
        var attacker = (Permanent)game.Place(controller, "Ornithopter");
        attacker.ClearSummoningSickness();
        game.Script(controller).QueueAttackers(new CombatPlan([new(attacker, game.Bob)]));

        await game.RunTurnAsync(controller);

        Assert.Equal(new[] { 19, 19, 21 }, game.Players.Select(seat => seat.LifeTotal));
    }

    // CR 102.2, 601.2i, 603.2: either opponent's noncreature spell can trigger it.
    [Fact]
    [ThreeSeatProof("Steelburr Champion", 3, OpponentWordings.AnOpponent)]
    public async Task AnOpponentsNoncreatureSpellAddsOneCounter()
    {
        using var game = new TestGame(carol: new());
        var controller = game.Carol;
        var champion = (Permanent)game.Place(controller, "Steelburr Champion");
        var counters = 0;
        foreach (var caster in new[] { controller, game.Alice, game.Bob })
        {
            game.SetTurn(caster);
            var spell = game.Place(caster, "Mishra's Bauble", ZoneType.Hand);
            Assert.True(await game.CastAsync(caster, spell));
            await game.ResolveAsync();
            if (caster != controller) counters++;
            Assert.Equal(counters, champion.Counters.Count(CounterType.PlusOnePlusOne));
        }
    }
}
