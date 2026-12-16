using System.Globalization;
using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// #5962 — the proof of the landfall self-pump line family (CR 603.6a, 611.2c, 613.4c) in the six scenarios of line-shape proof
/// design 4.6, for a bonus that leaves toughness alone (+P/+0) and one that raises it (+P/+T), each with a card of the pool built
/// from its text (Remnant Elemental, Canopy Baloth). The five readings the pool prints are played, among them the front of a
/// modal double-faced card (CR 712.1), and so is every mutant of each.
/// </summary>
[Trait("Category", "Guard")]
public sealed class LandfallPumpProofTests(ITestOutputHelper output)
{
    private const string FamilyId = "line.landfall-pump";
    private const string PowerOnly = LandfallPumpFamily.PowerOnly;
    private const string Both = LandfallPumpFamily.PowerAndToughness;
    private const string PowerCard = "Remnant Elemental"; // 0/4, Reach, +2/+0
    private const string BothCard = "Canopy Baloth"; // 4/3, +2/+2

    private static LandfallPumpProof Proof() => new();

    // The words of the printed lines, not the reader's: "Landfall — Whenever a land you control enters, X gets +P/+T until end of turn."
    private static readonly Regex Printed = new(
        @"^(?<face>~: )?Landfall — Whenever a land you control enters, ~ gets \+(?<p>[0-9]+)/\+(?<t>[0-9]+) until end of turn\.$",
        RegexOptions.CultureInvariant);

    public static TheoryData<string> Readings()
    {
        var data = new TheoryData<string>();
        foreach (var reading in Proof().PoolReadings) data.Add(reading.Parameters);
        return data;
    }

    // ── The readings ────────────────────────────────────────────────────

    [Fact]
    public void EveryPoolLineWithThoseWords_IsReadAndRendersBack_AndNoOtherLineIs()
    {
        var family = FamilyRegistry.Reader<LandfallPumpFamily>();
        var expected = new List<(string Card, string Parameters)>();
        var read = new List<(string Card, string Parameters)>();
        foreach (var (card, lines) in FamilyCards.PoolLines())
        foreach (var line in lines)
        {
            var normalised = SelfReference.Normalise(LineText.Bare(line.RecordText), card);
            var reading = family.Read(card, line.RecordText);
            if (reading is not null) read.Add((card.Name, reading.Parameters));
            if (Printed.Match(normalised) is not { Success: true } match) continue;
            // The creatures print it; a printed line of any other kind is refused whatever the words (CR 205.2a).
            if (!LineText.IsA(card, "Creature") && card.Layout != "modal_dfc") continue;
            expected.Add((card.Name, (match.Groups["face"].Success ? "front;" : "") + $"{match.Groups["p"].Value};{match.Groups["t"].Value}"));
            reading.Should().NotBeNull($"{card.Name} prints the words: {line.RecordText}");
            family.TryRender(reading!).Should().Be(normalised);
        }

        read.Should().Equal(expected);
        read.Should().HaveCount(29, "28 creature cards print it, and the front of one modal double-faced card");
        read.Select(r => r.Parameters).Distinct().Should().BeEquivalentTo(["1;0", "1;1", "2;0", "2;2", "front;2;2"]);
    }

    [Fact]
    public void ThePool_ExercisesEveryPrintedBonus_ThePartitionsAreTheToughnessItLeavesAlone()
    {
        var readings = Proof().PoolReadings.ToList();
        readings.Select(r => r.Parameters).Should().BeEquivalentTo(["1;0", "1;1", "2;0", "2;2", "front;2;2"]);
        readings.Where(r => Proof().PartitionOf(r) == PowerOnly).Select(r => r.Parameters).Should().BeEquivalentTo(["1;0", "2;0"]);
        readings.Where(r => Proof().PartitionOf(r) == Both).Select(r => r.Parameters).Should().BeEquivalentTo(["1;1", "2;2", "front;2;2"]);
    }

