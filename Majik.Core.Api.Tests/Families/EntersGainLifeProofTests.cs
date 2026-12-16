using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
public sealed class EntersGainLifeProofTests(ITestOutputHelper output)
{
    private const string FamilyId = "line.enters-gain-life";
    private const string One = "1";
    private const string More = "more than 1";
    private const string Cleric = "Lone Missionary";
    private const string GeneratedCreature = "Amateur Hero";
    private const string Land = "Radiant Fountain";
    private const string TextLand = "Adventurer's Inn";
    private const string GeneratedLand = GeneratedGainLandsInAGameTests.Labs;
    private static EntersGainLifeProof Proof() => new();

    [Fact]
    public void AllOneFacePrintings_ReadAndRoundTripThroughOneFamily()
    {
        var family = FamilyRegistry.Reader<EntersGainLifeFamily>();
        var lines = FamilyCards.PoolLines().Where(c => LineText.HasOneFace(c.Card))
            .SelectMany(c => c.Lines.Select(l => (c.Card, l.RecordText,
                Normalised: SelfReference.Normalise(LineText.Bare(l.RecordText), c.Card))))
            .Where(l => Regex.IsMatch(l.Normalised, @"^When ~ enters, you gain [0-9]+ life\.$")).ToList();
        lines.Should().HaveCount(123);

        foreach (var (card, text, normalised) in lines)
        {
            var reading = Assert.IsType<LineReading>(family.Read(card, text));
            reading.Parameters.Should().Be(normalised.Split(' ')[5]);
            family.TryRender(reading).Should().Be(normalised);
        }
        FamilyRegistry.LineFamilies.Should().NotContain(f => f.Name == "land-enters-gain-life");
    }

    [Theory]
    [InlineData("When this creature enters, you gain 0 life.")]
    [InlineData("When this creature enters, you gain X life.")]
    [InlineData("When this creature enters, you gain 3 life and draw a card.")]
    [InlineData("When this creature enters, you gain 3 life and mill a card.")]
    [InlineData("When this creature enters, each opponent loses 3 life and you gain 3 life.")]
    [InlineData("When this creature enters, target opponent loses 3 life and you gain 3 life.")]
    [InlineData("When this creature enters, you gain 3 life for each creature you control.")]
    [InlineData("When this creature enters, you gain life equal to its power.")]
    [InlineData("When this creature enters, you gain life equal to your devotion to green.")]
    [InlineData("Whenever another creature you control enters, you gain 3 life.")]
    [InlineData("When this creature enters or dies, you gain 3 life.")]
    [InlineData("When this creature enters or leaves the battlefield, you gain 3 life.")]
    [InlineData("When this creature enters, if you control another Spirit, you gain 3 life.")]
    [InlineData("When this creature enters, you may gain 3 life.")]
    [InlineData("When this creature enters, each player gains 3 life.")]
    [InlineData("When this creature enters, each opponent gains 3 life.")]
    [InlineData("When this land enters, you gain 1 life for each Locus you control.")]
    public void OtherInstructions_DoNotReadAsThisFamily(string text) =>
        new EntersGainLifeFamily().Read(new CardEntity { Name = "Test", TypeLine = "Land Creature" }, text).Should().BeNull();

    [Theory]
    [InlineData("Colossal Badger")]
    [InlineData("Herbology Instructor")]
    [InlineData("Sagu Wildling")]
    [InlineData("Skyclave Cleric")]
    [InlineData("Twinmaw Stormbrood")]
    [InlineData("Exdeath, Void Warlock")]
    public void MultiFaceCards_AreOutsideTheReader(string name)
    {
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        LineText.HasOneFace(card).Should().BeFalse();
        PrintedLines.Of(card).Should().Contain(l => l.RecordText.Contains(" life.", StringComparison.Ordinal));
        PrintedLines.Of(card).Should().OnlyContain(l => new EntersGainLifeFamily().Read(card, l.RecordText) == null);
    }

