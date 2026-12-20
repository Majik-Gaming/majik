using Majik.Core.CardData;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class PermanentGiftThreeSeatTests
{
    [Fact]
    [ThreeSeatProof("Scrapshooter", 3, OpponentWordings.AnOpponent)]
    public async Task TheThirdSeatsArtifactIsAValidTargetWhileTheSecondSeatGetsTheGift()
    {
        using var game = new TestGame(bob: new(Deck: ["Forest"]), carol: new());
        var source = game.Place(game.Alice, "Scrapshooter", ZoneType.Hand);
        var herOwnArtifact = game.Place(game.Alice, "Sol Ring");
        var bobsArtifact = game.Place(game.Bob, "Sol Ring");
        var target = game.Place(game.Carol, "Sol Ring");
        game.AddMana(game.Alice, "1GG");
        game.Script(game.Alice).QueueGiftRecipient(game.Bob);
        game.Script(game.Alice).QueueTargets([target]);
        Assert.True(await game.CastAsync(game.Alice, source));
        Assert.Empty(game.Bob.Zones.Hand.GetCards());
        await game.ResolveAsync();
        var offered = Assert.Single(game.Script(game.Alice).TargetRequestsSeen);
        Assert.Contains(target, offered.LegalCandidates);
        Assert.Contains(bobsArtifact, offered.LegalCandidates);
        Assert.DoesNotContain(herOwnArtifact, offered.LegalCandidates);

        Assert.Equal(ZoneType.Battlefield, herOwnArtifact.Zone);
        Assert.Equal(ZoneType.Battlefield, bobsArtifact.Zone);
        Assert.Equal(ZoneType.Graveyard, target.Zone);
        Assert.Single(game.Bob.Zones.Hand.GetCards());
        Assert.Empty(game.Carol.Zones.Hand.GetCards());
    }
}
