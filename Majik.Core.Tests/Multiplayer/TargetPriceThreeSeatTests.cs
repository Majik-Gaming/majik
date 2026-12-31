using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class TargetPriceThreeSeatTests
{
    [Theory]
    [InlineData("Boreal Elemental", "2G")]
    [InlineData("Charix, the Raging Isle", "2G")]
    [InlineData("Elderwood Scion", "2G")]
    [InlineData("Esior, Wardwing Familiar", "3G")]
    [InlineData("Hinata, Dawn-Crowned", "1G")]
    [InlineData("Sphinx of New Prahv", "2G")]
    [InlineData("Syr Elenora, the Discerning", "2G")]
    [ThreeSeatProof("Boreal Elemental", 2, OpponentWordings.AnOpponent)]
    [ThreeSeatProof("Charix, the Raging Isle", 1, OpponentWordings.AnOpponent)]
    [ThreeSeatProof("Elderwood Scion", 3, OpponentWordings.AnOpponent)]
    [ThreeSeatProof("Esior, Wardwing Familiar", 2, OpponentWordings.AnOpponent)]
    [ThreeSeatProof("Hinata, Dawn-Crowned", 3, OpponentWordings.AnOpponent)]
    [ThreeSeatProof("Sphinx of New Prahv", 2, OpponentWordings.AnOpponent)]
    [ThreeSeatProof("Syr Elenora, the Discerning", 3, OpponentWordings.AnOpponent)]
    public async Task EachOpponentPaysForTheTargetItChooses(string name, string price)
    {
        using var game = new TestGame(carol: new());
        var source = game.Place(game.Alice, name);
        var target = source;
        if (name == "Esior, Wardwing Familiar")
        {
            target = game.Place(game.Alice, "Isamaru, Hound of Konda", ZoneType.Command);
            game.Game.Commanders.Designate(target, game.Alice, EmbeddedCardRepository.Shared);
            game.Place(game.Alice, target);
        }
        foreach (var player in game.Players)
        {
            var spell = game.Place(player, "Giant Growth", ZoneType.Hand);
            game.AddMana(player, player == game.Alice ? "G" : price);
            Assert.True(await game.CastAsync(player, spell, target));
            Assert.True(player.ManaPool.IsEmpty);
            await game.ResolveAsync();
        }
    }

    [Fact]
    [ThreeSeatProof("Run Over", 2, OpponentWordings.AnOpponent)]
    public async Task TheMountCanDealDamageToEitherOpponentsCreature()
    {
        using var game = new TestGame(carol: new());
        var mount = (Permanent)game.Place(game.Alice, "Fortune, Loyal Steed");
        foreach (var opponent in game.Players.Skip(1))
        {
            var target = (Permanent)game.Place(opponent, "Wall of Stone");
            var spell = game.Place(game.Alice, "Run Over", ZoneType.Hand);
            game.AddMana(game.Alice, "G");
            Assert.True(await game.CastAsync(game.Alice, spell, mount, target));
            Assert.True(game.Alice.ManaPool.IsEmpty);
            await game.ResolveAsync();
            Assert.Equal(mount.GetEffectivePower(), target.MarkedDamage);
        }
    }
}
