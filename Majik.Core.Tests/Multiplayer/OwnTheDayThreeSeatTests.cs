using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Game.Offering;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class OwnTheDayThreeSeatTests
{
    private const string OwnTheDay = "Own the Day";

    [Fact]
    [ThreeSeatProof(OwnTheDay, 1, OpponentWordings.EachOpponent)]
    public async Task OpponentsAttackedInDifferentCombatsBothDiscountTheNextSpell()
    {
        var deck = new TestSeat(Deck: ["Forest", "Forest", "Forest", "Forest"]);
        using var game = new TestGame(deck, deck, deck);
        var alice = game.Alice;
        var first = game.Place(alice, OwnTheDay, ZoneType.Hand);
        var second = game.Place(alice, OwnTheDay, ZoneType.Hand);
        var attacker = (Permanent)game.Place(alice, "Grizzly Bears");
        var lands = Enumerable.Range(0, 9).Select(_ => (Land)game.Place(alice, "Mountain")).ToArray();
        game.Script(alice).QueueAttackers(new CombatPlan([new(attacker, game.Bob)]));
        game.Script(alice).QueueAttackers(new CombatPlan([new(attacker, game.Carol)]));
        game.Script(alice).QueueAttackers(new CombatPlan([new(attacker, game.Bob)]));
        var prices = new List<string>();
        game.Services.EventBus.Subscribe<StepStartedEvent>(e =>
        {
            if (e.StepType != StepStateType.PostCombatMain || prices.Count == 2) return;
            var spell = prices.Count == 0 ? first : second;
            game.Script(alice).QueuePriorityAt(e.StepType, context =>
            {
                var option = Assert.Single(CastOptions.Candidates(alice, context), option => option.Card == spell);
                prices.Add(option.ManaCost.ToBraceString());
                return new PriorityAction.CastSpell(spell, []);
            });
        });

        await game.RunTurnAsync(alice);

        Assert.Equal(["{3}{R}{R}", "{2}{R}{R}"], prices);
        Assert.All(lands, land => Assert.True(land.IsTapped));
        Assert.Equal(ZoneType.Graveyard, first.Zone);
        Assert.Equal(ZoneType.Graveyard, second.Zone);
        Assert.Equal(16, game.Bob.LifeTotal);
        Assert.Equal(18, game.Carol.LifeTotal);
    }
}
