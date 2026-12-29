using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class OpponentGraveyardThreeSeatTests
{
    [Fact]
    [ThreeSeatProof("Jace's Phantasm", 2, OpponentWordings.AnOpponent)]
    public void ThePhantasmGrowsForEitherOpponentsTenthCard() =>
        Play("Jace's Phantasm", 10, (1, 1, false), (5, 5, false));

    [Fact]
    [ThreeSeatProof("Nimana Skitter-Sneak", 1, OpponentWordings.AnOpponent)]
    public void TheSkitterSneakGainsPowerAndMenaceForEitherOpponentsEighthCard() =>
        Play("Nimana Skitter-Sneak", 8, (3, 4, false), (4, 4, true));

    private static void Play(string name, int threshold, (int, int, bool) below, (int, int, bool) at)
    {
        using var game = new TestGame(carol: new());
        using var scope = game.Game.EnterScope();
        var creature = (Permanent)game.Place(game.Alice, name);
        for (var i = 0; i < threshold; i++) game.Place(game.Alice, "Forest", ZoneType.Graveyard);
        for (var i = 1; i < threshold; i++)
        {
            game.Place(game.Bob, "Forest", ZoneType.Graveyard);
            game.Place(game.Carol, "Forest", ZoneType.Graveyard);
        }
        Assert.Equal(below, Read());

        CrossThreshold(game.Carol);
        CrossThreshold(game.Bob);

        (int, int, bool) Read() =>
            (creature.GetEffectivePower(), creature.GetEffectiveToughness(), creature.HasEffectiveKeyword("Menace"));

        void CrossThreshold(Player opponent)
        {
            var card = game.Place(opponent, "Forest", ZoneType.Graveyard);
            Assert.Equal(at, Read());
            game.Services.Zones.MoveCard(card, ZoneType.Graveyard, ZoneType.Exile, opponent);
            Assert.Equal(below, Read());
        }
    }
}
