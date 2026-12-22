using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class OpportunisticDragonThreeSeatTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [ThreeSeatProof("Opportunistic Dragon", 2, OpponentWordings.AnOpponent)]
    public async Task EitherOpponentsArtifactMayBeTaken_AndYourOwnMayNot(int which)
    {
        using var game = new TestGame(carol: new TestSeat());
        var foes = new[] { game.Bob, game.Carol };
        var theirs = foes.Select(foe => (Permanent)game.Place(foe, "Mind Stone")).ToArray();
        var mine = (Permanent)game.Place(game.Alice, "Mind Stone");
        game.Script(game.Alice).OtherTargets = prompt =>
        {
            Assert.Equivalent(theirs, prompt.LegalCandidates, strict: true);
            return [theirs[which]];
        };

        var dragon = (Permanent)await game.EnterAsync(game.Alice, "Opportunistic Dragon");
        await game.ResolveAsync();

        Assert.Same(game.Alice, theirs[which].Controller);
        Assert.Same(foes[1 - which], theirs[1 - which].Controller);
        Assert.Same(game.Alice, mine.Controller);
        game.Leave(dragon, ZoneType.Graveyard);
        Assert.Same(foes[which], theirs[which].Controller);
    }
}
