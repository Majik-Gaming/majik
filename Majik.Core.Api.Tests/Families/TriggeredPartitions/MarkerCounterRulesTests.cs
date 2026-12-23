using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The rules around the counters a marker-counter trigger puts on its source, played with the frames of the
/// pool's own lines.</summary>
public sealed class MarkerCounterRulesTests
{
    private const string Minus = "At the beginning of your upkeep, put a -1/-1 counter on this creature.";
    private const string Spore = "At the beginning of your upkeep, put a spore counter on this creature.";

    private static TriggeredAbilityDef Frame(string card, string line)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(card)!;
        var printed = PrintedLines.Of(row).Single(found => found.RecordText == line);
        var reading = new TriggeredLineFamily().Read(row, printed);
        reading.Should().NotBeNull($"{card}'s line is read");
        return TriggeredLineFamily.Frame((LineReading)reading!)!;
    }

    private static TriggeredAbilityDef MinusFrame() => Frame("Magmaroth", "At the beginning of your upkeep, put a -1/-1 counter on this creature.");

    private static TriggeredAbilityDef SporeFrame() => Frame("Deathspore Thallid", Spore);

    private static TriggeredAbilityDef FourChargeFrame() =>
        Frame("Starship Enterprise", "Landfall — Whenever a land you control enters, put four charge counters on Starship Enterprise.");

    private static Creature Source(TestGame game, Player controller, TriggeredAbilityDef frame, int power = 5, int toughness = 5,
        string name = "Fixture Source")
    {
        var definition = CardDefinition.Creature(name, "", power, toughness);
        definition.WithAbility(frame);
        return (Creature)game.Place(controller, (Card)DefinitionBuild.Build(definition.Build(), controller));
    }

    private static async Task Upkeep(TestGame game, Player player, int turn = 1)
    {
        game.SetTurn(player, turn: turn);
        await game.BeginStepAsync(StepStateType.Upkeep);
    }

    private static void Add(TestGame game, Permanent permanent, CounterType counter, int count)
    {
        using var scope = game.Game.EnterScope();
        permanent.Counters.Add(counter, count);
    }

    // CR 122.1: a marker has no effect of its own.
    [Fact]
    public async Task AMarkerGivesNoAbilityAndChangesNoSize()
    {
        using var game = new TestGame();
        var source = Source(game, game.Alice, SporeFrame());
        var abilities = source.Abilities.Count;

        await Upkeep(game, game.Alice);

        source.Counters.Count(CounterType.Spore).Should().Be(1);
        source.Abilities.Should().HaveCount(abilities);
        source.GetEffectivePower().Should().Be(5);
        source.GetEffectiveToughness().Should().Be(5);
        PutCountersEffectFamily.IsKeyword(CounterType.Spore).Should().BeFalse();
    }

    // CR 122.1a, 704.5q: +1/+1 and -1/-1 counters on one permanent are removed in pairs.
    [Theory]
    [InlineData(1, 0, 0)]
    [InlineData(2, 1, 0)]
    [InlineData(0, 0, 1)]
    public async Task CountersOfBothSignsAreRemovedInPairs(int plus, int plusLeft, int minusLeft)
    {
        using var game = new TestGame();
        var source = Source(game, game.Alice, MinusFrame());
        if (plus > 0) Add(game, source, CounterType.PlusOnePlusOne, plus);

        await Upkeep(game, game.Alice);

        source.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(plusLeft);
        source.Counters.Count(CounterType.MinusOneMinusOne).Should().Be(minusLeft);
        source.GetEffectiveToughness().Should().Be(5 + plusLeft - minusLeft);
    }

    // CR 122.1a, 704.5f, 400.7: toughness 0 from a counter puts the creature in the graveyard, where it has no counters.
    [Fact]
    public async Task ACounterThatMakesToughnessZeroPutsTheSourceIntoTheGraveyard()
    {
        using var game = new TestGame();
        var source = Source(game, game.Alice, MinusFrame(), 1, 1);

        await Upkeep(game, game.Alice);

        source.Zone.Should().Be(ZoneType.Graveyard);
        source.Counters.Count(CounterType.MinusOneMinusOne).Should().Be(0);
    }

    // CR 400.7: the object that returns is not the one that triggered.
    [Fact]
    public async Task ASourceThatLeavesAndReturnsBeforeResolutionIsGivenNothing()
    {
        using var game = new TestGame();
        var source = Source(game, game.Alice, SporeFrame());
        game.SetTurn(game.Alice);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.Upkeep, _ =>
        {
            using var scope = game.Game.EnterScope();
            game.Services.Zones.MoveCard(source, ZoneType.Battlefield, ZoneType.Exile);
            game.Services.Zones.MoveCard(source, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
            return PriorityAction.Pass;
        });

        await game.BeginStepAsync(StepStateType.Upkeep);

        source.Zone.Should().Be(ZoneType.Battlefield);
        source.Counters.Count(CounterType.Spore).Should().Be(0);
    }

    // CR 122.1: a permanent keeps its counters when another player gains control of it, and a copy has none (CR 707.2).
    [Fact]
    public async Task CountersStayThroughAControlChangeAndAreNotCopied()
    {
        using var game = new TestGame();
        var source = Source(game, game.Alice, SporeFrame());
        await Upkeep(game, game.Alice);

        using (game.Game.EnterScope()) game.Services.Effects.Register(Majik.Core.Effects.ControlEffects.Gain(source, game.Bob));
        await Upkeep(game, game.Bob, 2);

        source.Controller.Should().BeSameAs(game.Bob);
        source.Counters.Count(CounterType.Spore).Should().Be(2);
        using var scope = game.Game.EnterScope();
        var copy = TokenFactory.CreateCopies(source, game.Alice, zones: game.Services.Zones).Single();
        copy.Counters.Count(CounterType.Spore).Should().Be(0);
    }

    // CR 800.4a: the control effect ends with the player; the permanent keeps the counters they had its ability put on it.
    [Fact]
    public async Task APlayerWhoLeavesLeavesTheCountersTheirAbilityPut()
    {
        using var game = new TestGame(new(), new(), new());
        var source = Source(game, game.Bob, SporeFrame());
        using (game.Game.EnterScope()) game.Services.Effects.Register(Majik.Core.Effects.ControlEffects.Gain(source, game.Alice));
        await Upkeep(game, game.Alice);

        using (game.Game.EnterScope()) game.Alice.LoseLife(game.Alice.LifeTotal);
        await game.ResolveAsync();

        source.Controller.Should().BeSameAs(game.Bob);
        source.Counters.Count(CounterType.Spore).Should().Be(1);
    }

    // CR 614.17: what says counters can't be put stops a marker and a -1/-1 counter.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SolemnityStopsTheCounter(bool minus)
    {
        using var game = new TestGame();
        var source = Source(game, game.Alice, minus ? MinusFrame() : SporeFrame());
        game.Place(game.Bob, "Solemnity");

        await Upkeep(game, game.Alice);

        source.Counters.Count(minus ? CounterType.MinusOneMinusOne : CounterType.Spore).Should().Be(0);
    }

    // CR 614.16: a replacement on -1/-1 counters applies to this placement.
    [Fact]
    public async Task VizierOfRemediesTakesOneOffTheMinusCounters()
    {
        using var game = new TestGame();
        var source = Source(game, game.Alice, MinusFrame());
        game.Place(game.Alice, "Vizier of Remedies");

        await Upkeep(game, game.Alice);

        source.Counters.Count(CounterType.MinusOneMinusOne).Should().Be(0);
        source.GetEffectiveToughness().Should().Be(5);
    }

    // CR 614.16, 616.1: an effect that adds one counter applies once to an event of four.
    [Fact]
    public async Task WindingConstrictorAddsOneToTheWholeEvent()
    {
        using var game = new TestGame();
        var source = Source(game, game.Alice, FourChargeFrame(), name: "Starship Enterprise");
        game.Place(game.Alice, "Winding Constrictor");

        game.Enter(game.Alice, (Card)game.Place(game.Alice, "Forest", ZoneType.Hand));
        await game.ResolveAsync();

        source.Counters.Count(CounterType.Charge).Should().Be(5);
    }

    // CR 303.4, 109.5, 611.3a: the enchanted creature has the ability, so it is weakened in its own controller's upkeep, not in
    // the upkeep of the Aura's controller, and it keeps the counter when the Aura leaves.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ConsumingFervorWeakensTheCreatureInItsOwnControllersUpkeep(int seats)
    {
        const string fervor = "Consuming Fervor";
        CardPlayability.RefusedIn([fervor], EmbeddedCardRepository.Shared, seats).Should().BeEmpty();
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        using var game = new TestGame(seat, seat, seats == 4 ? seat : null, dave: seats == 4 ? seat : null, playersGame: true);
        var host = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.SetTurn(game.Alice, StepStateType.PreCombatMain);
        var aura = (Permanent)game.Place(game.Alice, fervor, ZoneType.Hand);
        game.AddMana(game.Alice, "R");
        (await game.CastAsync(game.Alice, aura, host)).Should().BeTrue();
        await game.ResolveAsync();
        aura.Zone.Should().Be(ZoneType.Battlefield);
        (host.GetEffectivePower(), host.GetEffectiveToughness()).Should().Be((5, 5));

        await Upkeep(game, game.Alice, 2);
        host.Counters.Count(CounterType.MinusOneMinusOne).Should().Be(0, "it is not Bob's upkeep");
        await Upkeep(game, game.Bob, 3);
        host.Counters.Count(CounterType.MinusOneMinusOne).Should().Be(1);
        aura.Counters.Count(CounterType.MinusOneMinusOne).Should().Be(0);
        (host.GetEffectivePower(), host.GetEffectiveToughness()).Should().Be((4, 4));

        game.Leave(aura, ZoneType.Graveyard);
        game.CheckStateBasedActions();
        (host.GetEffectivePower(), host.GetEffectiveToughness()).Should().Be((1, 1));
    }

    // CR 603.3: a fork taken with the ability on the stack, and a fork of that fork, resolve as the game does.
    [Fact]
    public async Task AForkAndItsForkResolveTheAbilityAsTheGameDoes()
    {
        using var game = new TestGame();
        var source = Source(game, game.Alice, MinusFrame());
        Add(game, source, CounterType.Charge, 2);
        SandboxGame? fork = null, nested = null;
        game.SetTurn(game.Alice);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.Upkeep, _ =>
        {
            fork = Fork(game.Game);
            nested = Fork(fork.Game);
            return PriorityAction.Pass;
        });

        await game.BeginStepAsync(StepStateType.Upkeep);

        source.Counters.Count(CounterType.MinusOneMinusOne).Should().Be(1);
        foreach (var copy in new[] { nested!, fork! })
        {
            var twin = (Permanent)copy.State.CardMap[source.InstanceId];
            twin.Counters.Count(CounterType.MinusOneMinusOne).Should().Be(0);
            twin.Counters.Count(CounterType.Charge).Should().Be(2);
            using var run = copy.Driver.Open();
            await copy.Driver.PriorityRoundAsync();
            twin.Counters.Count(CounterType.MinusOneMinusOne).Should().Be(1);
        }
    }

    private static SandboxGame Fork(Majik.Core.Game.Game game) =>
        SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
}
