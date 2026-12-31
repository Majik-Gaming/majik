using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class DamageRedirectionThreeSeatTests
{
    [Fact]
    [ThreeSeatProof("Soltari Guerrillas", 2, OpponentWordings.AnOpponent)]
    public async Task DamageToEitherOpponentCanGoToTheThirdSeatsCreature()
    {
        foreach (var thirdSeat in new[] { false, true })
        {
            using var game = new TestGame(carol: new());
            using var scope = game.Game.EnterScope();
            var source = (Permanent)game.Place(game.Alice, "Soltari Guerrillas");
            var defender = thirdSeat ? game.Carol : game.Bob;
            var other = thirdSeat ? game.Bob : game.Carol;
            var destination = (Permanent)game.Place(other, "Wall of Stone");
            LiveAttack.Declare(game.Alice, defender, source);
            LiveAttack.NoBlocks(game.Alice);
            Assert.True(await game.ActivateAsync(game.Alice, source.Abilities.OfType<ActivatedAbility>().Single(), destination));
            await game.ResolveAsync();

            Assert.Equal((2, defender), DamageFunnel.DealWithResult(defender, 2, source));
            Assert.Equal((3, destination), DamageFunnel.DealWithResult(defender, 3, source, combat: true));
            Assert.Equal((18, 20, 3), (defender.LifeTotal, other.LifeTotal, destination.MarkedDamage));
        }
    }
}
