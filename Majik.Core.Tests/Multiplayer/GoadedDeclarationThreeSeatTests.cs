using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Players.Agents;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class GoadedDeclarationThreeSeatTests
{
    [Fact]
    [ThreeSeatProof("Kang, Suspicious Captain", 1, OpponentWordings.AnOpponent)]
    public async Task KangCanGoadTheThirdSeatsCreatureAndRewardItsAttack()
    {
        var deck = new TestSeat(Deck: ["Forest", "Forest", "Forest", "Forest"]);
        using var game = new TestGame(deck, deck, deck);
        var ally = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var other = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var chosen = (Permanent)game.Place(game.Carol, "Grizzly Bears");
        var script = game.Script(game.Alice);
        script.QueueTargets([chosen]);

        var captain = (Permanent)await game.EnterAsync(game.Alice, "Kang, Suspicious Captain");
        await game.ResolveAsync();

        var offer = Assert.Single(script.TargetRequestsSeen);
        Assert.Equal(2, offer.LegalCandidates.Count);
        Assert.Contains(other, offer.LegalCandidates);
        Assert.Contains(chosen, offer.LegalCandidates);
        Assert.True(game.Game.IsGoadedBy(game.Alice, captain));
        Assert.True(game.Game.IsGoadedBy(game.Alice, chosen));
        Assert.False(game.Game.IsGoadedBy(game.Alice, other));

        chosen.ClearSummoningSickness();
        game.Script(game.Carol).QueueAttackers(new CombatPlan([new(chosen, game.Bob)]));
        script.QueueTargets([ally]);

        await game.RunTurnAsync(game.Carol);

        Assert.Equal(1, ally.Counters.Count(CounterType.PlusOnePlusOne));
    }
}
