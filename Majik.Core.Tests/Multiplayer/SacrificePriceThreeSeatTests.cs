using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class SacrificePriceThreeSeatTests
{
    [Fact]
    [ThreeSeatProof("Ironclad Revolutionary", 1, OpponentWordings.EachOpponent)]
    public async Task PaidRevolutionaryHitsBothOpponents()
    {
        using var game = new TestGame(carol: new());
        var payer = game.Alice;
        var artifact = game.Place(payer, "Ornithopter");
        game.Script(payer).QueueYesNo(true);
        var source = Assert.IsAssignableFrom<Permanent>(await game.EnterAsync(payer, "Ironclad Revolutionary"));

        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, artifact.Zone);
        Assert.Equal(2, source.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(20, payer.LifeTotal);
        Assert.Equal(18, game.Bob.LifeTotal);
        Assert.Equal(18, game.Carol.LifeTotal);
    }
}