    public static TheoryData<string> Readings()
    {
        var data = new TheoryData<string>();
        foreach (var reading in Proof().PoolReadings) data.Add(reading.Parameters);
        return data;
    }

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = One)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = More)]
    public Task Baseline_EveryPrintedAmount_ThroughTheDefinition(string amount) =>
        ProofRunner.For(Proof()).Baseline(new LineReading("enters-gain-life", amount, WholeLineFamily.OwnName));

    [Fact]
    public void ThePool_ExercisesEveryPrintedAmount() =>
        Proof().PoolReadings.Select(row => row.Parameters).Should().BeEquivalentTo(["1", "2", "3", "4", "5", "7", "10", "20"]);

    [Fact]
    public void EveryReadingAndItsFiveMutants_AreAudited()
    {
        var family = FamilyRegistry.Audited.Single(f => f.Id == FamilyId);
        var cells = FamilyRegistry.Cells.Where(c => c.Family == FamilyId).ToList();
        Benchmark.Within(TimeSpan.FromSeconds(30), () => Task.Run(async () =>
        {
            FamilyAudit.Cells([family], cells, FamilyRegistry.IsRealGame).Should().BeEmpty();
            (await FamilyAudit.Readings([family], cells)).Should().BeEmpty();
            (await FamilyAudit.Mutations([family])).Should().BeEmpty();
        }).GetAwaiter().GetResult(), elapsed => output.WriteLine($"8 readings and 40 mutants in {elapsed.TotalMilliseconds:F0} ms"));
    }

    [Theory]
    [InlineData(One)]
    [InlineData(More)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = One)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = More)]
    public Task ControlChange_EachCardEntersForSomeoneBesidesItsOwner(string partition) =>
        Proof().Sweep(partition, Variant.ControlChange, EntersGainLifeLinesInAGameTests.Plays, output);

    [Theory]
    [InlineData(One)]
    [InlineData(More)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = One)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = More)]
    public Task ThreeSeats_EachCardEntersForTheThirdSeat(string partition) =>
        Proof().Sweep(partition, Variant.ThreeSeats, EntersGainLifeLinesInAGameTests.Plays, output);

    [Theory]
    [InlineData(One)]
    [InlineData(More)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = One)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = More)]
    public Task Copy_EachCardEntersAsATokenCopy(string partition) =>
        Proof().Sweep(partition, Variant.Copy, EntersGainLifeLinesInAGameTests.Plays, output);

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = One)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = More)]
    public async Task LastKnownInformation_TheSourceLeftWithItsAbilityOnTheStack(int amount)
    {
        using var game = Table.New();
        var card = await game.EnterAsync(game.Alice, EntersGainLifeProof.Build(game.Alice, amount));
        AtPriority(game, card, () => game.Leave(card, ZoneType.Graveyard));
        await game.ResolveAsync();

        card.Zone.Should().Be(ZoneType.Graveyard);
        game.Alice.LifeTotal.Should().Be(20 + amount, "a firing exists independently of its source (CR 113.7a)");
        game.Bob.LifeTotal.Should().Be(20);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = One)]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = More)]
    public async Task Replacement_BoonReflectionDoublesTheGain(int amount)
    {
        using var scene = new Scene();
        var game = scene.Game;
        await ScenarioKit.PutReplacement(game, game.Alice, ScenarioKit.LifeGainReplacement);
        var life = game.Record<LifeChangedEvent>();
        await game.EnterAsync(game.Alice, EntersGainLifeProof.Build(game.Alice, amount));
        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(20 + 2 * amount, "the gain is doubled (CR 614.1a)");
        game.Bob.LifeTotal.Should().Be(20);
        life.Should().ContainSingle().Which.NewLife.Should().Be(20 + 2 * amount);
    }

    [Theory]
    [InlineData(false, Cleric, 4)]
    [InlineData(true, Cleric, 4)]
    [InlineData(false, GeneratedLand, 1)]
    public async Task TheTriggerKeepsItsController_WhenThePermanentChangesHands(bool fromTheRecord, string name, int amount)
    {
        using var scene = new Scene(seats: 3);
        var game = scene.Game;
        // The printed card's own build, and the family's record (EffectDef.GainLife), whose "you" is
        // the resolving ability's controller, not the source's controller at resolution.
        var card = (Permanent)(fromTheRecord
            ? await game.EnterAsync(game.Alice, EntersGainLifeProof.Build(game.Alice, amount))
            : await game.EnterAsync(game.Alice, name));
        AtPriority(game, card, () => game.Services.Effects.Register(ControlEffects.Gain(card, game.Bob)));
        await game.ResolveAsync();

        card.Controller.Should().BeSameAs(game.Bob);
        game.Players.Select(p => p.LifeTotal).Should().Equal([20 + amount, 20, 20], "CR 603.3a fixes the ability's controller");
    }

    [Theory]
    [InlineData(GeneratedLand, 1, true)]
    [InlineData(GeneratedLand, 1, false)]
    [InlineData(Cleric, 4, true)]
    [InlineData(Cleric, 4, false)]
    [InlineData(GeneratedCreature, 2, true)]
    [InlineData(GeneratedCreature, 2, false)]
    public async Task Concession_OnlyRemovesTheTriggerIfItsControllerLeaves(string name, int amount, bool controllerLeaves)
    {
        using var scene = new Scene(seats: 3);
        var game = scene.Game;
        var card = controllerLeaves ? await game.EnterAsync(game.Alice, name)
            : ControlledNotOwned.Put(game, game.Bob, game.Carol!, name);
        var leaving = controllerLeaves ? game.Alice : game.Bob;
        Task? concession = null;
        var life = game.Record<LifeChangedEvent>();
        AtPriority(game, card, () => concession = game.Game.ConcedeWhenNextChecked(leaving));
        await game.ResolveAsync();
        await Assert.IsAssignableFrom<Task>(concession).WaitAsync(HangGuard.Bound);

        game.Game.Departures.Should().ContainSingle().Which.Player.Should().BeSameAs(leaving);
        game.Players.SelectMany(p => p.Zones.Battlefield.GetCards()).Should().NotContain(card, "its owner left (CR 800.4a)");
        game.Services.Stack.GetAll().Should().BeEmpty();
        game.Players.Select(p => p.LifeTotal).Should().Equal(20, 20, controllerLeaves ? 20 : 20 + amount);
        if (controllerLeaves) life.Should().BeEmpty();
        else life.Should().ContainSingle().Which.Player.Should().BeSameAs(game.Carol);
        game.Game.Standing.Winner.Should().BeNull("two seats are still playing");
    }

    [Theory]
    [InlineData(Cleric, 4)]
    [InlineData(GeneratedCreature, 2)]
    public async Task CloneEntersWithTheCopiedTrigger_AndTheOriginalDoesNotTriggerAgain(string name, int amount)
    {
        using var game = Table.New();
        var original = game.Place(game.Bob, name);
        game.Script(game.Alice).QueueFromPile(original);
        var clone = (Permanent)await ScenarioKit.Cast(game, game.Alice, "Clone", "3U");
        var life = game.Record<LifeChangedEvent>();
        await game.ResolveAsync();

        clone.Zone.Should().Be(ZoneType.Battlefield);
        clone.GetEffectiveName().Should().Be(name, "CR 707.2 copies printed characteristics");
        game.Alice.LifeTotal.Should().Be(20 + amount);
        game.Bob.LifeTotal.Should().Be(20);
        life.Should().ContainSingle().Which.Player.Should().BeSameAs(game.Alice);
    }

    [Theory]
    [InlineData(Cleric, 4)]
    [InlineData(GeneratedCreature, 2)]
    [InlineData(GeneratedLand, 1)]
    public async Task LeavingAndReturning_TriggersForEachObject(string name, int amount)
    {
        using var game = Table.New();
        var life = game.Record<LifeChangedEvent>();
        var card = await game.EnterAsync(game.Alice, name);
        var first = card.Ref;
        AtPriority(game, card, () =>
        {
            game.Leave(card, ZoneType.Exile);
            game.Services.Zones.MoveCard(card, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
        });
        await game.ResolveAsync();

        card.Ref.Should().NotBe(first, "it reentered as a new object (CR 400.7)");
        life.Select(e => e.NewLife).Should().Equal(20 + amount, 20 + 2 * amount);
        game.Alice.LifeTotal.Should().Be(20 + 2 * amount);
    }

    [Fact]
    public async Task SimultaneousCopies_TwoOrderedEntryTriggers_AndTwoPridemateTriggers()
    {
        using var game = Table.New();
        var original = (Permanent)game.Place(game.Bob, Cleric);
        var pridemate = (Permanent)game.Place(game.Alice, "Ajani's Pridemate");
        var added = game.Record<StackObjectAddedEvent>();
        var moved = game.Record<CardMovedEvent>();
        var life = game.Record<LifeChangedEvent>();
        IReadOnlyList<Permanent> copies;
        using (game.Game.EnterScope())
            copies = TokenFactory.CreateCopies(original, game.Alice, 2, game.Services.Zones);
        copies.Should().HaveCount(2);
        var batch = moved.Where(e => e.ToZone == ZoneType.Battlefield).Select(e => e.Simultaneous).ToList();
        batch.Should().HaveCount(2).And.OnlyContain(b => b != null);
        batch[0].Should().BeSameAs(batch[1]);
        var occurrences = game.Services.Triggers.QueuedSince(0);
        occurrences.Select(t => t.Source).Should().Equal(copies);
        game.Script(game.Alice).QueueTriggerOrder(occurrences.Reverse().ToArray());
        life.Should().BeEmpty();
        await game.ResolveAsync();

        var firings = added.Select(e => e.StackObject).OfType<ITriggeredAbility>().Select(t => t.Source).ToList();
        firings.Where(source => copies.Contains(source)).Should().Equal(copies.Reverse(), "CR 603.3b lets Alice order her two triggers");
        firings.Count(source => ReferenceEquals(source, pridemate)).Should().Be(2);
        life.Select(e => e.NewLife).Should().Equal([24, 28], "CR 119.9 treats the gains as two events");
        pridemate.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(2);
    }

    [Fact]
    public async Task CantGainLife_ResolvesWithoutLifeOrPridemateTriggers()
    {
        using var game = Table.New();
        var pridemate = (Permanent)game.Place(game.Alice, "Ajani's Pridemate");
        await ScenarioKit.PutReplacement(game, game.Bob, "Rampaging Ferocidon");
        var life = game.Record<LifeChangedEvent>();
        var resolved = game.Record<StackObjectResolvedEvent>();
        var card = await game.EnterAsync(game.Alice, DefinitionBuild.Build(CardDefinition.Land("Fixture Fountain")
            .WithAbility(EntersGainLifeFamily.Ability(new LineReading("enters-gain-life", "2", WholeLineFamily.OwnName)))
            .Build(), game.Alice));
        await game.ResolveAsync();

        resolved.Should().ContainSingle(e => e.StackObject is ITriggeredAbility && ((ITriggeredAbility)e.StackObject).Source == card);
        game.Alice.LifeTotal.Should().Be(20, "CR 119.7 prohibits the gain");
        life.Should().BeEmpty();
        pridemate.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
    }

    [Fact]
    public async Task AnAuraOnAnotherSeatsCreature_GainsLifeForTheAurasController()
    {
        using var game = Table.New(Variant.ThreeSeats);
        var host = game.Place(game.Bob, "Hill Giant");
        // The pool's gain-life Auras still need their own full-card proofs (#4895).
        // Use the real cast and attachment of a playable Aura with the family frame as the fixture's only added line.
        var aura = (Permanent)game.Place(game.Alice, "Pacifism", ZoneType.Hand);
        var reading = new EntersGainLifeFamily().Read(new CardEntity { Name = aura.Name, TypeLine = "Enchantment — Aura" },
            "When this Aura enters, you gain 3 life.")!;
        EntersGainLifeFamily.Ability(reading).Materialize(new FrameBuildContext(aura,
            new CardBuildContext(game.Alice, null, game.Services), 0));
        game.AddMana(game.Alice, "1W");
        (await game.CastAsync(game.Alice, aura, host)).Should().BeTrue();
        await game.ResolveAsync();

        aura.AttachedTo.Should().BeSameAs(host);
        game.Players.Select(p => p.LifeTotal).Should().Equal([23, 20, 20], "CR 303.4 and 109.5 use the Aura's controller");
    }

    [Theory]
    [InlineData(Land)]
    [InlineData(GeneratedCreature)]
    [InlineData(TextLand)]
    [InlineData(GeneratedLand)]
    public Task AStackedGain_SurvivesSaveAndReplay(string name) => CheckStackedGain(name, compareBot: false);

    [Theory]
    [InlineData(Land)]
    [InlineData(GeneratedCreature)]
    [InlineData(TextLand)]
    [InlineData(GeneratedLand)]
    public Task AStackedGain_ResolvesInTheBotsCopy(string name) => CheckStackedGain(name, compareBot: true);

    private static async Task CheckStackedGain(string name, bool compareBot)
    {
        const int seed = 591;
        var expectedLife = name == GeneratedLand ? 21 : 22;
        GameFacade Position() => LiveTable.Create(
            new Seat(Hand: [name], Battlefield: name is Land or TextLand or GeneratedLand ? null : ["Plains", "Plains", "Plains"]),
            new Seat(), new Seat()).Facade;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var card = live.Alice.Zones.Hand.GetCards().Single(c => c.Name == name);
        using var stop = new CancellationTokenSource();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var sub = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await live.StartFullGameAsync(maxTurns: 2, rng: new GameRandom(seed), ct: stop.Token);
        try
        {
            var prompt = await Read(prompts.Reader);
            while (live.LiveStack.Top is not ITriggeredAbility)
            {
                prompt = await Answer(live, prompts.Reader, prompt, SetupCommand(prompt));
            }
            ((ITriggeredAbility)live.LiveStack.Top!).Source.Should().BeSameAs(card);
            live.Alice.LifeTotal.Should().Be(20);

            var forkState = compareBot ? await ResolveCopy(live) : null;

            var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
            var replayPrompts = Channel.CreateUnbounded<PromptDto>();
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            using var replay = await GameFacade.FromSnapshot(saved, Position,
                f => f.SubscribePrompts(p => replayPrompts.Writer.TryWrite(p)), stop.Token).WaitAsync(HangGuard.Bound);
            replay.LiveStack.Top.Should().BeAssignableTo<ITriggeredAbility>();
            var replayPrompt = await Read(replayPrompts.Reader);
            while (replayPrompts.Reader.TryRead(out var later)) replayPrompt = later;
            if (compareBot) (await ResolveCopy(replay)).Should().Be(forkState);

            var actual = await Finish(live, prompts.Reader, prompt);
            (await Finish(replay, replayPrompts.Reader, replayPrompt)).Should().Be(actual);
            if (compareBot) forkState.Should().Be(actual);
        }
        finally
        {
            await stop.CancelAsync();
        }

        async Task<string> ResolveCopy(GameFacade source)
        {
            var parent = Fork(source.Seats, source.LiveStack);
            var copy = Fork(parent.State.Players, parent.Game.Services.Stack);
            static SandboxGame Fork(IReadOnlyList<Majik.Core.Players.Player> players, Majik.Core.Stack.Stack stack) =>
                SandboxGame.From(players, new GameRandom(seed), _ => new ScriptedAgent { PlainAnswers = true }, liveStack: stack);
            copy.State.IsComplete.Should().BeTrue();
            var trigger = (ITriggeredAbility)copy.Game.Services.Stack.Top!;
            trigger.Controller.Should().BeSameAs(copy.State.Players[0]);
            ((ICard)trigger.Source).InstanceId.Should().Be(((ICard)((ITriggeredAbility)source.LiveStack.Top!).Source).InstanceId);
            using (copy.Driver.Open())
                await copy.Driver.PriorityRoundAsync().WaitAsync(HangGuard.Bound);
            copy.State.Players.Select(p => p.LifeTotal).Should().Equal(expectedLife, 20, 20);
            parent.State.Players[0].LifeTotal.Should().Be(20);
            parent.Game.Services.Stack.Count.Should().Be(1);
            source.Alice.LifeTotal.Should().Be(20);
            return StateFingerprint.Of(copy.State.Players, copy.State.Stack, copy.Game.Services.Triggers.PendingCount);
        }

        GameCommand SetupCommand(PromptDto prompt)
        {
            if (prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand))) return new ChooseManaCommand([]);
            if (prompt.PlayerId == live.Alice.Id && prompt.LegalActions is { } legal)
            {
                if (legal.PlayableLandIds.Contains(card.InstanceId)) return new PlayLandCommand(card.InstanceId);
                if (legal.CastableCardIds.Contains(card.InstanceId)) return LiveTable.Cast(card);
            }
            return SnapshotReplayTests.NextCommand(live, prompt);
        }

        static Task<PromptDto> Read(ChannelReader<PromptDto> reader) =>
            reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

        static async Task<PromptDto> Answer(GameFacade facade, ChannelReader<PromptDto> reader, PromptDto prompt, GameCommand command)
        {
            await facade.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
            return await Read(reader);
        }

        async Task<string> Finish(GameFacade facade, ChannelReader<PromptDto> reader, PromptDto prompt)
        {
            while (facade.LiveStack.Count != 0) prompt = await Answer(facade, reader, prompt, new PassPriorityCommand());
            facade.Seats.Select(p => p.LifeTotal).Should().Equal(expectedLife, 20, 20);
            return StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount);
        }
    }

    private static void AtPriority(TestGame game, Card card, Action action) =>
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            game.Services.Stack.Top.Should().BeAssignableTo<ITriggeredAbility>().Which.Source.Should().BeSameAs(card);
            action();
            return PriorityAction.Pass;
        });
}

