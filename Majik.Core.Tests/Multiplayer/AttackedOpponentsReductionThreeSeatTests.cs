using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Game.Offering;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class AttackedOpponentsReductionThreeSeatTests
{
    private const string FastForward = "Fast Forward";

    [Fact]
    [ThreeSeatProof(FastForward, 1, OpponentWordings.EachOpponent)]
    [ThreeSeatProof(FastForward, 2, OpponentWordings.AnOpponent)]
    public async Task FastForwardDiscountsBothOpponentsAndGoadsBothSides()
    {
        var deck = new TestSeat(Deck: ["Forest", "Forest", "Forest", "Forest"]);
        using var game = new TestGame(deck, deck, deck);
        var alice = game.Alice;
        var bob = game.Bob;
        var carol = game.Carol;
        var spell = game.Place(alice, FastForward, ZoneType.Hand);
        var first = (Permanent)game.Place(alice, "Grizzly Bears");
        var second = (Permanent)game.Place(alice, "Grizzly Bears");
        var bobs = (Permanent)game.Place(bob, "Grizzly Bears");
        var carols = (Permanent)game.Place(carol, "Grizzly Bears");
        var lands = new[] { (Land)game.Place(alice, "Mountain"), (Land)game.Place(alice, "Wastes"), (Land)game.Place(alice, "Wastes") };
        game.Script(alice).QueueAttackers(new CombatPlan([new(first, bob), new(second, carol)]));
        game.Script(alice).QueuePriorityAt(StepStateType.PostCombatMain, context =>
        {
            var offer = Assert.Single(CastOptions.Candidates(alice, context), option => option.Card == spell);
            Assert.Equal("{2}{R}", offer.ManaCost.ToBraceString());
            return new PriorityAction.CastSpell(spell, []);
        });

        await game.RunTurnAsync(alice);

        Assert.Equal(ZoneType.Graveyard, spell.Zone);
        Assert.All(lands, land => Assert.True(land.IsTapped));
        Assert.Null(game.Game.GoaderIdsInTurnOrder(first));
        Assert.Equal([alice.Id], game.Game.GoaderIdsInTurnOrder(bobs));
        Assert.Equal([alice.Id], game.Game.GoaderIdsInTurnOrder(carols));
    }
}
