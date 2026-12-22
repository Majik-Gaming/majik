using Majik.Core.CardData;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

/// <summary>CR 102.2, 714.2. The Elder Dragon War at three seats.</summary>
public sealed class ElderDragonWarThreeSeatTests
{
    [Fact]
    [ThreeSeatProof("The Elder Dragon War", 2, OpponentWordings.EachOpponent)]
    public async Task ChapterOneDamagesEachOpponentAndNotItsController()
    {
        using var game = new TestGame(carol: new());
        game.SetTurn(game.Alice);
        var war = game.Place(game.Alice, "The Elder Dragon War", ZoneType.Hand);
        var life = game.Players.ToDictionary(p => p, p => p.LifeTotal);
        game.Script(game.Alice).QueueMode(0);
        game.AddMana(game.Alice, "2RR");

        Assert.True(await game.CastAsync(game.Alice, war));
        await game.ResolveAsync();

        Assert.Equal(life[game.Alice], game.Alice.LifeTotal);
        Assert.Equal(life[game.Bob] - 2, game.Bob.LifeTotal);
        Assert.Equal(life[game.Carol] - 2, game.Carol.LifeTotal);
    }
}