public sealed class EntersGainLifeProof : WholeLineProof<EntersGainLifeFamily>
{
    private static readonly CardEntity Creature = new() { Name = "Fixture Cleric", TypeLine = "Creature — Cleric" };

    private static int Amount(LineReading node) => int.Parse(node.Parameters, CultureInfo.InvariantCulture);

    public override string PartitionOf(LineReading node) => Amount(node) == 1 ? "1" : "more than 1";

    protected override CardEntity Host(LineReading node) => Creature;

    public override void Arrange(LineReading node, Scene scene) { }

    internal static Card Build(Majik.Core.Players.Player owner, int amount) =>
        Build(owner, new LineReading("enters-gain-life", amount.ToString(CultureInfo.InvariantCulture), WholeLineFamily.OwnName));

    private static Card Build(Majik.Core.Players.Player owner, LineReading node, bool omitLine = false)
    {
        var definition = CardDefinition.Creature(Creature.Name, "", 2, 2);
        if (!omitLine) definition.WithAbility(EntersGainLifeFamily.Ability(node));
        return (Card)DefinitionBuild.Build(definition.Build(), owner);
    }

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        await scene.Game.EnterAsync(scene.You, Build(scene.You, node, omitLine));
        await scene.Game.ResolveAsync();
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        after[0].Life.Should().Be(before[0].Life + Amount(node));
        ScenarioKit.Unchanged(before, after, Enumerable.Range(1, after.Seats.Count - 1).ToArray());
    }

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node) =>
    [
        node with { Parameters = (Amount(node) + 1).ToString(CultureInfo.InvariantCulture) },
        node with { Parameters = (Amount(node) - 1).ToString(CultureInfo.InvariantCulture) },
    ];
}