    [Fact]
    public void TheClaimedCards_AreTheCardsThatPrintTheLineAndAreBuilt()
    {
        var family = FamilyRegistry.Reader<LandfallPumpFamily>();
        family.PlayedCards().Should().BeEquivalentTo([
            "Akoum Hellhound", "Canopy Baloth", "Geyserfield Stalker", "Grove Rumbler", "Hedron Rover", "Hedron Scrabbler", "Icecave Crasher",
            "Makindi Sliderunner", "Ondu Greathorn", "Plated Geopede", "Remnant Elemental", "Scythe Leopard", "Skyclave Geopede",
            "Snapping Gnarlid", "Steppe Lynx", "Territorial Baloth", "Valakut Predator", "Wave-Wing Elemental", "Windrider Eel",
            "Attercop", "Planetary Patrol", "Hagra Crocodile", "Kazandu Mammoth // Kazandu Valley",
        ]);
        output.WriteLine($"{family.PlayedCards().Count} cards: {string.Join(", ", family.PlayedCards())}");
    }

    [Fact]
    public void OnlyCompleteRecordsPassTheDeckGateAtTwoAndThreeSeats()
    {
        const string modal = "Kazandu Mammoth // Kazandu Valley";
        var family = FamilyRegistry.Reader<LandfallPumpFamily>();
        var repo = EmbeddedCardRepository.Shared;
        foreach (var ((name, line), citation) in family.Claims())
        {
            var record = CardRecords.All[name];
            record.Lines.Single(l => l.Line == line).ProvedBy.Should().Contain(citation);
            var missing = CardRecords.Judge(repo.GetByName(name)!, record);
            if (name == modal)
                missing!.Lines.Should().Equal(0, 2, 3); // #5744 and #5485
            else
                missing.Should().BeNull(name);
        }

        // Each is refused for its landfall line, and for the reason it has: no family reads the line whole, or (Brushfire Elemental's
        // other line, a pair blocking rule, which the blocking-pair family reads) the family has no definition form yet.
        const string NoFamily = "is not read whole by any family";
        (string Name, int Line, string Refusal)[] unread =
        [
            ("Boughside Wanderers", 1, $"line 1 {NoFamily}"),
            ("Brushfire Elemental", 2, "line 2: the family blocking-pair has no definition form"),
            ("Saurian Explorer", 2, $"line 2 {NoFamily}"),
            ("Sunstar Expansionist", 1, $"line 1 {NoFamily}"),
            ("Ambrosia Whiteheart", 2, $"line 2 {NoFamily}"),
            ("Choco, Seeker of Paradise", 1, $"line 1 {NoFamily}"),
        ];
        foreach (var (name, _, refusal) in unread)
        {
            var result = DefinitionGenerator.Generate(repo.GetByName(name)!);
            result.Card.Should().BeNull();
            result.Refusals.Should().Contain(refusal, name);
            output.WriteLine($"{name} — {string.Join(", ", result.Refusals)}");
        }
        var unclaimed = unread.Select(pair => pair.Name).ToList();
        foreach (var seats in new[] { 2, 3 })
        {
            var refused = CardPlayability.RefusedIn(family.PlayedCards().Concat(unclaimed), repo, seats);
            refused.Select(c => c.Name).Should().BeEquivalentTo(unclaimed.Append(modal));
            foreach (var card in refused) output.WriteLine($"{seats} seats, {card.Name} — {card.Reason}");
        }
    }

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = PowerOnly)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = Both)]
    public Task Baseline_EveryPrintedBonus_ThroughTheDefinition(string parameters) =>
        ProofRunner.For(Proof()).Baseline(new LineReading("landfall-pump", parameters, WholeLineFamily.OwnName));

    [Fact]
    public void EveryReadingAndItsMutants_AreAudited()
    {
        var family = FamilyRegistry.Audited.Single(f => f.Id == FamilyId);
        var cells = FamilyRegistry.Cells.Where(c => c.Family == FamilyId).ToList();
        var mutants = family.Proof!.Cases.Sum(r => family.Proof!.Mutations(r).Count);
        Benchmark.Within(TimeSpan.FromSeconds(30), () => Task.Run(async () =>
        {
            FamilyAudit.Cells([family], cells, FamilyRegistry.IsRealGame).Should().BeEmpty();
            (await FamilyAudit.Readings([family], cells)).Should().BeEmpty();
            (await FamilyAudit.Mutations([family])).Should().BeEmpty();
        }).GetAwaiter().GetResult(), elapsed => output.WriteLine(
            $"{family.Proof!.Cases.Count} readings and {mutants} mutants in {elapsed.TotalMilliseconds:F0} ms"));
    }

    [Fact]
    public void TheModalFrontsReading_IsNotThePlainOnes_AndEachRendersToItsOwnLine()
    {
        var family = FamilyRegistry.Reader<LandfallPumpFamily>();
        var front = new LineReading("landfall-pump", "front;2;2", "~");
        var plain = new LineReading("landfall-pump", "2;2", "~");

        family.TryRender(front).Should().StartWith("~: Landfall");
        family.TryRender(plain).Should().StartWith("Landfall");
        family.Cite(front).Should().NotBe(family.Cite(plain));
    }

    // ── The generated seatings ──────────────────────────────────────────

    [Theory]
    [InlineData(PowerOnly)]
    [InlineData(Both)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = PowerOnly)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = Both)]
    public Task ControlChange_EveryCard_ForAPlayerWhoDoesNotOwnIt(string partition) =>
        Proof().Sweep(partition, Variant.ControlChange, LandfallPumpInAGameTests.Plays, output);

    [Theory]
    [InlineData(PowerOnly)]
    [InlineData(Both)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = PowerOnly)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = Both)]
    public Task ThreeSeats_EveryCard_ForTheThirdSeat(string partition) =>
        Proof().Sweep(partition, Variant.ThreeSeats, LandfallPumpInAGameTests.Plays, output);

    [Theory]
    [InlineData(PowerOnly)]
    [InlineData(Both)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = PowerOnly)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = Both)]
    public Task Copy_EveryCard_AsATokenCopy(string partition) =>
        Proof().Sweep(partition, Variant.Copy, LandfallPumpInAGameTests.Plays, output);

    // ── What the generated games cannot arrange ─────────────────────────

    // CR 113.7a, 400.7, 608.2h — a trigger on the stack pumps the object it came from and no successor.
    [Theory]
    [InlineData(PowerCard, PowerOnly, false)]
    [InlineData(PowerCard, PowerOnly, true)]
    [InlineData(BothCard, Both, false)]
    [InlineData(BothCard, Both, true)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = PowerOnly)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = Both)]
    public async Task LastKnownInformation_ASourceThatLeft_OrCameBackAsAnotherObject_GetsNothingFromItsEarlierTrigger(
        string name, string partition, bool returns)
    {
        _ = partition;
        using var game = Table.New(Variant.Plain, ScenarioKit.Library);
        var creature = (Creature)game.Place(game.Alice, name);
        var printed = LandfallPumpInAGameTests.Stats(creature);
        var first = creature.Ref;
        var triggers = LandfallPumpInAGameTests.Triggers(game, creature);
        var resolved = game.Record<StackObjectResolvedEvent>();
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            game.Services.Stack.Top.Should().BeAssignableTo<ITriggeredAbility>().Which.Source.Should().BeSameAs(creature);
            ScenarioKit.Leave(game, creature, ZoneType.Exile);
            if (returns)
                using (game.Game.EnterScope())
                    game.Services.Zones.MoveCard(creature, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
            return PriorityAction.Pass;
        });

        game.Enter(game.Alice, "Forest");
        await game.ResolveAsync();

        triggers.Should().ContainSingle();
        resolved.Should().ContainSingle(e => ReferenceEquals(e.StackObject, triggers[0]), "the firing is independent of its source (CR 113.7a)");
        creature.Zone.Should().Be(returns ? ZoneType.Battlefield : ZoneType.Exile);
        if (returns) creature.Ref.Should().NotBe(first, "it came back as a new object (CR 400.7)");
        LandfallPumpInAGameTests.Stats(creature).Should().Be(printed, "a new object, or none, gets no bonus (CR 400.7, 611.2c)");
        game.Services.Stack.GetAll().Should().BeEmpty();
    }

    // CR 614.12 — a land that asks as it enters (a shock land) triggers only when it has entered, once.
    [Theory]
    [InlineData(PowerCard, PowerOnly, true)]
    [InlineData(PowerCard, PowerOnly, false)]
    [InlineData(BothCard, Both, true)]
    [InlineData(BothCard, Both, false)]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = PowerOnly)]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = Both)]
    public async Task Replacement_AShockLandsChoice_IsMadeBeforeTheFiring_AndThereIsOne(string name, string partition, bool pays)
    {
        _ = partition;
        using var game = Table.New(Variant.Plain, ScenarioKit.Library);
        var creature = (Creature)game.Place(game.Alice, name);
        var printed = LandfallPumpInAGameTests.Stats(creature);
        var (power, toughness) = LandfallPumpInAGameTests.Bonus(name);
        var seen = new List<(int Life, bool Tapped, ZoneType Zone)>();
        game.Services.EventBus.Subscribe<StackObjectAddedEvent>(e =>
        {
            if (e.StackObject is not ITriggeredAbility trigger || !ReferenceEquals(trigger.Source, creature)) return;
            var land = game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().SingleOrDefault(c => c.Name == "Overgrown Tomb");
            seen.Add((game.Alice.LifeTotal, land?.IsTapped ?? false, land?.Zone ?? ZoneType.Hand));
        });
        game.Script(game.Alice).QueueYesNo(pays);

        await game.EnterAsync(game.Alice, "Overgrown Tomb");
        await game.ResolveAsync();

        seen.Should().ContainSingle("one land entered (CR 603.2c)").Which.Should().Be((pays ? 18 : 20, !pays, ZoneType.Battlefield),
            "the firing waits for the answer: the life is paid or the land is tapped by then (CR 614.12, 603.6a)");
        LandfallPumpInAGameTests.Stats(creature).Should().Be((printed.Power + power, printed.Toughness + toughness));
    }

    // CR 614.1, 614.6 — a land a replacement sends elsewhere never enters, so only the other one triggers.
    [Theory]
    [InlineData(PowerCard, PowerOnly)]
    [InlineData(BothCard, Both)]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = PowerOnly)]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = Both)]
    public async Task Replacement_ALandSentElsewhere_NeverEnters_SoOnlyTheOtherOneTriggers(string name, string partition)
    {
        _ = partition;
        using var game = Table.New(Variant.Plain, ScenarioKit.Library);
        var creature = (Creature)game.Place(game.Alice, name);
        var printed = LandfallPumpInAGameTests.Stats(creature);
        var (power, toughness) = LandfallPumpInAGameTests.Bonus(name);
        var triggers = LandfallPumpInAGameTests.Triggers(game, creature);
        var first = game.Place(game.Alice, "Forest", ZoneType.Hand);
        var second = game.Place(game.Alice, "Mountain", ZoneType.Hand);
        var applied = 0;
        game.Services.Replacements.Register<ZoneMoveIntent>(new LambdaReplacement<ZoneMoveIntent>(
            (i, _) => ReferenceEquals(i.Card, first) && i.ToZone == ZoneType.Battlefield,
            (i, _) =>
            {
                applied++;
                return i with { ToZone = ZoneType.Exile };
            }, oneShot: true));

        using (game.Game.EnterScope())
            game.Services.Zones.MoveCardsTo([new(first, ZoneType.Battlefield, game.Alice), new(second, ZoneType.Battlefield, game.Alice)]);
        await game.ResolveAsync();

        applied.Should().Be(1);
        first.Zone.Should().Be(ZoneType.Exile);
        second.Zone.Should().Be(ZoneType.Battlefield);
        triggers.Should().ContainSingle("one of the two lands entered (CR 603.2c)");
        LandfallPumpInAGameTests.Stats(creature).Should().Be((printed.Power + power, printed.Toughness + toughness));
    }
}

