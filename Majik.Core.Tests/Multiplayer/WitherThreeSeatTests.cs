using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Services;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class WitherThreeSeatTests
{
    [Fact]
    [ThreeSeatProof("Kulrath Knight", 3, OpponentWordings.AnOpponent)]
    public void KulrathKnightRestrictsBothOpponentsAndExemptsItsController()
    {
        using var game = new TestGame(carol: new());
        game.Place(game.Carol, "Kulrath Knight");
        foreach (var player in game.Players)
        {
            var marked = (Permanent)game.Place(player, "Grizzly Bears");
            var untouched = (Permanent)game.Place(player, "Grizzly Bears");
            CountersService.Add(marked, CounterType.PlusOnePlusOne, 1);

            Assert.Equal(player != game.Carol, game.Services.Effects.HasRestriction(marked, CombatRestriction.CannotAttack));
            Assert.Equal(player != game.Carol, game.Services.Effects.HasRestriction(marked, CombatRestriction.CannotBlock));
            Assert.False(game.Services.Effects.HasRestriction(untouched, CombatRestriction.CannotAttack));
            Assert.False(game.Services.Effects.HasRestriction(untouched, CombatRestriction.CannotBlock));
        }
    }
}
