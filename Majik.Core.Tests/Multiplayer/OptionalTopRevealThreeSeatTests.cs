using Majik.Core.CardData;
using Majik.Core.Events;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class OptionalTopRevealThreeSeatTests
{
    [Fact]
    [ThreeSeatProof("Baneful Omen", 1, OpponentWordings.EachOpponent)]
    public async Task AThirdSeatsRevealCostsBothOtherSeatsTheRevealedManaValue()
    {
        using var game = new TestGame(carol: new());
        var you = game.Carol;
        game.Place(you, "Baneful Omen");
        var card = game.Place(you, "Wear // Tear", ZoneType.Library);
        var revealed = game.Record<CardRevealedEvent>();
        game.SetTurn(you);
        game.Script(you).QueueYesNo(true);

        await game.BeginStepAsync(StepStateType.End);

        Assert.Equal(17, game.Alice.LifeTotal);
        Assert.Equal(17, game.Bob.LifeTotal);
        Assert.Equal(20, you.LifeTotal);
        Assert.Same(card, Assert.Single(revealed).Card);
        Assert.Same(card, Assert.Single(you.Zones.Library.CardsView));
    }
}
