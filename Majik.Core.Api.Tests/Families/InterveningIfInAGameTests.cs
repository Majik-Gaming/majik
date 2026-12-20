using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
public sealed class InterveningIfInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void ColossalMajesty_PassesTheDeckGate(int seats)
    {
        Assert.Empty(CardPlayability.RefusedIn(["Colossal Majesty"], EmbeddedCardRepository.Shared, seats));
    }

    [Theory]
    [InlineData(true, false, 1)]
    [InlineData(false, false, 0)]
    [InlineData(false, true, 0)]
    public async Task ColossalMajesty_EachUpkeepReadsTheBoardOfThatFiringsController(bool keepWitness, bool countered, int draws)
    {
        using var game = new TestGame(alice: new(Deck: ["Forest", "Island", "Swamp"]), carol: new(),
            dave: new(Deck: ["Forest", "Island", "Swamp"]));
        var fourth = game.Players[3];
        var source = (Permanent)game.Place(game.Alice, "Colossal Majesty");
        using (game.Game.EnterScope()) game.Services.Effects.Register(ControlEffects.Gain(source, fourth));
        var witness = TriggeredUpkeepIf.CreatureWithPower(game, fourth, 4);
        TriggeredUpkeepIf.CreatureWithPower(game, game.Alice, 4);
        var failedRechecks = game.Record<TriggeredAbilityCounteredEvent>();
        game.SetTurn(fourth);
        game.Script(fourth).QueuePriorityAt(StepStateType.Upkeep, context =>
        {
            Assert.Equal(1, context.Stack.Count);
            using (game.Game.EnterScope()) game.Services.Effects.Register(ControlEffects.Gain(source, game.Alice));
            Assert.Same(game.Alice, source.Controller);
            if (!keepWitness) game.Leave(witness, ZoneType.Graveyard);
            return PriorityAction.Pass;
        });
        var counter = countered ? game.Place(game.Bob, "Tale's End", ZoneType.Hand) : null;
        if (counter is not null)
        {
            game.Place(game.Bob, "Island");
            game.Place(game.Bob, "Island");
            game.Script(game.Bob).QueuePriorityAt(StepStateType.Upkeep, context =>
            {
                game.Script(game.Bob).QueueTargets([context.Stack.Top!]);
                return new PriorityAction.CastSpell(counter, []);
            });
        }

        await game.BeginStepAsync(StepStateType.Upkeep);

        if (counter is not null) Assert.Equal(ZoneType.Graveyard, counter.Zone);
        Assert.Equal(keepWitness || countered ? 0 : 1, failedRechecks.Count);
        Assert.Equal(draws, fourth.Zones.Hand.Count);
        Assert.All(game.Players.Take(3), player => Assert.Equal(0, player.Zones.Hand.Count));

        // CR 603.3a, 603.4. The next occurrence reads Alice's board, including if the previous one did not resolve.
        await TriggeredUpkeepIf.Upkeep(game, game.Alice, source, expectFiring: true);

        Assert.Single(game.Alice.Zones.Hand.GetCards());
        Assert.Equal(draws, fourth.Zones.Hand.Count);
    }

    [Fact]
    public async Task ApothecaryGeist_AloneHasNoUnconditionalLifeGain()
    {
        using var game = new TestGame();
        game.Enter(game.Alice, "Apothecary Geist");
        await game.ResolveAsync();
        Assert.Equal(20, game.Alice.LifeTotal);
    }

    [Fact]
    [ProvesFamily("line." + TriggeredLineFamily.FamilyName, Scenario.Replacement, Partition = TriggeredLineFamily.StepIf)]
    public async Task TheUpkeepDrawCanBeReplacedByDredge()
    {
        using var game = new TestGame(alice: new(Deck: Enumerable.Repeat("Forest", 8).ToArray()));
        var source = (Permanent)game.Place(game.Alice, "Colossal Majesty");
        TriggeredUpkeepIf.CreatureWithPower(game, game.Alice, 4);
        var imp = game.Place(game.Alice, "Stinkweed Imp", ZoneType.Graveyard);
        game.Script(game.Alice).QueueYesNo(true);

        await TriggeredUpkeepIf.Upkeep(game, game.Alice, source, expectFiring: true);

        Assert.Same(imp, Assert.Single(game.Alice.Zones.Hand.GetCards()));
        Assert.Equal(3, game.Alice.Zones.Library.Count);
        Assert.Equal(5, game.Alice.Zones.Graveyard.Count);
    }

    [Theory]
    [InlineData(false, true, 0)]
    [InlineData(true, false, 0)]
    [InlineData(true, true, 1)]
    public async Task ThePrintedConditionIsRequiredWhenTheAbilityTriggersAndResolves(
        bool holdsAtUpkeep, bool holdsAtResolution, int expectedCounters)
    {
        const string name = "Upkeep Witness";
        const string line = "At the beginning of your upkeep, if you control a Forest, put a +1/+1 counter on this creature.";
        var row = new CardEntity { Name = name, OracleText = line, TypeLine = "Creature — Human" };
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
