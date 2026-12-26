using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Players.Agents;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class CountedTargetThreeSeatTests
{
    [Fact]
    [ThreeSeatProof("Martok, Hero of the Empire", 1, OpponentWordings.AnOpponent)]
    public async Task MartokCountsEachAttackedPlayerOnce()
    {
        var deck = new TestSeat(Deck: ["Forest", "Forest", "Forest", "Forest"]);
        using var game = new TestGame(deck, deck, deck);
        game.Place(game.Alice, "Martok, Hero of the Empire");
        var attackers = Enumerable.Range(0, 3).Select(_ => (Creature)game.Place(game.Alice, "Grizzly Bears")).ToArray();
        foreach (var creature in attackers) creature.ClearSummoningSickness();
        var script = game.Script(game.Alice);
        script.QueueAttackers(new CombatPlan(
            [new(attackers[0], game.Bob), new(attackers[1], game.Bob), new(attackers[2], game.Carol)]));
        script.QueueTargets([attackers[0], attackers[2]]);

        await game.PlayOnAsync(game.Alice, turn: 2, lastTurn: 2);

        Assert.Equal(2, Assert.Single(script.TargetRequestsSeen).MaxTargets);
        Assert.Equal(new[] { 1, 0, 1 }, attackers.Select(creature => creature.Counters.Count(CounterType.PlusOnePlusOne)));
    }
}
