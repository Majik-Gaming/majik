using Majik.Core.CardData;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class ThreeSeatGraveyardReleaseRulesTests
{
    [Fact]
    [ThreeSeatProof("General Kudro of Drannith", 2, OpponentWordings.AnOpponent)]
    public async Task KudrosEntryCanExileFromTheThirdSeatAndCannotChooseItsOwnGraveyard()
    {
        using var game = new TestGame(carol: new());
        var own = game.Place(game.Alice, "Forest", ZoneType.Graveyard);
        var passedOver = game.Place(game.Bob, "Forest", ZoneType.Graveyard);
        var chosen = game.Place(game.Carol, "Forest", ZoneType.Graveyard);
        game.Script(game.Alice).QueueTargets([chosen]);
        await game.EnterAsync(game.Alice, "General Kudro of Drannith");
        await game.ResolveAsync();

        // CR 102.2 and 115.1d: the trigger requires an opponent's card.
        var request = Assert.Single(game.Script(game.Alice).TargetRequestsSeen);
        Assert.Contains(passedOver, request.LegalCandidates);
        Assert.Contains(chosen, request.LegalCandidates);
        Assert.DoesNotContain(own, request.LegalCandidates);
        Assert.Equal(ZoneType.Exile, chosen.Zone);
        Assert.Equal(ZoneType.Graveyard, passedOver.Zone);
        Assert.Equal(ZoneType.Graveyard, own.Zone);
    }

    [Fact]
    [ThreeSeatProof("Sire of Insanity", 1, OpponentWordings.EachPlayer)]
    public async Task AtTheThirdSeatsEndStepTheSireEmptiesAllThreeHands()
    {
        using var game = new TestGame(carol: new());
        await game.EnterAsync(game.Alice, "Sire of Insanity");
        var hands = game.Players.Select(player => game.Place(player, "Forest", ZoneType.Hand)).ToArray();
        game.SetTurn(game.Carol);
        await game.BeginStepAsync(Majik.Core.StateMachine.StepStateType.End);

        // CR 102.1 and 701.9a: each player discards their own hand.
        Assert.All(hands, card => Assert.Equal(ZoneType.Graveyard, card.Zone));
        Assert.All(game.Players, player => Assert.Empty(player.Zones.Hand.GetCards()));
    }
}
