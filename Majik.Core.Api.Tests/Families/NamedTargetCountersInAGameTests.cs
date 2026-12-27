using FluentAssertions;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Layers;
using Majik.Core.Players.Agents;
using Majik.Core.Stack;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
public sealed partial class NamedTargetCountersInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CoretapperPutsOneChargeCounterOnAnOpponentsNoncreatureArtifact(int seats)
    {
        using var game = Table(seats);
        var source = (Permanent)game.Place(game.Alice, "Coretapper");
        var target = (Permanent)game.Place(game.Players[^1], "Sol Ring");
        source.ClearSummoningSickness();
        var ability = Placement(source, 1);

        (await game.ActivateAsync(game.Alice, ability, target)).Should().BeTrue();
        source.IsTapped.Should().BeTrue();
        target.Counters.Count(CounterType.Charge).Should().Be(0);
        await game.ResolveAsync();

        target.Counters.Count(CounterType.Charge).Should().Be(1);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ASourceCanTargetItselfAndACopyKeepsTheOriginalTargets(int seats)
    {
        using var game = Table(seats);
        var source = (Permanent)game.Place(game.Alice, "Coretapper");
        source.ClearSummoningSickness();
        (await game.ActivateAsync(game.Alice, Placement(source, 1), source)).Should().BeTrue();
        var onStack = (StackActivation)game.Services.Stack.Top!;
        using (game.Game.EnterScope())
            OntoTheStack.CopyActivation(game.Services.Stack, onStack, game.Players[^1], game.Services.EventBus);
        await game.ResolveAsync();

        source.Counters.Count(CounterType.Charge).Should().Be(2);
    }

    [Theory]
    [InlineData(2, "loses type")]
    [InlineData(4, "loses type")]
    [InlineData(2, "blink")]
    [InlineData(4, "blink")]
    [InlineData(2, "countered")]
    [InlineData(4, "countered")]
    public async Task LosingTheTargetOrCounteringTheAbilityLeavesTheCostPaid(int seats, string response)
    {
        using var game = Table(seats);
        var source = (Permanent)game.Place(game.Alice, "Coretapper");
        source.ClearSummoningSickness();
        var target = (Permanent)game.Place(game.Bob, "Ornithopter");
        (await game.ActivateAsync(game.Alice, Placement(source, 1), target)).Should().BeTrue();

        using (game.Game.EnterScope())
        {
            if (response == "loses type")
                game.Services.Effects.Register(new DefinedStaticEffect(
                    ContinuousEffectDef.Of(Selector.Permanents(ObjectFilter.Named(target.Name)),
                        new LayerPart.Type(TypeChange.Remove(types: [CardType.Artifact]))), Layer.Type, source));
            else if (response == "blink")
            {
                var old = target.Ref;
                game.Services.Zones.MoveCard(target, ZoneType.Battlefield, ZoneType.Exile);
                game.Services.Zones.MoveCard(target, ZoneType.Exile, ZoneType.Battlefield, game.Bob);
                target.Ref.Should().NotBe(old);
            }
        }
        if (response == "countered")
            await ScenarioKit.Cast(game, game.Bob, "Stifle", "U", game.Services.Stack.Top!);
        await game.ResolveAsync();

        source.IsTapped.Should().BeTrue();
        target.Counters.Count(CounterType.Charge).Should().Be(0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ADepartureBeforeResolutionLeavesNoChargePlacement(bool controllerLeaves)
    {
        using var game = Table(4);
        var source = (Permanent)game.Place(game.Alice, "Coretapper");
        var target = (Permanent)game.Place(game.Carol, "Sol Ring");
        source.ClearSummoningSickness();
        (await game.ActivateAsync(game.Alice, Placement(source, 1), target)).Should().BeTrue();

        var departing = controllerLeaves ? game.Alice : game.Carol;
        var concession = game.Game.ConcedeWhenNextChecked(departing);
        var placed = game.Record<CounterAddedEvent>();
        await game.ResolveAsync();
        await concession.WaitAsync(HangGuard.Bound);

        departing.HasLost.Should().BeTrue();
        game.Services.Stack.Count.Should().Be(0);
        placed.Should().BeEmpty();
        if (!controllerLeaves) source.IsTapped.Should().BeTrue();
    }

    // CR 113.7a, 614.16, 616.1: one placement of the full number, even when the source paid by sacrificing itself.
    [Theory]
    [InlineData(2, "Doubling Season", 4)]
    [InlineData(4, "Doubling Season", 4)]
    [InlineData(2, "Winding Constrictor", 3)]
    [InlineData(4, "Winding Constrictor", 3)]
    [InlineData(2, "Solemnity", 0)]
    [InlineData(4, "Solemnity", 0)]
    public async Task TheReplacementSeesOnePlacementAfterTheSourceIsSacrificed(int seats, string replacement, int expected)
    {
        using var game = Table(seats);
        var source = (Permanent)game.Place(game.Alice, "Coretapper");
        var target = (Permanent)game.Place(game.Alice, "Sol Ring");
        game.Place(game.Alice, replacement);
        var placed = game.Record<CounterAddedEvent>();
        (await game.ActivateAsync(game.Alice, Placement(source, 2), target)).Should().BeTrue();
        source.Zone.Should().Be(ZoneType.Graveyard);
        placed.Should().BeEmpty();

        await game.ResolveAsync();

        target.Counters.Count(CounterType.Charge).Should().Be(expected);
        if (expected == 0) placed.Should().BeEmpty();
        else placed.Should().ContainSingle().Which.Amount.Should().Be(expected);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AnArtifactCanSpendTheChargeImmediatelyAndCountTheRestForMana(int seats)
    {
        using var game = Table(seats);
        var node = PrintedActivation(game, "Surge Node", 2);
        var charger = (Permanent)game.Place(game.Alice, "Coretapper");
        (await game.ActivateAsync(game.Alice, Placement(charger, 2), node)).Should().BeTrue();
        await game.ResolveAsync();
        node.Counters.Count(CounterType.Charge).Should().Be(2);

        var chalice = (Permanent)game.Place(game.Alice, "Everflowing Chalice");
        game.AddMana(game.Alice, "C");
        (await game.ActivateAsync(game.Alice, Placement(node, 1), chalice)).Should().BeTrue();
        node.Counters.Count(CounterType.Charge).Should().Be(1);
        await game.ResolveAsync();
        (await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(chalice,
            chalice.Abilities.OfType<IManaAbility>().Single()))).Should().BeTrue();
        game.Alice.ManaPool.Total.Should().Be(1);
    }

    [Theory]
    [InlineData(2, 0)]
    [InlineData(4, 1)]
    [InlineData(4, 100)]
    public async Task WarpCoreStationsOnlyTheAnnouncedSpacecraftEvenAfterChangingControl(int seats, int otherArtifacts)
    {
        using var game = Table(seats);
        game.SetTurn(game.Alice);
        var core = PrintedActivation(game, "Warp Core", 2);
        var ship = (Permanent)game.Place(game.Alice, "Type-03 Borg Vessel");
        using (game.Game.EnterScope())
            ship.Counters.Add(CounterType.Charge, 5);
        for (var i = 0; i < otherArtifacts; i++) game.Place(game.Players[^1], "Sol Ring");
        ship.IsEffectivelyCreature().Should().BeFalse();
        game.AddMana(game.Alice, "C");

        var charge = Placement(core, 2);
        charge.IsSorcerySpeed.Should().BeTrue();
        (await game.ActivateAsync(game.Alice, charge, ship)).Should().BeTrue();
        game.Script(game.Alice).TargetRequestsSeen[^1].LegalCandidates.Should().Equal(ship);
        using (game.Game.EnterScope())
            game.Services.Effects.Register(ControlEffects.Gain(core, game.Bob));
        await game.ResolveAsync();

        core.Controller.Should().BeSameAs(game.Bob);
        ship.Counters.Count(CounterType.Charge).Should().Be(7);
        ship.IsEffectivelyCreature().Should().BeTrue();
    }

    [Theory]
    [InlineData(2, "engine")]
    [InlineData(4, "engine")]
    [InlineData(2, "heuristic")]
    [InlineData(4, "heuristic")]
    public async Task BothBotsWaitForAnArtifactOfTheirOwnThatUsesTheCounter(int seats, string strategy)
    {
        using var game = Table(seats);
        var idle = (Permanent)game.Place(game.Alice, "Sol Ring");
        var opponent = (Permanent)game.Place(game.Players[^1], "Everflowing Chalice");
        var tube = PrintedActivation(game, "Jefferies Tube", 1);
        game.AddMana(game.Alice, "CC");
        var bot = Bot(game, strategy);
        game.SetAgent(game.Alice, bot);

        (await bot.ChoosePriorityActionAsync(game.Context(game.Alice))).Should().NotBeOfType<PriorityAction.ActivateAbility>();
        var useful = (Permanent)game.Place(game.Alice, "Everflowing Chalice");
        var action = (await bot.ChoosePriorityActionAsync(game.Context(game.Alice)))
            .Should().BeOfType<PriorityAction.ActivateAbility>().Subject;
        action.Ability.Source.Should().BeSameAs(tube);
        (await game.ActAsync(game.Alice, action)).Should().BeTrue();
        game.SetAgent(game.Alice, game.Script(game.Alice));
        await game.ResolveAsync();

        useful.Counters.Count(CounterType.Charge).Should().Be(2);
        idle.Counters.Count(CounterType.Charge).Should().Be(0);
        opponent.Counters.Count(CounterType.Charge).Should().Be(0);
    }

    [Theory]
    [InlineData(2, "engine")]
    [InlineData(4, "engine")]
    [InlineData(2, "heuristic")]
    [InlineData(4, "heuristic")]
    public async Task BothBotsTapCoretapperEachTurnAndKeepIt(int seats, string strategy)
    {
        using var game = Table(seats);
        game.SetTurn(game.Alice);
        var source = (Permanent)game.Place(game.Alice, "Coretapper");
        source.ClearSummoningSickness();
        var chalice = (Permanent)game.Place(game.Alice, "Everflowing Chalice");
        var bot = Bot(game, strategy);

        var action = (await bot.ChoosePriorityActionAsync(game.Context(game.Alice)))
            .Should().BeOfType<PriorityAction.ActivateAbility>().Subject;
        action.Ability.Should().BeSameAs(Placement(source, 1));
        game.SetAgent(game.Alice, bot);
        (await game.ActAsync(game.Alice, action)).Should().BeTrue();
        game.SetAgent(game.Alice, game.Script(game.Alice));
        await game.ResolveAsync();
        chalice.Counters.Count(CounterType.Charge).Should().Be(1);

        (await bot.ChoosePriorityActionAsync(game.Context(game.Alice))).Should().NotBeOfType<PriorityAction.ActivateAbility>(
            "the sacrifice would end the counters of every later turn");
    }

    // Adaptive Training Post spends three counters at a time.
    [Theory]
    [InlineData("engine", 0, false)]
    [InlineData("engine", 1, true)]
    [InlineData("engine", 3, false)]
    [InlineData("heuristic", 0, false)]
    [InlineData("heuristic", 1, true)]
    [InlineData("heuristic", 3, false)]
    public async Task ABotSacrificesTheSourceOnlyForCountersThatOpenAUse(string strategy, int held, bool sacrifices)
    {
        using var game = Table(4);
        game.SetTurn(game.Alice);
        var source = (Permanent)game.Place(game.Alice, "Coretapper");
        var post = (Permanent)game.Place(game.Alice, "Adaptive Training Post");
        using (game.Game.EnterScope())
        {
            source.Tap();
            if (held > 0) post.Counters.Add(CounterType.Charge, held);
        }

        var action = await Bot(game, strategy).ChoosePriorityActionAsync(game.Context(game.Alice));

        (action is PriorityAction.ActivateAbility chosen && chosen.Ability == Placement(source, 2)).Should().Be(sacrifices);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ASourceThatIsLeavingAnywayIsWorthSacrificing(int seats)
    {
        using var game = Table(seats);
        var source = (Permanent)game.Place(game.Alice, "Coretapper");
        game.Place(game.Alice, "Everflowing Chalice");
        NamedCounterTargetPolicy.Worth(Placement(source, 2), game.Context(game.Alice)).Should().BeFalse();

        await ScenarioKit.Cast(game, game.Bob, "Shatter", "1R", source);

        NamedCounterTargetPolicy.Worth(Placement(source, 2), game.Context(game.Alice)).Should().BeTrue();
    }

    private static IPlayerAgent Bot(TestGame game, string strategy) => strategy == "heuristic"
        ? new BotPlayerAgent(game.Alice, new BotConfig("Midrange", Strategy: "heuristic", RandomSeed: 183))
        : new HeuristicBotAgent();

    private static Permanent PrintedActivation(TestGame game, string name, int number)
    {
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        var line = PrintedLines.Of(card).Single(line => line.Number == number);
        var reader = new PutCountersActivationFamily();
        var reading = Assert.IsType<LineReading>(reader.Read(card, line.RecordText));
        var definition = CardDefinition.Artifact(name, card.ManaCost!)
            .WithAbility(reader.Define(reading)!.Value[0]).Build();
        return (Permanent)game.Place(game.Alice, DefinitionBuild.Build(definition, game.Alice));
    }

    private static ActivatedAbility Placement(Permanent source, int amount) => source.Abilities.OfType<ActivatedAbility>()
        .Single(ability => ability.Definition is ActivatedAbilityDef { Effect: EffectDef.PutCounters put } && put.Count == amount);

    private static TestGame Table(int seats)
    {
        var seat = new TestSeat(Deck: ["Plains", "Plains", "Plains", "Plains"]);
        return new TestGame(seat, seat, seats > 2 ? seat : null, dave: seats > 3 ? seat : null);
    }
}
