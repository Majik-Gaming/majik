using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Random;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class CoinFlipThreeSeatTests
{
    [Fact]
    [ThreeSeatProof("Volatile Rig", 4, OpponentWordings.EachPlayer)]
    public async Task RigDamagesEveryCreatureAndEveryPlayerWhenItsDeathFlipLoses()
    {
        const int seed = 705;
        using var game = new TestGame(carol: new(), seed: seed);
        var rig = game.Place(game.Alice, "Volatile Rig");
        var creatures = game.Players.Select(player => (Permanent)game.Place(player, "Siege Mastodon")).ToArray();
        var shock = game.Place(game.Carol, "Shock", ZoneType.Hand);
        game.SetTurn(game.Carol);
        game.AddMana(game.Carol, "R");
        var random = new GameRandom(seed);
        for (var flip = 0; flip < 2; flip++)
            game.Script(game.Alice).QueueMode((int)(random.FlipCoin() ? CoinFace.Tails : CoinFace.Heads));

        Assert.True(await game.CastAsync(game.Carol, shock, rig));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, rig.Zone);
        Assert.All(game.Players, player => Assert.Equal(16, player.LifeTotal));
        Assert.All(creatures, creature => Assert.Equal(4, creature.MarkedDamage));
    }

    [Fact]
    [ThreeSeatProof("Winter Sky", 1, OpponentWordings.EachPlayer)]
    public async Task WinterSkyDamagesOrDrawsForAllThreeSeats()
    {
        Assert.NotEqual(await Play(CoinFace.Heads), await Play(CoinFace.Tails));

        static async Task<bool> Play(CoinFace side)
        {
            using var game = new TestGame(carol: new(), seed: 705);
            var creatures = game.Players.Select(player => (Permanent)game.Place(player, "Grizzly Bears")).ToArray();
            var draws = game.Players.Select(player => game.Place(player, "Forest", ZoneType.Library)).ToArray();
            var spell = game.Place(game.Alice, "Winter Sky", ZoneType.Hand);
            game.SetTurn(game.Alice);
            game.AddMana(game.Alice, "R");
            game.Script(game.Alice).QueueMode((int)side);
            var flips = game.Record<CoinFlippedEvent>();

            Assert.True(await game.CastAsync(game.Alice, spell));
            await game.ResolveAsync();

            var flip = Assert.Single(flips);
            Assert.Same(game.Alice, flip.Flipper);
            Assert.Equal(side, flip.Call);
            var won = Assert.IsType<bool>(flip.Won);
            Assert.All(game.Players, player => Assert.Equal(won ? 19 : 20, player.LifeTotal));
            Assert.All(creatures, creature => Assert.Equal(won ? 1 : 0, creature.MarkedDamage));
            Assert.All(draws, card => Assert.Equal(won ? ZoneType.Library : ZoneType.Hand, card.Zone));
            return won;
        }
    }
}