/// <summary>The kit's side of the landfall family: a fixture creature built from the family's definition, a land of the controller's
/// and what must and must not give the bonus.</summary>
public sealed class LandfallPumpProof : WholeLineProof<LandfallPumpFamily>
{
    private const string HostName = "Hound Fixture";
    private const string BonusKey = "bonus";
    private const string CreatureKey = "creature";
    private const string ChecksKey = "checks";
    private static readonly CardEntity Plain = new() { Name = HostName, TypeLine = "Creature — Dog", Layout = "normal" };

    // The front of a modal double-faced card (CR 712.1): a creature, and a land on its back.
    private static readonly CardEntity Front = new()
    {
        Name = HostName + " // Hound Fixture Valley",
        TypeLine = "Creature — Dog // Land",
        Layout = "modal_dfc",
        Faces =
        [
            new CardEntityFace(HostName, "{1}{G}", "Creature — Dog", null, "1", "3"),
            new CardEntityFace("Hound Fixture Valley", null, "Land"),
        ],
    };

    private static (bool Front, int Power, int Toughness) Parse(LineReading node)
    {
        var parts = node.Parameters.Split(';');
        var front = parts[0] == LandfallPumpFamily.Front;
        return (front, int.Parse(parts[^2], CultureInfo.InvariantCulture), int.Parse(parts[^1], CultureInfo.InvariantCulture));
    }

