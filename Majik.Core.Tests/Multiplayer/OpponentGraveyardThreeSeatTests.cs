using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Effects;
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
        Play("Jace's Phantasm", 10, Stats, (1, 1, false), (5, 5, false));

    [Fact]
    [ThreeSeatProof("Nimana Skitter-Sneak", 1, OpponentWordings.AnOpponent)]
    public void TheSkitterSneakGainsPowerAndMenaceForEitherOpponentsEighthCard() =>
        Play("Nimana Skitter-Sneak", 8, Stats, (3, 4, false), (4, 4, true));

    [Fact]
    [ThreeSeatProof("Expedition Lookout", 2, OpponentWordings.AnOpponent)]
    public void TheLookoutCanAttackUnblockedForEitherOpponentsEighthCard() =>
        Play("Expedition Lookout", 8, creature => (BlockLegality.DefenderStopsAttack(creature),
            creature.ActiveEffects!.HasRestriction(creature, CombatRestriction.CannotBeBlocked)),
            (true, false), (false, true));

    private static (int, int, bool) Stats(Permanent creature) =>
        (creature.GetEffectivePower(), creature.GetEffectiveToughness(), creature.HasEffectiveKeyword("Menace"));

    private static void Play<T>(string name, int threshold, Func<Permanent, T> read, T below, T at)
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
        Assert.Equal(below, read(creature));

        CrossThreshold(game.Carol);
        CrossThreshold(game.Bob);

        void CrossThreshold(Player opponent)
        {
            var card = game.Place(opponent, "Forest", ZoneType.Graveyard);
            Assert.Equal(at, read(creature));
            game.Services.Zones.MoveCard(card, ZoneType.Graveyard, ZoneType.Exile, opponent);
            Assert.Equal(below, read(creature));
        }
    }
}
