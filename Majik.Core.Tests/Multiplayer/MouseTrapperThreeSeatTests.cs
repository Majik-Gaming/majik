using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class MouseTrapperThreeSeatTests
{
    [Fact]
    [ThreeSeatProof("Mouse Trapper", 2, OpponentWordings.AnOpponent)]
    public async Task BothOpponentsAreLegalAndOnlyTheChosenCreatureTaps()
    {
        using var game = new TestGame(carol: new(), playersGame: true);
        var mouse = game.Place(game.Alice, "Mouse Trapper");
        var own = game.Place(game.Alice, "Hill Giant");
        var first = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var second = (Permanent)game.Place(game.Carol, "Grizzly Bears");
        var growth = game.Place(game.Alice, "Giant Growth", ZoneType.Hand);
        game.AddMana(game.Alice, "G");
        Assert.True(await game.CastAsync(game.Alice, growth, mouse));

        game.Script(game.Alice).OtherTargets = request =>
        {
            Assert.Contains(first, request.LegalCandidates);
            Assert.Contains(second, request.LegalCandidates);
            Assert.DoesNotContain(own, request.LegalCandidates);
            return [second];
        };
        await game.ResolveAsync();
        Assert.False(first.IsTapped);
        Assert.True(second.IsTapped);
    }
}
