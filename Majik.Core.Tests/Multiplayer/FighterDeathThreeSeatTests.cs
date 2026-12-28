using Majik.Core.CardData;
using Majik.Core.Events;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class FighterDeathThreeSeatTests
{
    private const string CardName = "T'Pring, Never Parted";

    [Fact]
    [ThreeSeatProof(CardName, 1, OpponentWordings.AnOpponent)]
    public async Task EitherOpponentCanBeChosenAndBothFightersCanDie()
    {
        using var game = new TestGame(carol: new());
        game.SetTurn(game.Alice);
        var mine = game.Place(game.Alice, "Grizzly Bears");
        var first = game.Place(game.Bob, "Grizzly Bears");
        var second = game.Place(game.Carol, "Grizzly Bears");
        game.Place(game.Alice, "Forest", ZoneType.Library);
        game.Place(game.Alice, "Island", ZoneType.Library);
        var source = game.Place(game.Alice, CardName, ZoneType.Hand);
        var script = game.Script(game.Alice);
        var draws = game.Record<CardDrawnEvent>();

        script.QueueTargets([mine]);
        script.QueueTargets([second]);
        script.QueueYesNo(true);
        game.AddMana(game.Alice, "3GU");
        Assert.True(await game.CastAsync(game.Alice, source), string.Join("; ", script.ActionsReversed));
        await game.ResolveAsync();

        Assert.Collection(script.TargetRequestsSeen,
            own => Assert.Same(mine, Assert.Single(own.LegalCandidates)),
            opposed => Assert.True(new HashSet<object> { first, second }.SetEquals(opposed.LegalCandidates)));
        Assert.Equal(ZoneType.Graveyard, mine.Zone);
        Assert.Equal(ZoneType.Graveyard, second.Zone);
        Assert.Equal(ZoneType.Battlefield, first.Zone);
        Assert.Equal(2, draws.Count(draw => draw.Player == game.Alice));
    }
}