    public override string PartitionOf(LineReading node) => LandfallPumpFamily.PartitionOf(node);

    protected override CardEntity Host(LineReading node) => Parse(node).Front ? Front : Plain;

    // What the reading says the bonus is: the check holds a played mutant to it.
    public override void Arrange(LineReading node, Scene scene)
    {
        var (_, power, toughness) = Parse(node);
        scene.Facts[BonusKey] = (power, toughness);
        scene.Facts[ChecksKey] = new List<Action>();
    }

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var game = scene.Game;
        var (you, foe) = (scene.You, game.Bob);
        var builder = CardDefinition.Creature(HostName, "{0}", 1, 3);
        if (!omitLine)
            foreach (var ability in Family.Define(node)!.Value) builder.WithAbility(ability);
        var creature = (Creature)game.Place(you, DefinitionBuild.Build(builder.Build(), you));
        scene.Facts[CreatureKey] = creature;
        var checks = (List<Action>)scene.Facts[ChecksKey]!;
        var triggers = LandfallPumpInAGameTests.Triggers(game, creature);
        var printed = LandfallPumpInAGameTests.Stats(creature);
        var (power, toughness) = ((int, int))scene.Facts[BonusKey]!;
        var added = new List<((int, int) Stats, int Targets)>();
        game.Services.EventBus.Subscribe<StackObjectAddedEvent>(e =>
        {
            if (e.StackObject is ITriggeredAbility trigger && ReferenceEquals(trigger.Source, creature))
                added.Add((LandfallPumpInAGameTests.Stats(creature), trigger.Targets.Count));
        });

