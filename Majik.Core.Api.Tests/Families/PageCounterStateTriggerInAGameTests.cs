using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Api.Tests.Families.PutCountersCostInAGameTests;

namespace Majik.Core.Api.Tests.Families;

/// <summary>CR 603.8: "When there are four or more page counters on this artifact, exile it. If you do, you gain 4 life."
/// The state trigger of Mazemind Tome, whole, at two and four seats.</summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class PageCounterStateTriggerInAGameTests
{
    private const string Tome = "Mazemind Tome";
    private const string TriggerFamily = "line." + TriggeredLineFamily.FamilyName;
    private const string Partition = SelfCounterStateRow.Name;
    private const int Seed = 352461831;

    public static TheoryData<LineReading> StateReadings() => TriggeredPartitionGame.Readings(Partition);

    private static TestGame Seats(int seats)
    {
        var game = new TestGame(carol: seats > 2 ? new() : null, dave: seats > 3 ? new() : null);
        game.SetTurn(game.Alice);
        foreach (var player in game.Players)
            for (var i = 0; i < 4; i++) game.Place(player, "Island", ZoneType.Library);
        return game;
    }

    private static Permanent Placed(TestGame game, Player player, int pages)
    {
        var tome = game.Place(player, Tome);
        if (pages > 0) Pages(game, (Permanent)tome, pages);
        return (Permanent)tome;
    }

    private static void Pages(TestGame game, Permanent tome, int count, bool byEffect = false)
    {
        using var scope = game.Game.EnterScope();
        CountersService.Add(tome, CounterType.Page, count, byEffect: byEffect);
    }

    /// <summary>The triggered abilities put on the stack from here on.</summary>
    private static List<TriggeredAbility> Stacked(TestGame game)
    {
        var stacked = new List<TriggeredAbility>();
        game.Services.EventBus.Subscribe<StackObjectAddedEvent>(e =>
        {
            if (e.StackObject is TriggeredAbility firing) stacked.Add(firing);
        });
        return stacked;
    }

    private static List<TriggeredAbility> Firings(TestGame game) =>
        game.Services.Stack.GetAll().OfType<TriggeredAbility>().ToList();

    /// <summary>Runs <paramref name="at"/> the first time <paramref name="player"/> receives priority, and says it ran.</summary>
    private static Func<bool> WhenFirstGiven(TestGame game, Player player, Func<PriorityAction?> at)
    {
        var ran = false;
        game.Script(player).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            ran = true;
            return at() ?? PriorityAction.Pass;
        });
        return () => ran;
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    public async Task TheFourthPagePaidStacksTheTriggerAboveTheActivation(int seats, bool draw)
    {
        using var game = Seats(seats);
        var tome = Placed(game, game.Alice, 3);
        game.AddMana(game.Alice, "2");
        var seen = WhenFirstGiven(game, game.Alice, () =>
        {
            game.Services.Stack.Count.Should().Be(2);
            var trigger = game.Services.Stack.Top.Should().BeOfType<TriggeredAbility>().Subject;
            trigger.Source.Should().BeSameAs(tome);
            tome.Zone.Should().Be(ZoneType.Battlefield);
            return null;
        });

        (await game.ActivateAsync(game.Alice, draw ? Draw(tome) : Scry(tome))).Should().BeTrue();
        await game.ResolveAsync();

        seen().Should().BeTrue();
        tome.Zone.Should().Be(ZoneType.Exile);
        game.Alice.LifeTotal.Should().Be(24);
        game.Alice.Zones.Hand.Count.Should().Be(draw ? 1 : 0, "the activation still resolves once its source is gone");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void ThreePagesDoNothing(int seats)
    {
        using var game = Seats(seats);
        var tome = Placed(game, game.Alice, 3);
        game.CheckStateBasedActions();
        game.Services.Triggers.PendingCount.Should().Be(0);
        tome.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    public async Task CounteredItTriggersAgainOnlyWhileTheCountersAreStillThere(int seats, bool removed)
    {
        using var game = Seats(seats);
        var fired = Stacked(game);
        var tome = Placed(game, game.Alice, 0);
        var counter = game.Place(game.Bob, "Tale's End", ZoneType.Hand);
        game.AddMana(game.Bob, "1U");
        var seen = WhenFirstGiven(game, game.Bob, () =>
        {
            var stack = game.Services.Stack;
            Firings(game).Should().ContainSingle();
            if (removed)
            {
                using var scope = game.Game.EnterScope();
                CountersService.Remove(tome, CounterType.Page, 4);
            }
            game.Script(game.Bob).QueueTargets([new StackEntry(stack.Top!, stack.TopEntryId!.Value)]);
            return new PriorityAction.CastSpell(counter, []);
        });
        Pages(game, tome, 4);
        game.CheckStateBasedActions();

        await game.ResolveAsync();

        seen().Should().BeTrue();
        counter.Zone.Should().Be(ZoneType.Graveyard);
        fired.Should().HaveCount(removed ? 1 : 2);
        tome.Zone.Should().Be(removed ? ZoneType.Battlefield : ZoneType.Exile);
        game.Alice.LifeTotal.Should().Be(removed ? 20 : 24);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CountersRemovedInResponseDoNotStopTheExile(int seats)
    {
        using var game = Seats(seats);
        var fired = Stacked(game);
        var tome = Placed(game, game.Alice, 0);
        var seen = WhenFirstGiven(game, game.Alice, () =>
        {
            using var scope = game.Game.EnterScope();
            CountersService.Remove(tome, CounterType.Page, 4);
            return null;
        });
        Pages(game, tome, 4);
        game.CheckStateBasedActions();

        await game.ResolveAsync();

        seen().Should().BeTrue();
        fired.Should().ContainSingle();
        tome.Zone.Should().Be(ZoneType.Exile);
        game.Alice.LifeTotal.Should().Be(24);
    }

    // CR 400.7: the returned card is another object.
    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    public async Task BlinkedInResponseTheReturnedTomeIsNotExiledByTheOldFiring(int seats, bool filledAgain)
    {
        using var game = Seats(seats);
        var fired = Stacked(game);
        var tome = Placed(game, game.Alice, 0);
        var seen = WhenFirstGiven(game, game.Alice, () =>
        {
            game.Leave(tome, ZoneType.Exile);
            game.Enter(game.Alice, tome);
            // A new object with four pages has its own trigger, though the old one still waits to resolve.
            if (filledAgain) Pages(game, tome, 4);
            return null;
        });
        // CR 603.8, 400.7: both wait together. The new object's trigger does not wait for the old one to leave the stack.
        var both = WhenFirstGiven(game, game.Bob, () =>
        {
            Firings(game).Should().HaveCount(filledAgain ? 2 : 1);
            return null;
        });
        Pages(game, tome, 4);
        game.CheckStateBasedActions();

        await game.ResolveAsync();

        seen().Should().BeTrue();
        both().Should().BeTrue();
        fired.Should().HaveCount(filledAgain ? 2 : 1);
        tome.Zone.Should().Be(filledAgain ? ZoneType.Exile : ZoneType.Battlefield);
        game.Alice.LifeTotal.Should().Be(filledAgain ? 24 : 20);
    }

    // The firings of the old and the new object, copied into a fork and a fork of that fork.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AForkKeepsWhichObjectEachWaitingFiringIsOf(int seats)
    {
        using var game = Seats(seats);
        var tome = Placed(game, game.Alice, 4);
        game.CheckStateBasedActions();
        game.Leave(tome, ZoneType.Exile);
        game.Enter(game.Alice, tome);
        Pages(game, tome, 4);
        game.CheckStateBasedActions();
        game.Services.Triggers.PendingCount.Should().Be(2);

        var first = Fork(game.Game);
        var second = Fork(first.Game);
        second.State.IsComplete.Should().BeTrue();
        var there = (Permanent)second.State.CardMap[tome.InstanceId];
        using (second.Driver.Open())
        {
            second.Game.Services.StateBasedActions.CheckStateBasedActions(second.Game.Players,
                second.Game.Players.SelectMany(p => p.Zones.Battlefield.GetCards()).ToList());
            second.Game.Services.Triggers.PendingCount.Should().Be(2, "each object's trigger still waits (CR 603.8)");
            second.Driver.SetPosition(second.Game.Players[0], 1, StepStateType.PreCombatMain);
            for (var i = 0; i < 3; i++) await second.Driver.PriorityRoundAsync();
            there.Zone.Should().Be(ZoneType.Exile);
            second.Game.Players[0].LifeTotal.Should().Be(24);
        }

        tome.Zone.Should().Be(ZoneType.Battlefield);
        await game.ResolveAsync();
        tome.Zone.Should().Be(ZoneType.Exile);
        game.Alice.LifeTotal.Should().Be(24);
    }

    // CR 603.3a, 109.5: "you" is who controlled it as it triggered; the card goes to its owner's exile.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ControlChangedInResponseStillExilesItAndTheFirstControllerGains(int seats)
    {
        using var game = Seats(seats);
        var tome = Placed(game, game.Alice, 0);
        var seen = WhenFirstGiven(game, game.Alice, () =>
        {
            game.Services.Effects.Register(ControlEffects.Gain(tome, game.Bob));
            // CR 603.8, 400.7: it is the same object, whose trigger still waits.
            game.CheckStateBasedActions();
            game.Services.Triggers.PendingCount.Should().Be(0);
            return null;
        });
        Pages(game, tome, 4);
        game.CheckStateBasedActions();

        await game.ResolveAsync();

        seen().Should().BeTrue();
        tome.Zone.Should().Be(ZoneType.Exile);
        game.Alice.Zones.Exile.GetCards().Should().Contain(tome);
        game.Alice.LifeTotal.Should().Be(24);
        game.Bob.LifeTotal.Should().Be(20);
    }

    // CR 614.16: a doubler applies to counters an effect puts, not to a cost.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task DoubledCountersFromAnEffectReachFour(int seats)
    {
        using var game = Seats(seats);
        game.Place(game.Alice, "Doubling Season");
        var tome = Placed(game, game.Alice, 0);
        Pages(game, tome, 2, byEffect: true);
        tome.Counters.Count(CounterType.Page).Should().Be(4);

        await game.ResolveAsync();
        game.CheckStateBasedActions();
        await game.ResolveAsync();

        tome.Zone.Should().Be(ZoneType.Exile);
        game.Alice.LifeTotal.Should().Be(24);
    }

    // CR 603.3b: two that trigger together go on the stack in APNAP order and each pays its own controller.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TwoTomesTriggerTogetherInTurnOrder(int seats)
    {
        using var game = Seats(seats);
        var mine = Placed(game, game.Alice, 0);
        var theirs = Placed(game, game.Bob, 0);
        var seen = WhenFirstGiven(game, game.Alice, () =>
        {
            Firings(game).Should().HaveCount(2);
            game.Services.Stack.Top.Should().BeOfType<TriggeredAbility>().Which.Source.Should().BeSameAs(theirs);
            return null;
        });
        Pages(game, mine, 4);
        Pages(game, theirs, 4);
        game.CheckStateBasedActions();

        await game.ResolveAsync();

        seen().Should().BeTrue();
        game.Players.Select(p => p.LifeTotal).Should().Equal(game.Players.Select((_, i) => i < 2 ? 24 : 20));
    }

    // CR 707.2: a copy has no counters and the same ability, which watches the copy.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [ProvesFamily(TriggerFamily, Scenario.Copy, Partition = Partition)]
    public async Task ACopyHasItsOwnTrigger(int seats)
    {
        using var game = Seats(seats);
        var original = Placed(game, game.Alice, 3);
        game.Script(game.Alice).QueueFromBattlefield(original);
        var copy = (Permanent)await ScenarioKit.Cast(game, game.Alice, "Sculpting Steel", "{3}");
        await game.ResolveAsync();
        copy.Counters.Count(CounterType.Page).Should().Be(0);

        Pages(game, copy, 4);
        game.CheckStateBasedActions();
        await game.ResolveAsync();

        copy.Zone.Should().Be(ZoneType.Exile);
        original.Zone.Should().Be(ZoneType.Battlefield);
        game.Alice.LifeTotal.Should().Be(24);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ASavedGameWithTheTriggerStackedReplaysToTheSameState(int seats)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Position(seats).Facade;
        var tome = TomeOf(live);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var sub = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(Seed));
        var prompt = await Next(prompts);
        while (prompt.LegalActions?.ActivatableAbilities.Any(a => a.PermanentInstanceId == tome.InstanceId) != true)
            prompt = await Answer(live, prompts, prompt);
        prompt = await Answer(live, prompts, prompt, new ActivateAbilityCommand(tome.InstanceId, Draw(tome).Id));
        if (prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)))
            prompt = await Answer(live, prompts, prompt, new ChooseManaCommand([]));
        live.LiveStack.Count.Should().Be(2);
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var restored = Channel.CreateUnbounded<PromptDto>();
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var replay = await GameFacade.FromSnapshot(snapshot, () => Position(seats).Facade,
            f => f.SubscribePrompts(p => restored.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        var current = await Next(restored);
        while (restored.Reader.TryRead(out var later)) current = later;

        async Task<string> Resolve(GameFacade game, Channel<PromptDto> queue, PromptDto at)
        {
            var source = TomeOf(game, ZoneType.Battlefield);
            while (!game.LiveStack.IsEmpty) at = await Answer(game, queue, at, new PassPriorityCommand());
            source.Zone.Should().Be(ZoneType.Exile);
            game.Alice.LifeTotal.Should().Be(24);
            return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount);
        }
        (await Resolve(replay, restored, current)).Should().Be(await Resolve(live, prompts, prompt));
    }

    private static LiveTable Position(int seats)
    {
        var table = LiveTable.CreateWithRepository(EmbeddedCardRepository.Shared,
            [new Seat(Battlefield: ["Island", "Island", Tome]), .. Enumerable.Repeat(new Seat(), seats - 1)]);
        using var scope = table.Facade.Game.EnterScope();
        CountersService.Add(TomeOf(table.Facade), CounterType.Page, 3, byEffect: false);
        return table;
    }

    private static Permanent TomeOf(GameFacade game, ZoneType zone = ZoneType.Battlefield) =>
        (zone == ZoneType.Battlefield ? game.Alice.Zones.Battlefield.CardsView : game.Alice.Zones.Exile.GetCards())
            .OfType<Permanent>().Single(c => c.Name == Tome);

    private static Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> prompts, PromptDto at, GameCommand? command = null)
    {
        command ??= SnapshotReplayTests.NextCommand(game, at);
        await game.SubmitAsync(command with { PlayerId = at.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }

    [Theory]
    [MemberData(nameof(StateReadings))]
    [ProvesFamily(TriggerFamily, Scenario.Baseline, Partition = Partition)]
    public Task TheStateTriggerDoesWhatItsLineSays(LineReading reading) =>
        ProofRunner.For(new TriggeredLineProof()).Baseline(reading);

    [Fact]
    public async Task TheProofRejectsAnotherNumberCounterOrGain()
    {
        var reading = Assert.Single(FamilyRegistry.LineFamily(TriggeredLineFamily.FamilyName).LinesOf(Tome)).Reading;
        var runner = ProofRunner.For(new TriggeredLineProof());
        foreach (var changed in TriggeredPartitionGame.For(Partition)!.MutateReadings(reading))
            (await runner.Kills(reading, changed)).Should().BeTrue(changed.Parameters);
    }

    [Fact]
    [ProvesFamily(TriggerFamily, Scenario.ThreeSeats, Partition = Partition)]
    [ProvesFamily(TriggerFamily, Scenario.ControlChange, Partition = Partition)]
    public async Task AThirdSeatThatGainedControlIsTheOneWhoGains()
    {
        using var game = Seats(3);
        var tome = Placed(game, game.Alice, 0);
        game.Services.Effects.Register(ControlEffects.Gain(tome, game.Carol));
        Pages(game, tome, 4);
        game.CheckStateBasedActions();
        await game.ResolveAsync();
        game.Carol.LifeTotal.Should().Be(24);
        game.Alice.LifeTotal.Should().Be(20);
        game.Alice.Zones.Exile.GetCards().Should().Contain(tome);
    }

    [Fact]
    [ProvesFamily(TriggerFamily, Scenario.LastKnownInformation, Partition = Partition)]
    public async Task ATomeGoneBeforeResolutionGainsNothing()
    {
        using var game = Seats(3);
        var tome = Placed(game, game.Alice, 0);
        WhenFirstGiven(game, game.Alice, () =>
        {
            game.Leave(tome, ZoneType.Graveyard);
            return null;
        });
        Pages(game, tome, 4);
        game.CheckStateBasedActions();
        await game.ResolveAsync();
        tome.Zone.Should().Be(ZoneType.Graveyard);
        game.Alice.LifeTotal.Should().Be(20);
    }

    [Fact]
    [ProvesFamily(TriggerFamily, Scenario.Replacement, Partition = Partition)]
    public async Task AReplacementOfTheLifeGainAppliesToIt()
    {
        using var game = Seats(3);
        await ScenarioKit.PutReplacement(game, game.Alice, "Boon Reflection");
        var tome = Placed(game, game.Alice, 0);
        Pages(game, tome, 4);
        game.CheckStateBasedActions();
        await game.ResolveAsync();
        game.Alice.LifeTotal.Should().Be(28);
    }

    [Theory]
    [InlineData("When there are four or more page counters on this artifact, exile it. If you do, you gain 4 life and draw a card.")]
    [InlineData("When there are four or more page counters on this artifact, exile it. If you don't, you gain 4 life.")]
    [InlineData("When there are four or more page counters on this artifact, sacrifice it. If you do, you gain 4 life.")]
    [InlineData("When there are one or more page counters on this artifact, exile it. If you do, you gain 4 life.")]
    [InlineData("When there are four or more page counters on target artifact, exile it. If you do, you gain 4 life.")]
    [InlineData("Whenever there are four or more page counters on this artifact, exile it. If you do, you gain 4 life.")]
    [InlineData("When there are four or more page counters on this artifact, you may exile it. If you do, you gain 4 life.")]
    [InlineData("When there are four or more memory counters on this artifact, exile it. If you do, you gain 4 life.")]
    public void ALineWithOtherWordsStaysUnread(string line)
    {
        var card = new CardEntity { Name = "Source", TypeLine = "Artifact", OracleText = line };
        FamilyRegistry.LineFamily(TriggeredLineFamily.FamilyName).Read(card, line).Should().BeNull();
    }

    [Theory]
    [InlineData("When there are twenty or more charge counters on this artifact, exile it. If you do, you gain 4 life.")]
    [InlineData("When this artifact has three or more plague counters on it, exile it. If you do, you gain 3 life.")]
    public void EitherWayOfAskingPrintsBack(string line)
    {
        var card = new CardEntity { Name = "Source", TypeLine = "Artifact", OracleText = line };
        var family = FamilyRegistry.LineFamily(TriggeredLineFamily.FamilyName);
        var reading = family.Read(card, line);
        reading.Should().NotBeNull();
        family.TryRender(reading!).Should().Be(line);
    }

    private sealed class SelfCounterStateGame : TriggeredPartitionGame
    {
        internal override string Id => Partition;

        internal override Task Play(TestGame game, LineReading printed, TriggeredAbilityDef? frame)
        {
            var definition = CardDefinition.Artifact("Counter Witness", "{2}");
            if (frame is not null) definition.WithAbility(frame);
            var witness = (Permanent)game.Place(game.Alice, (Card)DefinitionBuild.Build(definition.Build(), game.Alice));
            return Verify(game, witness, TriggeredLineFamily.Frame(printed)!);
        }

        internal override Task PlayCard(TestGame game, Table table, string card)
        {
            var frame = FamilyRegistry.LineFamily(TriggeredLineFamily.FamilyName).LinesOf(card)
                .Select(line => TriggeredLineFamily.Frame(line.Reading)!).Single(f => f.When is TriggerDef.SelfCounterState);
            return Verify(game, table.Put(card), frame);
        }

        private static async Task Verify(TestGame game, Permanent source, TriggeredAbilityDef printed)
        {
            var when = (TriggerDef.SelfCounterState)printed.When;
            var gain = (QuantityDef.Fixed)((EffectDef.GainLife)((EffectDef.IfYouDo)printed.Effect).Then).Amount;
            var you = source.Controller!;
            var life = you.LifeTotal;
            using (game.Game.EnterScope()) CountersService.Add(source, when.Counter, when.AtLeast - 1, byEffect: false);
            game.CheckStateBasedActions();
            await game.ResolveAsync();
            source.Zone.Should().Be(ZoneType.Battlefield);
            using (game.Game.EnterScope()) CountersService.Add(source, when.Counter, 1, byEffect: false);
            game.CheckStateBasedActions();
            await game.ResolveAsync();
            source.Zone.Should().Be(ZoneType.Exile);
            you.LifeTotal.Should().Be(life + gain.Value);
        }

        internal override IEnumerable<string> Mutations(string line)
        {
            yield return line.Replace("four or more", "five or more", StringComparison.Ordinal);
            yield return line.Replace("four or more", "three or more", StringComparison.Ordinal);
            yield return line.Replace("page counters", "charge counters", StringComparison.Ordinal);
            yield return line.Replace("gain 4", "gain 3", StringComparison.Ordinal);
        }
    }
}
