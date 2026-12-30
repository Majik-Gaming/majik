using Majik.Core.CardData;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class LifeGainReplacementThreeSeatTests
{
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [ThreeSeatCase("Erebos, God of the Dead", 3, OpponentWordings.AnOpponent, 0)]
    [ThreeSeatCase("Knight of Dusk's Shadow", 2, OpponentWordings.AnOpponent, 0)]
    [ThreeSeatCase("Plague Drone", 2, OpponentWordings.AnOpponent, -3)]
    [ThreeSeatCase("Tainted Remedy", 1, OpponentWordings.AnOpponent, -3)]
    public void EachOpponentIsAffectedWhenThatSeatWouldGain(string name, int opponentDelta)
    {
        using var game = new TestGame(carol: new());
        game.Place(game.Alice, name);
        var prior = game.Players.Select(player => player.LifeTotal).ToArray();

        foreach (var player in game.Players) player.GainLife(3);

        Assert.Equal(new[] { prior[0] + 3, prior[1] + opponentDelta, prior[2] + opponentDelta },
            game.Players.Select(player => player.LifeTotal));
    }
}
