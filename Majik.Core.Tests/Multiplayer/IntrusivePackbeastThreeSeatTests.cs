using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class IntrusivePackbeastThreeSeatTests
{
    // CR 102.2, 601.2c: "creatures your opponents control" is one creature of each of two opponents, and none of yours.
    [Fact]
    [ThreeSeatProof("Intrusive Packbeast", 2, OpponentWordings.AnOpponent)]
    public async Task ItTapsOneCreatureOfEachOpponent()
    {
        using var game = new TestGame(carol: new());
        var mine = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var bobs = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var carols = (Permanent)game.Place(game.Carol, "Grizzly Bears");
        var offered = new List<object>();
        game.Script(game.Alice).OtherTargets = request =>
        {
            offered.AddRange(request.LegalCandidates);
            return [bobs, carols];
        };

        game.Enter(game.Alice, "Intrusive Packbeast");
        await game.ResolveAsync();

        Assert.Equal([bobs, carols], offered.Cast<Permanent>().OrderBy(p => p == carols));
        Assert.True(bobs.IsTapped);
        Assert.True(carols.IsTapped);
        Assert.False(mine.IsTapped);
    }
}
