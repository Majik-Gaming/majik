using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class LastTurnLifeThreeSeatTests
{
    [Fact]
    public void ReversalRestoresTheFirstEntryAndWhetherThereWasAnotherForEachSeat()
    {
        using var game = new TestGame();
        var alice = game.Alice;
        var bob = game.Bob;
        var state = game.Services.TurnState;
        var first = game.Enter(alice, "Grizzly Bears").Ref;
        var reverse = state.RememberForReversal();

        game.Enter(alice, "Grizzly Bears");
        game.Enter(bob, "Grizzly Bears");
        reverse();
        state.ClosePreviousTurn(game.Players);

        Assert.True(state.AnotherCreatureEnteredLastTurn(alice, null));
        Assert.False(state.AnotherCreatureEnteredLastTurn(alice, first));
        Assert.False(state.AnotherCreatureEnteredLastTurn(bob, null));
    }

    [Fact]
    [ThreeSeatProof("Feast on the Fallen", 1, OpponentWordings.AnOpponent)]
    public async Task FeastCountsEitherOpponentEvenWhenTheyDidNotTakeTheTurn()
    {
        foreach (var index in new[] { 0, 1, 2 })
        {
            var seat = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", 12)]);
            using var game = new TestGame(seat, seat, seat);
            game.Place(game.Alice, "Feast on the Fallen");
            var bearer = (Permanent)game.Place(game.Alice, "Grizzly Bears");
            game.Script(game.Alice).QueueTargets([bearer]);
            game.Script(game.Bob).QueuePriorityAt(StepStateType.End, _ =>
            {
                game.Players[index].LoseLife(1);
                return PriorityAction.Pass;
            });
            await game.RunTurnAsync(game.Bob, 2);
            await game.RunTurnAsync(game.Bob, 3);
            Assert.Equal(index == 0 ? 0 : 1, bearer.Counters.Count(CounterType.PlusOnePlusOne));
        }
    }

    [Fact]
    [ThreeSeatProof("Vraska's Conquistador", 1, OpponentWordings.TargetOpponent)]
    public async Task TheChosenOpponentCanBeDifferentFromTheDefendingPlayer()
    {
        var seat = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", 12)]);
        using var game = new TestGame(seat, seat, seat);
        var you = game.Alice;
        var creature = (Permanent)game.Place(you, "Vraska's Conquistador");
        game.Place(you, (Permanent)DefinitionBuild.Build(
            CardDefinition.Planeswalker("Fixture Vraska", "", 5).WithSubtype(CardSubtype.Vraska).Build(), you));
        var youBefore = you.LifeTotal;
        var theirBefore = game.Carol.LifeTotal;
        game.Script(you).QueueAttackers(new CombatPlan([new AttackerDeclaration(creature, game.Bob)]));
        game.Script(you).QueueTargets([game.Carol]);
        await game.RunTurnAsync(you, 2);
        Assert.Equal(youBefore + 2, you.LifeTotal);
        Assert.Equal(theirBefore - 2, game.Carol.LifeTotal);
    }
}
