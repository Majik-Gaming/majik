using Majik.Core.CardData;
using Majik.Core.Tests.Multiplayer;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData;

/// <summary>CR 102.3, 115.1 — "target opponent" offers every opponent, and only the chosen one is dealt damage.</summary>
public sealed class AragornThreeSeatTests
{
    [Fact]
    [ThreeSeatProof("Aragorn, the Uniter", 3, OpponentWordings.TargetOpponent)]
    public async Task ARedSpellDealsThreeDamageToTheChosenOpponentOnly()
    {
        using var game = new TestGame(carol: new());
        game.Place(game.Alice, "Aragorn, the Uniter");
        game.Place(game.Alice, "Mountain");
        var shock = game.Place(game.Alice, "Shock", Majik.Core.Zones.ZoneType.Hand);
        game.Script(game.Alice).QueueTargets([game.Bob]);
        game.Script(game.Alice).QueueTargets([game.Carol]);
        var (alice, bob, carol) = (game.Alice.LifeTotal, game.Bob.LifeTotal, game.Carol.LifeTotal);

        Assert.True(await game.CastAsync(game.Alice, shock));
        await game.ResolveAsync();

        Assert.Equal(alice, game.Alice.LifeTotal);
        Assert.Equal(bob - 2, game.Bob.LifeTotal);
        Assert.Equal(carol - 3, game.Carol.LifeTotal);
    }
}
