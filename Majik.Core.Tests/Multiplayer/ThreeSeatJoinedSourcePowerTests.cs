using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class ThreeSeatJoinedSourcePowerTests
{
    [Fact]
    [ThreeSeatProof("Caldera Pyremaw", 2, OpponentWordings.TargetOpponent)]
    public async Task PyremawOffersEitherOpponentAndDealsOnlyToTheChosenOne()
    {
        using var game = new TestGame(carol: new());
        var dragon = (Permanent)game.Place(game.Alice, "Caldera Pyremaw");
        game.Place(game.Alice, "Vorinclex, Monstrous Raider");
        var shock = game.Place(game.Alice, "Shock", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "R");

        Assert.True(await game.CastAsync(game.Alice, shock, game.Alice));
        game.Script(game.Alice).QueueTargets([game.Carol]);
        await game.ResolveAsync();

        var offer = game.Script(game.Alice).TargetRequestsSeen[^1];
        Assert.Equal((1, 1), (offer.MinTargets, offer.MaxTargets));
        Assert.Equal(new HashSet<object> { game.Bob, game.Carol }, offer.LegalCandidates.ToHashSet());
        Assert.Equal(2, dragon.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(20, game.Bob.LifeTotal);
        Assert.Equal(15, game.Carol.LifeTotal);
    }
}
