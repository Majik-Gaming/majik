using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Players.Agents;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class UpToGoadThreeSeatTests
{
    [Fact]
    [ThreeSeatProof("Galvanizing Tenor", 2, OpponentWordings.AnOpponent)]
    public async Task ThreeAttackersAtTwoOpponentsGiveTwoGoadTargets()
    {
        var deck = new TestSeat(Deck: ["Forest", "Forest", "Forest", "Forest"]);
        using var game = new TestGame(deck, deck, deck);
        var tenor = (Permanent)game.Place(game.Alice, "Galvanizing Tenor");
        var attackers = Enumerable.Range(0, 2).Select(_ => (Permanent)game.Place(game.Alice, "Grizzly Bears")).ToArray();
        var bear = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var giant = (Permanent)game.Place(game.Carol, "Hill Giant");
        var spare = (Permanent)game.Place(game.Carol, "Grizzly Bears");
        foreach (var attacker in attackers.Append(tenor)) attacker.ClearSummoningSickness();
        var script = game.Script(game.Alice);
        script.QueueAttackers(new CombatPlan([new(tenor, game.Bob), new(attackers[0], game.Bob), new(attackers[1], game.Carol)]));
        script.QueueTargets([bear, giant]);

        await game.PlayOnAsync(game.Alice, turn: 2, lastTurn: 2);

        Assert.Equal(2, Assert.Single(script.TargetRequestsSeen).MaxTargets);
        Assert.True(game.Game.IsGoadedBy(game.Alice, bear));
        Assert.True(game.Game.IsGoadedBy(game.Alice, giant));
        Assert.False(game.Game.IsGoadedBy(game.Alice, spare));
    }
}
