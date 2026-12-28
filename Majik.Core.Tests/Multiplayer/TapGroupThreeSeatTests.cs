using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class TapGroupThreeSeatTests
{
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [ThreeSeatCase("Subjugator Angel", 2, OpponentWordings.AnOpponent)]
    [ThreeSeatCase("Ultimecia, Temporal Threat", 1, OpponentWordings.AnOpponent)]
    public async Task EntryTapsTheCreaturesOfBothOpponents(string name)
    {
        using var game = new TestGame(carol: new());
        var own = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var first = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var second = (Permanent)game.Place(game.Carol, "Grizzly Bears");
        await game.EnterAsync(game.Alice, name);
        await game.ResolveAsync();

        Assert.False(own.IsTapped);
        Assert.True(first.IsTapped);
        Assert.True(second.IsTapped);
    }

    [Fact]
    [ThreeSeatProof("Tempest Caller", 1, OpponentWordings.TargetOpponent)]
    public async Task CanChooseEitherOpponentAndTapsOnlyTheOneChosen()
    {
        foreach (var choseThirdSeat in new[] { false, true })
        {
            using var game = new TestGame(carol: new());
            var first = (Permanent)game.Place(game.Bob, "Grizzly Bears");
            var second = (Permanent)game.Place(game.Carol, "Grizzly Bears");
            game.Script(game.Alice).QueueTargets([choseThirdSeat ? game.Carol : game.Bob]);
            await game.EnterAsync(game.Alice, "Tempest Caller");
            await game.ResolveAsync();

            var offered = Assert.Single(game.Script(game.Alice).TargetRequestsSeen).LegalCandidates;
            Assert.Equal(2, offered.Count);
            Assert.Contains(game.Bob, offered);
            Assert.Contains(game.Carol, offered);
            Assert.Equal(!choseThirdSeat, first.IsTapped);
            Assert.Equal(choseThirdSeat, second.IsTapped);
        }
    }

    [Fact]
    [ThreeSeatProof("Thoughtweft Gambit", 1, OpponentWordings.AnOpponent)]
    public async Task TheSpellTapsBothOpponentsBoardsAndUntapsItsControllers()
    {
        using var game = new TestGame(carol: new());
        var own = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var first = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var second = (Permanent)game.Place(game.Carol, "Grizzly Bears");
        own.Tap();
        var spell = game.Place(game.Alice, "Thoughtweft Gambit", ZoneType.Hand);
        game.AddMana(game.Alice, "4WU");
        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();

        Assert.False(own.IsTapped);
        Assert.True(first.IsTapped);
        Assert.True(second.IsTapped);
    }
}
