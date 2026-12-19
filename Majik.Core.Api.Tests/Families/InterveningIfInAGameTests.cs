using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class InterveningIfInAGameTests
{
    [Theory]
    [InlineData(false, true, 0)]
    [InlineData(true, false, 0)]
    [InlineData(true, true, 1)]
    public async Task ThePrintedConditionIsRequiredWhenTheAbilityTriggersAndResolves(
        bool holdsAtUpkeep, bool holdsAtResolution, int expectedCounters)
    {
        const string name = "Upkeep Witness";
        const string line = "At the beginning of your upkeep, if you control a Forest, put a +1/+1 counter on this creature.";
        var row = new CardEntity { Name = name, TypeLine = "Creature — Human" };
        var frame = Assert.IsType<TriggeredAbilityDef>(Grammar.Engine.ReadLine<TriggeredAbilityDef>(line, row, out _));

        using var game = new TestGame();
        game.SetTurn(game.Alice);
        game.Place(game.Bob, "Forest");
        var forest = game.Place(game.Alice, "Forest", holdsAtUpkeep ? ZoneType.Battlefield : ZoneType.Hand);
        var definition = CardDefinition.Creature(name, "", 2, 2).WithAbility(frame).Build();
        var witness = Assert.IsAssignableFrom<Permanent>(DefinitionBuild.Build(definition, game.Alice));
        game.Place(game.Alice, witness);

        game.Script(game.Alice).QueuePriorityAt(StepStateType.Upkeep, context =>
        {
            // CR 603.4: the Forest must exist as the upkeep begins, including when the opponent has one.
            Assert.Equal(holdsAtUpkeep ? 1 : 0, context.Stack.Count);
            if (holdsAtUpkeep && !holdsAtResolution) game.Leave(forest, ZoneType.Hand);
            if (!holdsAtUpkeep && holdsAtResolution)
                game.Services.Zones.MoveCard(forest, ZoneType.Hand, ZoneType.Battlefield, game.Alice);
            return PriorityAction.Pass;
        });

        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.Equal(expectedCounters, witness.Counters.Count(CounterType.PlusOnePlusOne));
    }
}
