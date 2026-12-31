using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class MorbidConditionsInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ADeathUnderAnyControllerEnablesTheProwlersOwnEndStep(int seats)
    {
        using var game = Table.New(atLeast: seats);
        var prowler = (Permanent)game.Place(game.Alice, "Cackling Prowler");
        var fired = game.Record<TriggeredAbilityTriggeredEvent>();
        game.SetTurn(game.Alice);
        await game.BeginStepAsync(StepStateType.End);
        Assert.Empty(fired);

        game.SetTurn(game.Bob, turn: 2);
        game.Leave(game.Place(game.Bob, "Memnite"), ZoneType.Graveyard);
        await game.BeginStepAsync(StepStateType.End);
        Assert.Empty(fired);

        game.SetTurn(game.Alice, turn: 3);
        game.Leave(game.Place(game.Bob, "Memnite"), ZoneType.Graveyard);
        await game.BeginStepAsync(StepStateType.End);

        Assert.Same(prowler, Assert.Single(fired).Ability.Source);
        Assert.Equal(1, prowler.Counters.Count(CounterType.PlusOnePlusOne));
    }
}
