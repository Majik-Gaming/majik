using Majik.Bot.Search;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests.Heuristic;

public sealed class JoinedSourcePowerTargetTests
{
    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    public async Task CaptainChoosesLethalDamageOrRemovesAnOpposingCreature(int seats, bool lethal)
    {
        var seat = new TestSeat(Deck: Enumerable.Repeat("Wastes", 10).ToArray());
        using var game = new TestGame(seat, seat with { Life = lethal ? 4 : 20 },
            carol: seats == 4 ? seat : null, dave: seats == 4 ? seat : null);
        var captain = (Permanent)game.Place(game.Alice, "Captain Ripley Vance");
        var friendly = (Permanent)game.Place(game.Alice, "Craw Wurm");
        var opposing = (Permanent)game.Place(game.Bob, "Hill Giant");
        game.SetTurn(game.Alice);
        for (var i = 0; i < 3; i++)
        {
            var memnite = (Card)game.Place(game.Alice, "Memnite", ZoneType.Hand);
            Assert.True(await game.CastAsync(game.Alice, memnite));
            if (i == 2) game.SetAgent(game.Alice, BotSeat.Create(game.Alice, "Midrange", 1));
            await game.ResolveAsync();
        }

        Assert.Equal(1, captain.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(ZoneType.Battlefield, friendly.Zone);
        if (lethal)
            Assert.True(game.Bob.HasLost);
        else
        {
            Assert.Equal(20, game.Bob.LifeTotal);
            Assert.Equal(ZoneType.Graveyard, opposing.Zone);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task PyremawSendsItsDamageToAnOpponent(int seats)
    {
        var seat = new TestSeat(Deck: Enumerable.Repeat("Wastes", 10).ToArray());
        using var game = new TestGame(seat, seat, carol: seats == 4 ? seat : null, dave: seats == 4 ? seat : null);
        var dragon = (Permanent)game.Place(game.Alice, "Caldera Pyremaw");
        game.SetTurn(game.Alice);
        var shock = (Card)game.Place(game.Alice, "Shock", ZoneType.Hand);
        game.AddMana(game.Alice, "R");
        Assert.True(await game.CastAsync(game.Alice, shock, game.Alice));
        game.SetAgent(game.Alice, BotSeat.Create(game.Alice, "Midrange", 1));

        await game.ResolveAsync();

        Assert.Equal(1, dragon.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(18, game.Alice.LifeTotal);
        Assert.Single(game.Players.Skip(1), opponent => opponent.LifeTotal == 16);
        Assert.Equal(4, game.Players.Skip(1).Sum(opponent => 20 - opponent.LifeTotal));
    }
}
