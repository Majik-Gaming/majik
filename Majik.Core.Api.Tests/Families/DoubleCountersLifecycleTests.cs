using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Stack;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class DoubleCountersLifecycleTests
{
    [Theory]
    [InlineData(2, "source", 4)]
    [InlineData(4, "copy", 8)]
    [InlineData(4, "control", 2)]
    [InlineData(4, "type", 2)]
    [InlineData(4, "phase", 2)]
    [InlineData(4, "blink", 2)]
    [InlineData(4, "depart", 2)]
    public async Task AStackedTriggerUsesItsOwnLegalTargets(int seats, string change, int expected)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        game.SetTurn(you);
        var target = (Permanent)game.Place(you, change == "type" ? "Grizzly Bears" : "Sol Ring");
        var source = (Permanent)game.Place(you, "Chief Miles O'Brien");
        game.Script(you).QueueTargets([target]);
        using (game.Game.EnterScope())
        {
            CountersService.Add(target, CounterType.Charge, 2);
            Assert.Equal(2, Fx.DrawCardsForTests(you, 2).Count);
            Assert.True(await game.Services.Triggers.PutPendingTriggersOnStackAsync(you,
                game.Players.ToDictionary(seat => seat, seat => (IPlayerAgent)game.Script(seat)), game.Context()));
        }
        var stack = game.Services.Stack;
        var entry = Assert.Single(stack.TargetableEntries().OfType<StackEntry>());
        Assert.IsType<TriggeredAbility>(entry.Object);
        using (game.Game.EnterScope())
        {
            switch (change)
            {
                case "source":
                    game.Leave(source, ZoneType.Graveyard);
                    break;
                case "copy":
                    Assert.NotNull(OntoTheStack.TryCopyTrigger(stack, entry, you, game.Services.EventBus));
                    game.Leave(source, ZoneType.Graveyard);
                    break;
                case "control":
                    game.Services.Effects.Register(ControlEffects.Gain(target, game.Bob));
                    break;
                case "type":
                    game.Services.Effects.Register(TypeEffects.NotACreature(target));
                    break;
                case "phase":
                    PhaseGroups.Apply([target], []);
                    break;
                case "blink":
                    game.Services.Zones.MoveCard(target, ZoneType.Battlefield, ZoneType.Exile);
                    game.Services.Zones.MoveCard(target, ZoneType.Exile, ZoneType.Battlefield, you);
                    CountersService.Add(target, CounterType.Charge, 2);
                    break;
                case "depart":
                    game.Game.Leave(you, LeaveReason.Conceded);
                    break;
            }
        }
        var added = game.Record<CounterAddedEvent>();
        await game.ResolveAsync();
        Assert.Equal(change == "copy" ? 2 : change == "source" ? 1 : 0, added.Count);
        if (change != "depart") Assert.Equal(expected, target.Counters.Count(CounterType.Charge));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public async Task GroupPlacementsAreCountedBeforeReplacementAndAnnouncedAfterCommit(int size)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        var you = game.Alice;
        var frame = TriggerProductGame.Frame(DoubleCountersInAGameTests.Head,
            "double the number of each kind of counter on each creature you control");
        var source = CardDefinition.Creature("Fixture Artificer", "", 2, 4).WithAbility(frame).Build();
        game.Place(you, (Card)DefinitionBuild.Build(source, you));
        var group = Enumerable.Range(0, size).Select(_ => TriggerEventGame.Creature(game, you)).ToArray();
        using (game.Game.EnterScope())
            foreach (var creature in group)
            {
                CountersService.Add(creature, CounterType.PlusOnePlusOne, 2);
                CountersService.Add(creature, CounterType.Charge, 1);
            }
        game.Place(you, "Doubling Season");

        var inspected = 0;
        game.Services.Replacements.Register(new LambdaReplacement<CounterAddIntent>((_, _) =>
        {
            inspected++;
            if (size > 0) Assert.Equal(2, group[0].Counters.Count(CounterType.PlusOnePlusOne));
            return false;
        }, (intent, _) => intent));
        var events = game.Record<CounterAddedEvent>();
        var announced = false;
        game.Services.EventBus.Subscribe<CounterAddedEvent>(_ =>
        {
            if (announced) return;
            announced = true;
            Assert.All(group, creature =>
            {
                Assert.Equal(6, creature.Counters.Count(CounterType.PlusOnePlusOne));
                Assert.Equal(3, creature.Counters.Count(CounterType.Charge));
            });
        });

        game.SetTurn(you);
        using (game.Game.EnterScope()) Assert.Equal(2, Fx.DrawCardsForTests(you, 2).Count);
        await game.ResolveAsync();

        Assert.Equal(size * 2, events.Count);
        Assert.InRange(inspected, size * 2, size * 8);
        foreach (var recipient in group)
            Assert.Contains(events, e => e.Target == recipient && e.CounterType == CounterType.Charge && e.Amount == 2);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ThePlacementEitherStationsTheSpacecraftOrIsProhibited(bool prohibited)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        var you = game.Alice;
        game.SetTurn(you);
        var ship = CardDefinition.Artifact("Fixture Spacecraft", "{1}").WithSubtypes(Cards.Types.CardSubtype.Spacecraft)
            .WithStationSymbol(4, new StationCreature(3, 3)).Build();
        var target = (Permanent)game.Place(you, DefinitionBuild.Build(ship, you));
        game.Place(you, "Chief Miles O'Brien");
        using (game.Game.EnterScope()) CountersService.Add(target, CounterType.Charge, 2);
        if (prohibited) game.Place(game.Bob, "Solemnity");
        var placements = game.Record<CounterAddedEvent>();
        game.Script(you).QueueTargets([target]);
        using (game.Game.EnterScope()) Assert.Equal(2, Fx.DrawCardsForTests(you, 2).Count);
        await game.ResolveAsync();

        Assert.Equal(!prohibited, target.IsEffectivelyCreature());
        Assert.Equal(prohibited ? 2 : 4, target.Counters.Count(CounterType.Charge));
        Assert.Equal(prohibited ? 0 : 1, placements.Count);
    }

    [Fact]
    [SecondEffectCase]
    public async Task VorinclexDoublesTheCountersChiefMilesOBrienAdds()
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        var you = game.Alice;
        game.SetTurn(you);
        var target = (Permanent)game.Place(you, "Grizzly Bears");
        game.Place(you, "Chief Miles O'Brien");
        using (game.Game.EnterScope()) CountersService.Add(target, CounterType.PlusOnePlusOne, 2);
        await ScenarioKit.PutReplacement(game, you, "Vorinclex, Monstrous Raider");
        var placements = game.Record<CounterAddedEvent>();
        game.Script(you).QueueTargets([target]);
        using (game.Game.EnterScope()) Assert.Equal(2, Fx.DrawCardsForTests(you, 2).Count);
        await game.ResolveAsync();

        Assert.Equal(6, target.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(4, Assert.Single(placements).Amount);
    }

    [Fact]
    public async Task DeepglowSkateAndOrdinaryPlacementUseBothPlayersReplacements()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var you = game.Alice;
        var ours = (Permanent)game.Place(you, "Grizzly Bears");
        var theirs = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var oursComparison = (Permanent)game.Place(you, "Hill Giant");
        var theirsComparison = (Permanent)game.Place(game.Bob, "Hill Giant");
        var kind = CounterType.PlusOnePlusOne;
        using (game.Game.EnterScope())
            foreach (var permanent in new[] { ours, theirs, oursComparison, theirsComparison })
                CountersService.Add(permanent, kind, 4);

        await ScenarioKit.PutReplacement(game, you, "Doubling Season");
        await ScenarioKit.PutReplacement(game, game.Bob, "Vorinclex, Monstrous Raider");
        using (game.Game.EnterScope())
            CountersService.AddTogether([oursComparison, theirsComparison], kind, 4, you);
        game.Script(you).QueueTargets([ours, theirs]);
        var placements = game.Record<CounterAddedEvent>();
        await game.EnterAsync(you, "Deepglow Skate");
        await game.ResolveAsync();

        Assert.Equal(8, ours.Counters.Count(kind));
        Assert.Equal(6, theirs.Counters.Count(kind));
        Assert.Equal(oursComparison.Counters.Count(kind), ours.Counters.Count(kind));
        Assert.Equal(theirsComparison.Counters.Count(kind), theirs.Counters.Count(kind));
        Assert.Equal(2, placements.Count);
        Assert.Contains(placements, placed => placed.Target == theirs && placed.CounterType == kind && placed.Amount == 2);
    }

    [Fact]
    public async Task AKindIntroducedByAReplacementIsNotDoubled()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var you = game.Alice;
        game.SetTurn(you);
        var target = (Permanent)game.Place(you, "Grizzly Bears");
        game.Place(you, "Chief Miles O'Brien");
        using (game.Game.EnterScope()) CountersService.Add(target, CounterType.PlusOnePlusOne, 2);
        game.Services.Replacements.Register(new LambdaReplacement<CounterAddIntent>(
            (intent, _) => intent.Target == target && intent.Type == CounterType.PlusOnePlusOne,
            (intent, _) =>
            {
                CountersService.Add(target, CounterType.Charge, 3);
                return intent;
            }));
        var placements = game.Record<CounterAddedEvent>();
        game.Script(you).QueueTargets([target]);
        using (game.Game.EnterScope()) Assert.Equal(2, Fx.DrawCardsForTests(you, 2).Count);
        await game.ResolveAsync();

        Assert.Equal(4, target.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(3, target.Counters.Count(CounterType.Charge));
        Assert.Equal(2, placements.Count);
    }

    [Theory]
    [InlineData("enchanted creature")]
    [InlineData("equipped creature")]
    public async Task DoublingOneKindOnTheAttachedCreatureLeavesItsOtherCounters(string subject)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var you = game.Alice;
        game.SetTurn(you);
        var target = (Permanent)game.Place(you, "Grizzly Bears");
        var frame = TriggerProductGame.Frame(DoubleCountersInAGameTests.Head, $"double the number of time counters on {subject}");
        var builder = subject == "enchanted creature"
            ? CardDefinition.Enchantment("Fixture Aura", "").WithSubtypes(Cards.Types.CardSubtype.Aura)
                .WithAbility(new CardText.Families.EnchantCreatureFamily.EnchantCreatureDef())
            : CardDefinition.Artifact("Fixture Equipment", "").WithSubtypes(Cards.Types.CardSubtype.Equipment);
        var attachment = (Permanent)game.Place(you, DefinitionBuild.Build(builder.WithAbility(frame).Build(), you));
        using (game.Game.EnterScope())
        {
            attachment.AttachTo(target);
            CountersService.Add(target, CounterType.Time, 2);
            CountersService.Add(target, CounterType.PlusOnePlusOne, 3);
            Assert.Equal(2, Fx.DrawCardsForTests(you, 2).Count);
        }
        var placements = game.Record<CounterAddedEvent>();
        await game.ResolveAsync();

        Assert.Equal(4, target.Counters.Count(CounterType.Time));
        Assert.Equal(3, target.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(CounterType.Time, Assert.Single(placements).CounterType);
    }

    [Fact]
    public Task TheTriggerProofPlaysHydrasGrowthUpkeepWithAnAttachedSource()
    {
        var card = EmbeddedCardRepository.Shared.GetByName("Hydra's Growth")!;
        var line = PrintedLines.Of(card).Single(printed =>
            printed.Text.StartsWith("At the beginning of your upkeep", StringComparison.Ordinal));
        var family = new CardText.Families.TriggeredLineFamily();
        var reading = Assert.IsType<LineReading>(family.Read(card, line));
        return ProofRunner.For(new TriggeredLineProof()).Baseline(reading);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsPassOnEmptyAndHarmfulActivationsAndChooseTheLargestUsefulTarget(bool client)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var you = game.Alice;
        var source = (Permanent)game.Place(you, "Vorel of the Hull Clade");
        source.ClearSummoningSickness();
        var harmed = (Permanent)game.Place(you, "Hill Giant");
        Counter(harmed, CounterType.Stun, 2);
        IPlayerAgent agent = client
            ? new Majik.Bot.BotPlayerAgent(you, new Majik.Bot.BotConfig("Default", Strategy: "heuristic", RandomSeed: 1))
            : new HeuristicBotAgent();
        game.SetAgent(you, agent);
        game.AddMana(you, "GU");

        Assert.IsNotType<PriorityAction.ActivateAbility>(await agent.ChoosePriorityActionAsync(game.Context(you)));
        var small = (Permanent)game.Place(you, "Grizzly Bears");
        var large = (Permanent)game.Place(you, "Silvercoat Lion");
        Counter(small, CounterType.PlusOnePlusOne, 1);
        Counter(large, CounterType.PlusOnePlusOne, 3);

        var action = Assert.IsType<PriorityAction.ActivateAbility>(await agent.ChoosePriorityActionAsync(game.Context(you)));
        Assert.True(await game.ActAsync(you, action));
        await game.ResolveAsync();

        Assert.Equal(6, large.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(1, small.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(2, harmed.Counters.Count(CounterType.Stun));

        void Counter(Permanent permanent, CounterType kind, int amount)
        {
            using var scope = game.Game.EnterScope();
            CountersService.Add(permanent, kind, amount);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsCastACreatureBeforePayingFiveManaForOneExtraCounter(bool client)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var you = game.Alice;
        var bill = (Permanent)game.Place(you, "Bristly Bill, Spine Sower");
        var bear = (Permanent)game.Place(you, "Grizzly Bears");
        var next = game.Place(you, "Hill Giant", ZoneType.Hand);
        for (var i = 0; i < 4; i++) game.Place(you, "Forest");
        game.Place(you, "Mountain");
        game.SetTurn(you);
        using (game.Game.EnterScope()) CountersService.Add(bear, CounterType.PlusOnePlusOne, 1);
        IPlayerAgent agent = client
            ? new Majik.Bot.BotPlayerAgent(you, new Majik.Bot.BotConfig("Default", Strategy: "heuristic", RandomSeed: 1))
            : new HeuristicBotAgent();
        game.SetAgent(you, agent);

        Assert.False(NamedCounterTargetPolicy.Worth(bill.EffectiveAbilities.OfType<IActivatedAbility>().Single(),
            game.Context(you)));
        var choice = await agent.ChoosePriorityActionAsync(game.Context(you));

        Assert.Same(next, Assert.IsType<PriorityAction.CastSpell>(choice).Card);
    }
}