        // Neither a nonland of yours nor the opponent's land is "a land you control" (CR 603.6a).
        game.Enter(you, "Grizzly Bears");
        game.Enter(foe, "Forest");
        await game.ResolveAsync();
        var quiet = (triggers.Count, LandfallPumpInAGameTests.Stats(creature));
        checks.Add(() => quiet.Should().Be((0, printed), "only a land the controller puts onto the battlefield triggers"));

        game.Enter(you, "Forest");
        await game.ResolveAsync();
        var waiting = added.ToList();
        checks.Add(() => waiting.Should().ContainSingle("one land gives one trigger (CR 603.2c)").Which.Should().Be((printed, 0),
            "an untargeted trigger, and no change until it resolves (CR 603.3)"));
        var resolved = LandfallPumpInAGameTests.Stats(creature);
        checks.Add(() => resolved.Should().Be((printed.Power + power, printed.Toughness + toughness), "the printed bonus (CR 613.4c)"));

        game.Enter(you, "Mountain");
        await game.ResolveAsync();
        var twice = LandfallPumpInAGameTests.Stats(creature);
        checks.Add(() => twice.Should().Be((printed.Power + 2 * power, printed.Toughness + 2 * toughness), "a second land stacks"));
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        var checks = (List<Action>)scene.Facts[ChecksKey]!;
        checks.Should().NotBeEmpty();
        foreach (var check in checks) check();
        scene.Facts.Should().ContainKey(CreatureKey);
    }

    /// <summary>Each of power and toughness one more and one fewer, with the face kept: a bonus of 0 power or a negative toughness
    /// prints no line, which the family refuses to render.</summary>
    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        var (front, power, toughness) = Parse(node);
        foreach (var (p, t) in new[] { (power + 1, toughness), (power - 1, toughness), (power, toughness + 1), (power, toughness - 1) })
            yield return node with
            {
                Parameters = (front ? LandfallPumpFamily.Front + ";" : "")
                    + $"{p.ToString(CultureInfo.InvariantCulture)};{t.ToString(CultureInfo.InvariantCulture)}",
            };
    }
}
