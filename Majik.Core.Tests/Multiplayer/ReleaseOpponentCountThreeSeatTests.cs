using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class ReleaseOpponentCountThreeSeatTests
{
    [Fact]
    [ThreeSeatProof("Into the Story", 1, OpponentWordings.AnOpponent)]
    public async Task EitherOpponentsSeventhCardReducesThePrice()
    {
        foreach (var otherSeat in new[] { false, true })
        {
            using var game = new TestGame(carol: new());
            var you = game.Alice;
            var foe = otherSeat ? game.Carol : game.Bob;
            var spell = game.Place(you, "Into the Story", ZoneType.Hand);
            for (var i = 0; i < 7; i++) game.Place(you, "Forest", ZoneType.Graveyard);
            foreach (var opponent in game.Players.Skip(1))
                for (var i = 0; i < 6; i++) game.Place(opponent, "Forest", ZoneType.Graveyard);
            var drawn = Enumerable.Range(0, 4).Select(_ => game.Place(you, "Island", ZoneType.Library)).ToArray();
            game.SetTurn(you);
            Assert.Equal("{5}{U}{U}", CostReduction.GetEffectiveCost(spell, you, game.Players).ToBraceString());
            game.Place(foe, "Forest", ZoneType.Graveyard);
            game.AddMana(you, "2UU");
            Assert.True(await game.CastAsync(you, spell));
            Assert.True(you.ManaPool.IsEmpty);
            await game.ResolveAsync();
            Assert.All(drawn, card => Assert.Equal(ZoneType.Hand, card.Zone));
        }
    }

    [Fact]
    [ThreeSeatProof("Inspired Sphinx", 2, OpponentWordings.AnOpponent)]
    public async Task TheSphinxDrawsForOpponentsStillInTheGame()
    {
        foreach (var leaves in new[] { false, true })
        {
            using var game = new TestGame(carol: new());
            var you = game.Alice;
            for (var i = 0; i < 3; i++) game.Place(you, "Island", ZoneType.Library);
            await game.EnterAsync(you, "Inspired Sphinx");
            if (leaves)
            {
                game.Carol.LoseLife(20);
                game.CheckStateBasedActions();
            }
            await game.ResolveAsync();
            Assert.Equal(leaves ? 1 : 2, you.Zones.Hand.Count);
            Assert.All(game.Players.Skip(1), player => Assert.Empty(player.Zones.Hand.GetCards()));
        }
    }

    [Fact]
    [ThreeSeatProof("Darksteel Splicer", 1, OpponentWordings.AnOpponent)]
    public async Task TheSplicerMakesGolemsForOpponentsStillInTheGame()
    {
        using var game = new TestGame(carol: new());
        var you = game.Alice;
        await game.EnterAsync(you, "Darksteel Splicer");
        await game.ResolveAsync();
        Assert.Equal(2, Golems().Count());
        await game.EnterAsync(you, "Phyrexian Walker");
        game.Carol.LoseLife(20);
        game.CheckStateBasedActions();
        await game.ResolveAsync();
        Assert.Equal(3, Golems().Count());
        Assert.All(Golems(), golem => Assert.True(golem.HasEffectiveKeyword("Indestructible")));

        IEnumerable<Permanent> Golems() => you.Zones.Battlefield.GetCards().OfType<Permanent>()
            .Where(card => card.IsToken && card.HasSubtype(CardSubtype.Golem));
    }
}
