using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Players.Agents;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class IndividualAttackThreeSeatTests
{
    [Fact]
    [ThreeSeatProof("Campaign of Vengeance", 1, OpponentWordings.DefendingPlayer)]
    public async Task EachAttackerDrainsItsOwnDefendingPlayer()
    {
        using var game = new TestGame(new(Deck: ["Wastes", "Wastes"]), carol: new());
        game.Place(game.Alice, "Campaign of Vengeance");
        var first = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var second = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        first.ClearSummoningSickness();
        second.ClearSummoningSickness();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(first, game.Bob), new(second, game.Carol)]));

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(22, game.Alice.LifeTotal);
        Assert.Equal(17, game.Bob.LifeTotal);
        Assert.Equal(17, game.Carol.LifeTotal);
    }
}
