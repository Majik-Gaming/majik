using Majik.Core.CardData;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class NamedGraveyardReturnThreeSeatTests
{
    [Fact]
    [Trait("ReleaseCohort", "check")]
    [ThreeSeatProof("Myr Servitor", 1, OpponentWordings.EachPlayer)]
    public async Task TheServitorReturnsEveryMatchToItsOwnerAtTheControllersUpkeep()
    {
        const string name = "Myr Servitor";
        using var game = new TestGame(carol: new());
        game.Place(game.Alice, name);
        var buried = game.Players.Select(player => game.Place(player, name, ZoneType.Graveyard))
            .Append(game.Place(game.Carol, name, ZoneType.Graveyard)).ToArray();
        var other = game.Place(game.Carol, "Myr Retriever", ZoneType.Graveyard);

        game.SetTurn(game.Bob);
        await game.BeginStepAsync(StepStateType.Upkeep);
        Assert.All(buried, card => Assert.Equal(ZoneType.Graveyard, card.Zone));

        game.SetTurn(game.Alice);
        await game.BeginStepAsync(StepStateType.Upkeep);
        Assert.All(buried, card =>
        {
            Assert.Equal(ZoneType.Battlefield, card.Zone);
            Assert.Same(card.Owner, card.Controller);
        });
        Assert.Equal(ZoneType.Graveyard, other.Zone);
    }
}
