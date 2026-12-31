using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class DamageShieldThreeSeatTests
{
    [Fact]
    [ThreeSeatProof("Kitsune Palliator", 1, OpponentWordings.EachPlayer)]
    public async Task EachCreatureAndPlayerHasItsOwnPool()
    {
        using var game = new TestGame(carol: new());
        var palliator = (Permanent)game.Place(game.Alice, "Kitsune Palliator");
        var bear = game.Place(game.Bob, "Grizzly Bears");
        var source = game.Place(game.Carol!, "Hill Giant");
        palliator.ClearSummoningSickness();

        Assert.True(await game.ActivateAsync(game.Alice, palliator.Abilities.OfType<ActivatedAbility>().Single()));
        await game.ResolveAsync();

        using var scope = game.Game.EnterScope();
        foreach (var recipient in new object[] { palliator, bear, source, game.Alice, game.Bob, game.Carol! })
        {
            Assert.Equal(0, DamageFunnel.Deal(recipient, 1, source));
            Assert.Equal(1, DamageFunnel.Deal(recipient, 1, source));
        }
    }
}
