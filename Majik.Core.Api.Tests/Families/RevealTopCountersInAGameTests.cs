using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.Stack;
using Majik.Core.Zones;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class RevealTopCountersInAGameTests
{
    internal const string DrawFirst = "each player reveals the top card of their library, then draws a card. "
        + "For each nonland card revealed this way, put a +1/+1 counter on this creature";
    internal const string CountersFirst = "each player reveals the top card of their library. "
        + "For each nonland card revealed this way, put a +1/+1 counter on this creature. Then each player draws a card";

    [Fact]
    [SecondEffectCase]
    public async Task FourSeatsDrawInOrderBeforePlacingDoubledCounters()
    {
        using var game = new TestGame(new(Deck: ["Forest", "Grizzly Bears"]),
            new(Deck: ["Grizzly Bears", "Forest"]), new(Deck: ["Island", "Air Elemental"]),
            dave: new(Deck: ["Air Elemental", "Island"]));
        game.SetTurn(game.Alice);
        var source = (Permanent)game.Place(game.Alice, RevealTopCountersStateTests.Ambassador);
        game.Place(game.Alice, "Vorinclex, Monstrous Raider");
        var events = new List<string>();
        var tops = game.Players.Select(player => player.Zones.Library.CardsView[0]).ToArray();
        game.Services.EventBus.Subscribe<CardRevealedEvent>(e => events.Add($"reveal {e.Card.Name}"));
        game.Services.EventBus.Subscribe<CardDrawnEvent>(e => events.Add($"draw {e.Card.Name}"));
        game.Services.EventBus.Subscribe<CounterAddedEvent>(e => events.Add($"counters {e.Amount}"));

        await game.BeginStepAsync(StepStateType.BeginningOfCombat);

        Assert.Equal(tops.Select(card => $"reveal {card.Name}")
            .Concat(tops.Select(card => $"draw {card.Name}")).Append("counters 4"), events);
        Assert.Equal(4, source.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Theory]
    [InlineData(null, 2)]
    [InlineData("Solemnity", 0)]
    public async Task EntryPlacesCountersBeforeAnyDrawAndAProhibitionLetsBothDraw(string? replacement, int count)
    {
        using var game = new TestGame(new(Deck: ["Grizzly Bears"]), new(Deck: ["Air Elemental"]));
        game.SetTurn(game.Alice);
        if (replacement is not null) game.Place(game.Alice, replacement);
        var source = (Permanent)game.Place(game.Alice, RevealTopCountersStateTests.Enforcer, ZoneType.Hand);
        var events = new List<string>();
        game.Services.EventBus.Subscribe<CardRevealedEvent>(_ => events.Add("reveal"));
        game.Services.EventBus.Subscribe<CounterAddedEvent>(_ => events.Add("counter"));
        game.Services.EventBus.Subscribe<CardDrawnEvent>(_ => events.Add("draw"));

        game.Services.Zones.MoveCardTo(source, ZoneType.Battlefield);
        await game.ResolveAsync();

        Assert.Equal(count == 0 ? ["reveal", "reveal", "draw", "draw"]
            : new[] { "reveal", "reveal", "counter", "draw", "draw" }, events);
        Assert.Equal(count, source.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Fact]
    public async Task TheCopiedModeRevealsFreshTopsAndKeepsTheOriginalSource()
    {
        using var game = new TestGame(new(Deck: ["Forest", "Grizzly Bears"]), new(Deck: ["Island", "Air Elemental"]));
        var source = PutModalFixture(game);
        game.Script(game.Alice).QueueMode(0);
        var revealed = game.Record<CardRevealedEvent>();
        game.Script(game.Alice).QueuePriorityAt(StepStateType.BeginningOfCombat, _ =>
        {
            var entry = Assert.Single(game.Services.Stack.TargetableEntries().OfType<StackEntry>());
            var original = Assert.IsType<TriggeredAbility>(entry.Object);
            var copy = OntoTheStack.CopyTriggeredMode(game.Services.Stack, entry, game.Bob, game.Services.EventBus);
            Assert.Equal(original.SourceObject, copy.SourceObject);
            Assert.Same(game.Bob, copy.Controller);
            return PriorityAction.Pass;
        });

        await game.BeginStepAsync(StepStateType.BeginningOfCombat);

        Assert.Equal(new[] { "Forest", "Island", "Grizzly Bears", "Air Elemental" }, revealed.Select(e => e.Card.Name));
        Assert.Equal(2, source.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Fact]
    [SecondEffectCase]
    public async Task ABlinkedSourceCannotReceiveTheOldFiringCounters()
    {
        using var game = new TestGame(new(Deck: ["Grizzly Bears"]), new(Deck: ["Air Elemental"]));
        game.SetTurn(game.Alice);
        var source = (Permanent)game.Place(game.Alice, RevealTopCountersStateTests.Ambassador);
        var original = source.Ref;
        var draws = game.Record<CardDrawnEvent>();
        game.Script(game.Alice).QueuePriorityAt(StepStateType.BeginningOfCombat, _ =>
        {
            game.Leave(source, ZoneType.Exile);
            game.Services.Zones.MoveCardTo(source, ZoneType.Battlefield);
            return PriorityAction.Pass;
        });

        await game.BeginStepAsync(StepStateType.BeginningOfCombat);

        Assert.NotEqual(original, source.Ref);
        Assert.Equal(2, draws.Count);
        Assert.Equal(0, source.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Fact]
    public async Task AnEmptySeatLosesAfterTheRemainingInstructions()
    {
        using var game = new TestGame(new(Deck: ["Grizzly Bears"]), new(), new(Deck: ["Forest"]));
        game.SetTurn(game.Alice);
        var source = (Permanent)game.Place(game.Alice, RevealTopCountersStateTests.Ambassador);
        var reveals = game.Record<CardRevealedEvent>();
        var draws = game.Record<CardDrawnEvent>();
        bool? lostWhenCounterPlaced = null;
        game.Services.EventBus.Subscribe<CounterAddedEvent>(_ => lostWhenCounterPlaced = game.Bob.HasLost);

        await game.BeginStepAsync(StepStateType.BeginningOfCombat);

        Assert.Equal(new[] { game.Alice, game.Carol }, reveals.Select(e => e.Player));
        Assert.Equal(new[] { game.Alice, game.Carol }, draws.Select(e => e.Player));
        Assert.False(lostWhenCounterPlaced);
        Assert.True(game.Bob.HasLost);
        Assert.Equal(1, source.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Fact]
    public void PartialOrRecursiveReadingsAreRefused()
    {
        Assert.Null(TriggerProductGame.TryFrame("When this creature enters",
            CountersFirst.Replace(". Then each player draws a card", "", StringComparison.Ordinal)));
        Assert.Null(TriggerProductGame.TryFrame("Whenever you draw a card", DrawFirst));
    }

    [Fact]
    public async Task ASourceThatStopsBeingACreatureStillGetsCounters()
    {
        using var game = new TestGame(new(Deck: ["Grizzly Bears"]), new(Deck: ["Forest"]));
        game.SetTurn(game.Alice);
        var source = (Permanent)game.Place(game.Alice, RevealTopCountersStateTests.Ambassador);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.BeginningOfCombat, _ =>
        {
            game.Services.Effects.Register(TypeEffects.AddType(source, CardType.Artifact));
            game.Services.Effects.Register(TypeEffects.NotACreature(source));
            return PriorityAction.Pass;
        });

        await game.BeginStepAsync(StepStateType.BeginningOfCombat);

        Assert.False(source.IsEffectivelyCreature());
        Assert.Equal(1, source.Counters.Count(CounterType.PlusOnePlusOne));
    }

    private static Permanent PutModalFixture(TestGame game)
    {
        game.SetTurn(game.Alice);
        var frame = TriggerProductGame.Frame("At the beginning of combat on your turn", DrawFirst);
        var modal = new TriggeredAbilityDef(frame.When, new EffectDef.Modal(1, 1, Seq.Of(
            new ModeDef("Reveal the top cards, draw, and put counters on this creature.", default, frame.Effect),
            new ModeDef("Draw a card.", default, new EffectDef.Draw(QuantityDef.Of(1))))));
        return (Permanent)game.Place(game.Alice, DefinitionBuild.Build(
            CardDefinition.Creature("Fixture Source", "", 2, 2).WithAbility(modal).Build(), game.Alice));
    }
}
