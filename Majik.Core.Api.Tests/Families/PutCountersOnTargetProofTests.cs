using System.Globalization;
using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.Catalog;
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
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// Entry triggers that put +1/+1 or -1/-1 counters on targets (#6120). Each target is chosen as the ability goes on
/// the stack and checked again as it resolves. The counters for each target are placed together through the one
/// placement path (CR 603.6a, 603.3d, 608.2b, 122.1a, 122.6, 614.16).
/// </summary>
/// <remarks>
/// Part 1 plays each claimed card as printed, under a changed controller, at three seats, as a copy and with the source gone
/// before resolution (CR 400.7). The <c>enters-filtered</c> partition proves source exclusion, the control and subtype rechecks,
/// simultaneous deaths, and an independent replacement choice for each target (CR 115.3, 603.3d, 608.2b, 122.6, 614.16, 616.1,
/// 704.3, 704.5f, 704.5q). Other printed lines of a card need their own evidence.
/// </remarks>
[Trait("Category", "Guard")]
[PlaysFamily(PutCountersOnTargetFamily.FamilyName)]
[CatalogOwner(typeof(PutCountersOnTargetFamily), "family:put-counters-on-target", "row:c3599ff0a4c1", "row:06ca92064958", "row:bd9ee4ca4ad4", "row:4f328aa24d87",
    "row:2ac79bbdb254", "row:4555b66bf84c", "row:461fd1dce73c", "row:8e76914592a7",
    "row:1ddf2069ee98", "row:fb12eea29fc2", "row:55c0a416c9d2")]
public sealed partial class PutCountersOnTargetProofTests(ITestOutputHelper output)
{
    private const string FamilyId = "line." + PutCountersOnTargetFamily.FamilyName;
    private const string Enters = PutCountersOnTargetFamily.Enters;
    private const string Filtered = PutCountersOnTargetFamily.EntersFiltered;
    private const string Beetle = "Bond Beetle";
    private const string Bully = "Iron Bully";
    private const string Moogle = "Cloudbound Moogle";
    private static readonly CounterType Plus = CounterType.PlusOnePlusOne;

    // Every card the family reads a line of, split by whether a game plays it today.
    private static readonly string[] Expected =
    [
        "Backup Agent", Beetle, Moogle, "Dauntless Survivor", "Guardian Gladewalker", Bully, "Ironpaw Aspirant",
        "Ironshell Beetle", "Jeong Jeong's Deserters", "Satyr Grovedancer", "Supply-Line Cranes", "Timberland Guide",
    ];

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    // Each card has another printed line that is not proved or built yet: Blitz (#4859), Warp (#4162), Plainscycling
    // as a definition (#6105), a second line no family reads.
    internal static readonly string[] Refused =
    [
        "Caldaia Strongarm", "Cold-Blooded Crew", "Dominion Supervisor", "Drix Fatemaker", "Dueling Coach", "Duskshell Crawler",
        "Duskwatch Hunter", "Kinsbaile Courier", "Obsessive Skinner", "Sage of the Fang", "SP//dr, Piloted by Peni",
        "Tenured Inkcaster", "Urdnan, Dromoka Warrior", "Vinelasher Adept",
    ];

    private static readonly string[] ExpectedFiltered =
    [
        "Aeronaut Cavalry", "Angelic Quartermaster", "Baleful Ammit", "Basri's Acolyte",
        "Crocodile of the Crossing", "Cultbrand Cinder", "Earth Kingdom Soldier", "Felidar Savior",
        "Gavony Silversmith", "Jade Bearer", "Jade Guardian", "Keen-Eyed Raven", "Kujar Seedsculptor",
        "Ornery Kudu", "Pileated Provisioner", "Pith Driller", "Sanguine Glorifier", "Simian Simulacrum",
        "Skinrender", "Sterling Supplier", "Stromkirk Mentor", "Teyo's Lightshield", "Virtuous Variant",
        "Will Riker, Assuming Command",
    ];

    // Each of these cards still has a separate unproved line, or the two-face build is refused (#4917).
    private static readonly string[] RefusedFiltered =
    [
        "Alharu, Solemn Ritualist", "Ascendant Dustspeaker", "Basri's Lieutenant", "Byrke, Long Ear of the Law",
        "Channeler Initiate", "Decimator Beetle", "Defiant Greatmaw", "Dr. McCoy, Surly Surgeon", "Dread Tiller",
        "Exemplar of Strength", "Fire Nation Salvagers", "Jukai Preserver", "Merfolk Skydiver",
        "Miles Morales // Ultimate Spider-Man", "Oran-Rief Ooze", "Overgrowth Elemental", "Plague Belcher",
        "Pridemalkin", "Rayblade Trooper", "Rishkar, Peema Renegade", "Roalesk, Apex Hybrid",
        "Silver Sable, Mercenary Leader", "Soulstinger", "The Reaper, King No More", "Towashi Guide-Bot",
        "Weftblade Enhancer",
    ];

    private static readonly PutCountersOnTargetFamily Reader = new();
    public static TheoryData<string> Cards() => Reader.Cards();

    [Fact]
    public void PoolInventoryAndClaims()
    {
        var readings = FamilyCards.PoolLines()
            .SelectMany(c => c.Lines.Select(l => (c.Card, Line: l, Reading: Reader.Read(c.Card, l.RecordText))))
            .Where(c => c.Reading is not null).ToArray();
        output.WriteLine($"{readings.Length} lines on {readings.Select(r => r.Card.Name).Distinct().Count()} cards");
        var plain = readings.Where(c => PutCountersOnTargetProof.Partition(c.Reading!) == Enters).ToArray();
        plain.Select(c => c.Card.Name).Should().BeEquivalentTo(Expected.Concat(Refused));
        var filtered = readings.Except(plain).Select(c => c.Card.Name).ToArray();
        filtered.Should().BeEquivalentTo(ExpectedFiltered.Concat(RefusedFiltered));
        foreach (var (card, line, reading) in readings)
        {
            Reader.TryRender(reading!).Should().Be(line.RecordText);
            Reader.Uncite(Reader.Cite(reading!), card).Should().Be(reading);
        }
        var expected = Expected.Concat(ExpectedFiltered);
        Reader.PlayedCards().Should().BeEquivalentTo(expected);
        Reader.Claims().Select(claim => claim.Item1.Card).Should().BeEquivalentTo(expected);
        plain.Select(c => c.Reading!.Parameters).Distinct().Should().BeEquivalentTo(
            "enters;+1/+1;1;target creature", "enters;+1/+1;2;target creature", "enters;+1/+1;3;target creature");
    }

    [Fact]
    public void EveryClaimHasACompleteCurrentRecordAtBothTableSizes()
    {
        foreach (var ((name, line), citation) in Reader.Claims())
        {
            var row = EmbeddedCardRepository.Shared.GetByName(name)!;
            var record = CardRecords.All[name];
            record.Lines.Single(l => l.Line == 0).IsProved.Should().BeTrue();
            record.Lines.Single(l => l.Line == line).ProvedBy.Should().Contain(citation);
            CardRecords.Judge(row, record).Should().BeNull();
        }
        foreach (var seats in new[] { 2, 3 })
        {
            var refused = CardPlayability.RefusedIn(Expected.Concat(ExpectedFiltered).Concat(Refused).Concat(RefusedFiltered),
                EmbeddedCardRepository.Shared, seats);
            refused.Select(c => c.Name).Should().BeEquivalentTo(Refused.Concat(RefusedFiltered));
            foreach (var card in refused)
            {
                card.Reason.Should().NotBeNullOrWhiteSpace();
                output.WriteLine($"{seats} seats, {card.Name}: {card.Reason}");
            }
        }
    }

    // Plan test 2: the words that make another line, none read by this frame.
    [Theory]
    [InlineData("When this creature enters, put a +1/+1 counter on target creature an opponent controls.")]
    [InlineData("When this creature enters, put X +1/+1 counters on target creature.")]
    [InlineData("When this creature enters, put six +1/+1 counters on target creature.")]
    [InlineData("When this creature enters, put zero +1/+1 counters on target creature.")]
    [InlineData("When this creature enters, put a +1/+1 counters on target creature.")]
    [InlineData("When this creature enters, put two +1/+1 counter on target creature.")]
    [InlineData("When this creature enters, put a shield counter on target creature.")]
    [InlineData("When this creature enters, put a +1/+1 counter on target creature. You gain 1 life.")]
    [InlineData("When this creature enters, put a +1/+1 counter on target creature and you gain 1 life.")]
    [InlineData("When this creature enters the battlefield, put a +1/+1 counter on target creature.")]
    [InlineData("Whenever another creature enters, put a +1/+1 counter on target creature.")]
    [InlineData("When this creature dies, put a +1/+1 counter on target creature.")]
    [InlineData("When this creature enters, you may put a +1/+1 counter on target creature.")]
    [InlineData("When this creature enters, put a +1/+1 counter on this creature.")]
    [InlineData("LEVEL 2-3\nWhen this creature enters, put a +1/+1 counter on target creature.")]
    public void OtherFramesAreRefused(string text)
    {
        var row = new CardEntity { Name = "Fixture", TypeLine = "Creature — Dog", OracleText = text };
        PrintedLines.Of(row).Should().OnlyContain(line => Reader.Read(row, line.RecordText) == null);
    }

    [Theory]
    [InlineData("Enchantment — Aura", "When this Aura enters, put a +1/+1 counter on target creature.")]
    [InlineData("Artifact", "When this artifact enters, put a +1/+1 counter on target creature.")]
    [InlineData("Instant", "When this spell enters, put a +1/+1 counter on target creature.")]
    public void OnlyACreatureCanReadItsOwnEntry(string typeLine, string text)
    {
        var row = new CardEntity { Name = "Fixture", TypeLine = typeLine, OracleText = text };
        PrintedLines.Of(row).Should().OnlyContain(line => Reader.Read(row, line.RecordText) == null);
    }

    [Fact]
    public void ANamedLine_IsReadOnlyWhenItNamesTheCardItself()
    {
        var urdnan = EmbeddedCardRepository.Shared.GetByName("Urdnan, Dromoka Warrior")!;
        var line = PrintedLines.Of(urdnan).Single(l => l.Number == 1);
        var reading = Assert.IsType<LineReading>(Reader.Read(urdnan, line.RecordText));
        reading.Self.Should().Be("Urdnan");
        Reader.TryRender(reading).Should().Be(line.RecordText);
        Reader.Read(urdnan, line.RecordText.Replace("Urdnan", "Dromoka", StringComparison.Ordinal)).Should().BeNull();
        Reader.Read(urdnan, line.RecordText.Replace("Urdnan", "Bond Beetle", StringComparison.Ordinal)).Should().BeNull();
    }

    [Fact]
    public void OnlyTheCreatureFaceCanReadItsOwnEntry_AndTheGeneratorStillRefusesTwoFaces()
    {
        const string line = "When this creature enters, put two +1/+1 counters on target creature.";
        var row = new CardEntity
        {
            Name = "Hound // Den",
            TypeLine = "Creature — Dog // Land",
            Layout = "modal_dfc",
            Faces = [new("Hound", "{W}", "Creature — Dog", line), new("Den", null, "Land", line)],
        };
        var reading = Assert.IsType<LineReading>(Reader.Read(row, $"Hound: {line}"));
        reading.Rest.Should().Be("Hound");
        Reader.TryRender(reading).Should().Be($"Hound: {line}");
        Reader.Uncite(Reader.Cite(reading), row).Should().Be(reading);
        Reader.Read(row, $"Den: {line}").Should().BeNull();
        Reader.Read(row, $"Hound: {line.Replace("this creature", "Den", StringComparison.Ordinal)}").Should().BeNull();
        DefinitionGenerator.Generate(row).Card.Should().BeNull();
    }

    [Theory]
    [MemberData(nameof(Cards))]
    public Task NamedCard(string name) => PlayCard(name, Variant.Plain);

    [Fact]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = Enters)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = Filtered)]
    public async Task EveryPrintedReadingAndItsMutants()
    {
        var family = FamilyRegistry.Audited.Single(f => f.Id == FamilyId);
        var cells = FamilyRegistry.Cells.Where(c => c.Family == FamilyId).ToArray();
        FamilyAudit.Cells([family], cells, FamilyRegistry.IsRealGame).Should().BeEmpty();
        await Benchmark.OnceAsync(TimeSpan.MaxValue, async () =>
        {
            (await FamilyAudit.Readings([family], cells)).Should().BeEmpty();
            (await FamilyAudit.Mutations([family])).Should().BeEmpty();
        }, elapsed => output.WriteLine($"{family.Proof!.PoolReadings.Count} readings and their mutants in {elapsed.TotalMilliseconds:F0} ms"));
    }

    [Theory]
    [InlineData(Enters)]
    [InlineData(Filtered)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = Enters)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = Filtered)]
    public Task EntersUnderAnotherControllersControl(string partition) => Sweep(partition, Variant.ControlChange);

    [Theory]
    [InlineData(Enters)]
    [InlineData(Filtered)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = Enters)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = Filtered)]
    public Task ThirdSeatChoosesItsOwnTarget(string partition) => Sweep(partition, Variant.ThreeSeats);

    [Theory]
    [InlineData(Enters)]
    [InlineData(Filtered)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = Enters)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = Filtered)]
    public Task TokenCopiesGetTheirOwnEntryTrigger(string partition) => Sweep(partition, Variant.Copy);

    private Task Sweep(string partition, Variant variant) => new PutCountersOnTargetProof().Sweep(partition, variant, PlayCard, output,
        (name, v) => PlayCard(name, v, omitLine: true));

    private static Task PlayCard(string name, Variant variant) => PlayCard(name, variant, omitLine: false);

    // Plan tests 7 and 8 (CR 608.2b, 400.7): the target chosen on the stack is the only one, and it must still be legal.
    [Theory]
    [InlineData("source leaves", true)]
    [InlineData("target leaves", false)]
    [InlineData("target blinks", false)]
    [InlineData("target gains hexproof", false)]
    [InlineData("target gains protection from the source's color", false)]
    [InlineData("target stops being a creature", false)]
    [InlineData("target changes controller", true)]
    [InlineData("source targets itself", true)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = Enters)]
    public async Task TheStackedTargetRemainsTheOnlyTarget(string change, bool applies)
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var bystander = (Creature)game.Place(game.Alice, "Hill Giant");
        var source = (Creature)await game.EnterAsync(game.Alice, Beetle);
        var target = change == "source targets itself" ? source : (Creature)game.Place(game.Carol, "Grizzly Bears");
        game.Script(game.Alice).QueueTargets([target]);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            var trigger = game.Services.Stack.Top.Should().BeOfType<TriggeredAbility>().Subject;
            trigger.ChosenTargets.SelectMany(group => group).Should().ContainSingle().Which.Should().BeSameAs(target);
            Count(target).Should().Be(0);
            switch (change)
            {
                case "source leaves": game.Leave(source, ZoneType.Exile); break;
                case "target leaves": game.Leave(target, ZoneType.Exile); break;
                case "target blinks":
                    game.Leave(target, ZoneType.Exile);
                    game.Services.Zones.MoveCard(target, ZoneType.Exile, ZoneType.Battlefield);
                    break;
                case "target gains hexproof": EffectDef.GrantKeywords.GrantTo(target, "Hexproof"); break;
                case "target gains protection from the source's color": EffectDef.GrantKeywords.GrantTo(target, "protection from green"); break;
                case "target stops being a creature": game.Services.Effects.Register(TypeEffects.NotACreature(target)); break;
                case "target changes controller": game.Services.Effects.Register(ControlEffects.Gain(target, game.Bob)); break;
            }
            return PriorityAction.Pass;
        });
        await game.ResolveAsync();
        var landed = change == "target blinks" ? target.Counters.Count(Plus) : Count(target);
        landed.Should().Be(applies ? 1 : 0);
        Count(bystander).Should().Be(0);
        game.Script(game.Alice).TargetRequestsSeen.Should().ContainSingle();
    }

    // Plan test 5 (CR 115.1, 603.3d): with no other creature the source is the only choice, and the ability needs one.
    [Fact]
    public async Task AloneOnTheBattlefield_TheSourceMustTargetItself()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var source = (Creature)game.Game.CreateCard(game.Alice, Beetle);
        game.Script(game.Alice).QueueTargets([source]);
        await game.EnterAsync(game.Alice, source);
        await game.ResolveAsync();

        game.Script(game.Alice).TargetRequestsSeen.Should().ContainSingle().Which.LegalCandidates.Should().Equal(source);
        Count(source).Should().Be(1);
        (source.Power, source.Toughness).Should().Be((1, 2));
    }

    // Plan test 6 (CR 702.11, 115.2): an opponent's hexproof creature is not offered; the ordinary one is, and so is the source.
    [Fact]
    public async Task ACreatureTheControllerCannotTarget_IsNotOffered()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var hexproof = (Creature)game.Place(game.Bob, "Grizzly Bears");
        EffectDef.GrantKeywords.GrantTo(hexproof, "Hexproof");
        var ordinary = (Creature)game.Place(game.Carol, "Grizzly Bears");
        var yours = (Creature)game.Place(game.Alice, "Hill Giant");
        yours.Controller.Should().BeSameAs(game.Alice);
        var source = (Creature)game.Game.CreateCard(game.Alice, Beetle);
        game.Script(game.Alice).QueueTargets([ordinary]);
        await game.EnterAsync(game.Alice, source);
        await game.ResolveAsync();

        var candidates = game.Script(game.Alice).TargetRequestsSeen.Should().ContainSingle().Which.LegalCandidates;
        candidates.Should().BeEquivalentTo(new object[] { ordinary, yours, source }).And.NotContain(hexproof);
        Count(ordinary).Should().Be(1);
        Count(hexproof).Should().Be(0);
    }

    // Plan test 4 (CR 122.6, 603.2c): the number is one placement, whatever its size.
    [Fact]
    public async Task TwoCounters_AreOnePlacementAndOneEvent()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var target = (Creature)game.Place(game.Bob, "Grizzly Bears");
        var caldaia = EmbeddedCardRepository.Shared.GetByName("Caldaia Strongarm")!;
        var reading = Reader.Read(caldaia, PrintedLines.Of(caldaia).Single(l => l.Text.Contains("put two", StringComparison.Ordinal)).RecordText)!;
        var builder = CardDefinition.Creature("Fixture", "", 2, 2).WithAbility(Reader.Define(reading)!.Value.Single());
        var events = game.Record<CounterAddedEvent>();
        game.Script(game.Alice).QueueTargets([target]);
        await game.EnterAsync(game.Alice, (Card)DefinitionBuild.Build(builder.Build(), game.Alice));
        await game.ResolveAsync();

        events.Should().ContainSingle().Which.Amount.Should().Be(2);
        Count(target).Should().Be(2);
        (target.Power, target.Toughness).Should().Be((4, 4));
    }

    // Plan test 10 (CR 400.7, 603.6a): the source that leaves and returns is a new object with a trigger of its own.
    [Fact]
    public async Task ASourceThatLeavesAndReturns_TriggersAgain_AndTheFirstAbilityStillResolves()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var first = (Creature)game.Place(game.Bob, "Grizzly Bears");
        var second = (Creature)game.Place(game.Carol, "Hill Giant");
        var source = (Creature)await game.EnterAsync(game.Alice, Beetle);
        game.Script(game.Alice).QueueTargets([first]);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            game.Leave(source, ZoneType.Exile);
            game.Script(game.Alice).QueueTargets([second]);
            game.Services.Zones.MoveCard(source, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
            return PriorityAction.Pass;
        });
        await game.ResolveAsync();

        Count(first).Should().Be(1);
        Count(second).Should().Be(1);
        game.Script(game.Alice).TargetRequestsSeen.Should().HaveCount(2);
    }

    // Plan test 9 (CR 113.7a, 608.2, 122.1): the source is gone and the counters are still put by its controller.
    [Fact]
    public async Task TheCountersAreStillPutByTheAbilitysController_WhenTheSourceHasDied()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var target = (Creature)game.Place(game.Bob, "Grizzly Bears");
        var putBy = new List<Player?>();
        game.Services.Replacements.Register(new LambdaReplacement<CounterAddIntent>(
            (intent, _) => { putBy.Add(intent.PutBy); return false; }, (intent, _) => intent));
        var source = ScenarioKit.Steal(game, game.Carol, game.Alice, Beetle);
        game.Script(game.Alice).QueueTargets([target]);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            game.Leave(source, ZoneType.Graveyard);
            return PriorityAction.Pass;
        });
        await game.ResolveAsync();

        Count(target).Should().Be(1);
        putBy.Should().ContainSingle().Which.Should().BeSameAs(game.Alice);
    }

    // Plan test 11 (CR 614.16, 616.1, 614.17): every replacement of a counter placement applies to the whole of it.
    [Theory]
    [InlineData("Doubling Season", true, 2)]
    [InlineData("Hardened Scales", true, 2)]
    [InlineData("Solemnity", true, 0)]
    [InlineData("Doubling Season", false, 1)]
    [InlineData("Hardened Scales", false, 1)]
    public async Task AReplacementOfCounters_AppliesToThePlacement(string replacement, bool ownTarget, int expected)
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        await ScenarioKit.PutReplacement(game, game.Alice, replacement);
        var target = (Creature)game.Place(ownTarget ? game.Alice : game.Bob, "Hill Giant");
        game.Script(game.Alice).QueueTargets([target]);
        await game.EnterAsync(game.Alice, Beetle);
        await game.ResolveAsync();

        // Both name a creature or permanent its controller controls, whoever put the counters (CR 614.1): an opponent's gets none of it.
        Count(target).Should().Be(expected);
    }

    [Fact]
    public async Task DoublingSeasonAndHardenedScales_AreChosenInOrder_AndGiveThreeOrFour()
    {
        var results = new List<int>();
        foreach (var pick in new[] { 0, 1 })
        {
            using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
            await ScenarioKit.PutReplacement(game, game.Alice, "Doubling Season");
            await ScenarioKit.PutReplacement(game, game.Alice, "Hardened Scales");
            var target = (Creature)game.Place(game.Alice, "Hill Giant");
            game.Script(game.Alice).QueueTargets([target]);
            game.Script(game.Alice).QueueReplacementOrder(pick);
            var events = game.Record<CounterAddedEvent>();
            await game.EnterAsync(game.Alice, Beetle);
            await game.ResolveAsync();
            events.Should().ContainSingle(e => ReferenceEquals(e.Target, target), "one placement, whatever the replacements make of it");
            results.Add(Count(target));
        }
        results.Order().Should().Equal(3, 4);
    }

    // Plan test 12 (CR 707.2, 707.5, 603.6a): a copy of the source has the ability, and its own controller chooses.
    [Fact]
    public async Task CloneEnteringAsACopy_HasItsOwnEntryAbility()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var source = (Creature)game.Place(game.Alice, Beetle);
        var target = (Creature)game.Place(game.Alice, "Hill Giant");
        game.Script(game.Alice).QueueFromPile(source);
        game.Script(game.Alice).QueueTargets([target]);
        var copy = (Creature)await ScenarioKit.Cast(game, game.Alice, "Clone", "3U");
        await game.ResolveAsync();

        copy.GetEffectiveName().Should().Be(Beetle);
        Count(target).Should().Be(1);
        Count(copy).Should().Be(0);
        Count(source).Should().Be(0);
    }

    // Plan test 13 (CR 603.3b, 101.4): two entries at once are two abilities, the active player's first, each with its own target.
    [Fact]
    public async Task SimultaneousEntriesKeepSeparateTargetsInApnapOrder_AndTheWorkDoesNotGrowWithTheBattlefield()
    {
        var baseline = await ResolveEntries(0);
        foreach (var bystanders in new[] { 1, 16, 64 })
            (await ResolveEntries(bystanders)).Should().Be(baseline, "bystanders cause no extra layer invalidations");
    }

    private static async Task<long> ResolveEntries(int bystanders)
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var (alice, carol) = (game.Alice, game.Carol!);
        var first = game.Place(alice, Beetle, ZoneType.Hand);
        var second = game.Place(carol, Bully, ZoneType.Hand);
        var target = (Creature)game.Place(game.Bob, "Grizzly Bears");
        var other = (Creature)game.Place(carol, "Hill Giant");
        var crowd = Enumerable.Range(0, bystanders)
            .Select(i => (Creature)game.Place(game.Players[i % game.Players.Count], "Grizzly Bears")).ToArray();
        game.Script(alice).QueueTargets([other]);
        game.Script(carol).QueueTargets([target]);
        var adds = game.Record<StackObjectAddedEvent>();
        var placed = game.Record<CounterAddedEvent>();
        using (game.Game.EnterScope())
            game.Services.Zones.MoveCardsTo([new(second, ZoneType.Battlefield, carol), new(first, ZoneType.Battlefield, alice)]);
        var generation = game.Services.Effects.Generation;
        await game.ResolveAsync();

        adds.Select(e => e.StackObject).OfType<TriggeredAbility>().Select(t => t.Source)
            .Where(source => source == first || source == second).Should().Equal(first, second);
        Count(target).Should().Be(1);
        Count(other).Should().Be(1);
        crowd.Should().OnlyContain(c => Count(c) == 0);
        // One placement for each legal target, and none for anything else: the battlefield's size does not enter into it.
        placed.Should().HaveCount(2);
        placed.Select(e => e.Target).Should().BeEquivalentTo(new object[] { target, other });
        return game.Services.Effects.Generation - generation;
    }

    // Plan test 14 (CR 800.4a): a seat that leaves takes what it controls with it, and the game goes on.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ConcessionRemovesTheTriggerOrItsTarget(bool controllerLeaves)
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var source = ScenarioKit.Steal(game, game.Bob, game.Alice, Beetle);
        var target = (Creature)game.Place(game.Bob, "Grizzly Bears");
        var untouched = (Creature)game.Place(game.Carol, "Hill Giant");
        game.Script(game.Alice).QueueTargets([target]);
        Task? concession = null;
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            game.Services.Stack.Top.Should().BeAssignableTo<ITriggeredAbility>().Which.Source.Should().BeSameAs(source);
            concession = game.Game.ConcedeWhenNextChecked(controllerLeaves ? game.Alice : game.Bob);
            return PriorityAction.Pass;
        });
        await game.ResolveAsync();
        await Assert.IsAssignableFrom<Task>(concession).WaitAsync(HangGuard.Bound);
        Count(target).Should().Be(0);
        Count(untouched).Should().Be(0);
        game.Services.Stack.Count.Should().Be(0);
    }

    // Plan test 15: a card built from its printed text carries the one ability, and its other lines still work.
    [Fact]
    public async Task CloudboundMoogle_BuiltFromItsText_HasOneEntryAbility_AndStillCyclesForAPlains()
    {
        using var game = new TestGame(alice: new(Deck: ["Plains", "Mountain", "Island"]), bob: new(Deck: ["Island", "Island"]));
        var card = game.Place(game.Alice, Moogle, ZoneType.Hand);
        var cycling = ZoneKeywords.AbilityOf(card, "Plainscycling");
        cycling.Should().NotBeNull();
        var plains = game.Alice.Zones.Library.GetCards().Single(c => c.Name == "Plains");
        game.AddMana(game.Alice, "11");
        (await game.ActivateAsync(game.Alice, cycling!, [])).Should().BeTrue();
        await game.ResolveAsync();
        card.Zone.Should().Be(ZoneType.Graveyard);
        plains.Zone.Should().Be(ZoneType.Hand);

        var target = (Creature)game.Place(game.Bob, "Grizzly Bears");
        var moogle = (Creature)game.Game.CreateCard(game.Alice, Moogle);
        moogle.Abilities.OfType<TriggeredAbility>().Where(a => a.TargetRequests.Count == 1).Should().ContainSingle();
        var firings = game.Record<StackObjectAddedEvent>();
        game.Script(game.Alice).QueueTargets([target]);
        await game.EnterAsync(game.Alice, moogle);
        await game.ResolveAsync();
        firings.Select(e => e.StackObject).OfType<TriggeredAbility>().Where(t => t.Source == moogle).Should().ContainSingle();
        Count(target).Should().Be(1);
    }

    // Plan test 17 (replay) and 18 (a fork), with the target choice open and after resolution.
    [Theory]
    [InlineData("choosing")]
    [InlineData("stacked")]
    [InlineData("resolved")]
    public async Task SnapshotReplayKeepsTheChosenTargetAndItsCounter_AndAForkAfterResolutionIsIndependent(string checkpoint)
    {
        const int seed = 6120;
        static GameFacade Position() => LiveTable.Create(
            new Seat(Hand: [Beetle], Battlefield: ["Forest", "Forest"]),
            new Seat(Battlefield: ["Grizzly Bears"]), new Seat()).Facade;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        using var stop = new CancellationTokenSource();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        var card = live.Alice.Zones.Hand.GetCards().Single(c => c.Name == Beetle);
        await live.StartFullGameAsync(maxTurns: 2, rng: new GameRandom(seed), ct: stop.Token);
        try
        {
            GameSnapshot? snapshot = null;
            var prompt = await Read(prompts.Reader);
            while (live.LiveStack.Top is not ITriggeredAbility)
            {
                GameCommand command;
                if (prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)))
                {
                    if (checkpoint == "choosing")
                    {
                        snapshot = live.SaveSnapshot();
                        CheckOpenChoice(live);
                    }
                    command = new ChooseTargetsCommand([Bear(live).InstanceId]);
                }
                else if (prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)))
                    command = new ChooseManaCommand([]);
                else if (prompt.PlayerId == live.Alice.Id && prompt.LegalActions?.CastableCardIds.Contains(card.InstanceId) == true)
                    command = LiveTable.Cast(card);
                else
                    command = SnapshotReplayTests.NextCommand(live, prompt);
                prompt = await Answer(live, prompts.Reader, prompt, command);
            }

            await CheckStackedFork(live);

            if (checkpoint == "stacked") snapshot = live.SaveSnapshot();
            var actual = await Finish(live, prompts.Reader, prompt);
            if (checkpoint == "resolved") snapshot = live.SaveSnapshot();
            snapshot.Should().NotBeNull();
            var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(snapshot))!;
            var replayPrompts = Channel.CreateUnbounded<PromptDto>();
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            using var replay = await GameFacade.FromSnapshot(saved, Position,
                facade => facade.SubscribePrompts(p => replayPrompts.Writer.TryWrite(p)), stop.Token).WaitAsync(HangGuard.Bound);
            var replayPrompt = await Read(replayPrompts.Reader);
            while (replayPrompts.Reader.TryRead(out var later)) replayPrompt = later;
            if (checkpoint == "choosing")
            {
                replayPrompt.ExpectedKinds.Should().Contain(nameof(ChooseTargetsCommand));
                CheckOpenChoice(replay);
                replayPrompt = await Answer(replay, replayPrompts.Reader, replayPrompt,
                    new ChooseTargetsCommand([Bear(replay).InstanceId]));
            }
            if (checkpoint == "resolved") replay.LiveStack.Count.Should().Be(0);
            else await CheckStackedFork(replay);
            (await Finish(replay, replayPrompts.Reader, replayPrompt)).Should().Be(actual);
        }
        finally
        {
            await stop.CancelAsync();
        }

        static Creature Bear(GameFacade facade) => (Creature)facade.Bob.Zones.Battlefield.GetCards()
            .Single(c => c.Name == "Grizzly Bears");

        static SandboxGame Fork(GameFacade facade) =>
            SandboxGame.From(facade.Seats, new GameRandom(seed), _ => new ScriptedAgent { PlainAnswers = true },
                liveStack: facade.LiveStack);

        static void CheckOpenChoice(GameFacade facade)
        {
            // #6048: the in-progress announcement cannot resume inside a copy.
            var choosing = Fork(facade);
            var issue = choosing.State.OccurrenceIssues.Should().ContainSingle().Which;
            (issue.Location, issue.Reasons).Should().Be(
                (TriggerOccurrenceLocation.Announcing, StackCopyReason.SuspendedOperation));
            Assert.Throws<IncompleteStackCopyException>(() => choosing.Driver);
            Count(Bear(facade)).Should().Be(0);
        }

        static async Task CheckStackedFork(GameFacade facade)
        {
            var original = Assert.IsType<TriggeredAbility>(facade.LiveStack.Top);
            var target = Bear(facade);
            original.ChosenTargets.Single().Single().Should().BeSameAs(target);
            var pending = Fork(facade);
            pending.State.IsComplete.Should().BeTrue();
            pending.Game.Services.Stack.GetEntryIds().Should().Equal(facade.LiveStack.GetEntryIds());
            var carried = Assert.IsType<TriggeredAbility>(pending.Game.Services.Stack.Top);
            carried.Id.Should().Be(original.Id);
            var copied = (Creature)pending.State.CardMap[target.InstanceId];
            copied.Should().NotBeSameAs(target);
            var held = carried.HeldTargetsForChange.Slots.Single().Single();
            held.Chosen.Should().BeSameAs(copied);
            held.Object.Should().Be(target.Ref);
            Count(copied).Should().Be(0);
            using (pending.Driver.Open())
            {
                await pending.Driver.PriorityRoundAsync().WaitAsync(HangGuard.Bound);
                Count(copied).Should().Be(1);
                (copied.Power, copied.Toughness).Should().Be((3, 3));
            }
            pending.Game.Services.Stack.Count.Should().Be(0);
            Count(target).Should().Be(0);
            facade.LiveStack.Top.Should().BeSameAs(original);
        }

        static Task<PromptDto> Read(ChannelReader<PromptDto> reader) =>
            reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

        static async Task<PromptDto> Answer(GameFacade facade, ChannelReader<PromptDto> reader, PromptDto prompt, GameCommand command)
        {
            await facade.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
            return await Read(reader);
        }

        static async Task<string> Finish(GameFacade facade, ChannelReader<PromptDto> reader, PromptDto prompt)
        {
            while (facade.LiveStack.Count != 0)
                prompt = await Answer(facade, reader, prompt, new PassPriorityCommand());
            var bear = Bear(facade);
            Count(bear).Should().Be(1);
            (bear.Power, bear.Toughness).Should().Be((3, 3));
            var copy = Fork(facade);
            var copiedBear = (Creature)copy.State.CardMap[bear.InstanceId];
            copiedBear.Should().NotBeSameAs(bear);
            Count(copiedBear).Should().Be(1);
            using (copy.Driver.Open()) await copy.Driver.RunTurnAsync(copy.State.Players[1], 2);
            Count(copiedBear).Should().Be(1, "the fork is independent and its turn takes no counter off");
            Count(bear).Should().Be(1);
            return StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount);
        }
    }

    // CR 603.6a: an entry the replacement turned into something else is no entry, so there is no trigger.
    [Fact]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = Enters)]
    public async Task OnlyActualEntriesTrigger()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var target = (Creature)game.Place(game.Bob, "Grizzly Bears");
        var exiled = game.Game.CreateCard(game.Alice, Beetle);
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (intent, _) => ReferenceEquals(intent.Card, exiled) && intent.ToZone == ZoneType.Battlefield,
            (intent, _) => intent with { ToZone = ZoneType.Exile }, oneShot: true));
        var added = game.Record<StackObjectAddedEvent>();
        await game.EnterAsync(game.Alice, exiled);
        exiled.Zone.Should().Be(ZoneType.Exile);
        await game.ResolveAsync();
        added.Should().BeEmpty();
        Count(target).Should().Be(0);

        game.Script(game.Alice).QueueTargets([target]);
        var entered = await game.EnterAsync(game.Alice, Beetle);
        await game.ResolveAsync();
        added.Select(e => e.StackObject).OfType<TriggeredAbility>().Should().ContainSingle()
            .Which.Source.Should().BeSameAs(entered);
        Count(target).Should().Be(1);
    }

    // CR 614.12: while the controller is still choosing how it enters, it has not entered, so nothing has triggered.
    [Fact]
    public async Task HeldEntryReplacementDoesNotTriggerWhileTheChoiceIsOpen()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var source = game.Game.CreateCard(game.Alice, Beetle);
        var target = (Creature)game.Place(game.Bob, "Grizzly Bears");
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var answer = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (intent, _) => ReferenceEquals(intent.Card, source) && intent.ToZone == ZoneType.Battlefield,
            (intent, _) => intent,
            async (intent, _, _) =>
            {
                asked.SetResult();
                await answer.Task;
                return intent with { EntersTapped = true };
            }, oneShot: true));
        game.Script(game.Alice).QueueTargets([target]);
        var entry = game.EnterAsync(game.Alice, source);
        try
        {
            await asked.Task.WaitAsync(HangGuard.Bound);
            source.Zone.Should().Be(ZoneType.Hand);
            game.Services.Triggers.PendingCount.Should().Be(0);
            Count(target).Should().Be(0);
        }
        finally
        {
            answer.TrySetResult();
            await entry.WaitAsync(HangGuard.Bound);
        }
        await game.ResolveAsync();
        ((Permanent)source).IsTapped.Should().BeTrue();
        Count(target).Should().Be(1);
    }

    private static int Count(Permanent permanent) => permanent.Counters.Count(Plus);

    private static async Task PlayCard(string name, Variant variant, bool omitLine)
    {
        using var game = Table.New(variant, ScenarioKit.Library);
        var table = Table.Of(game);
        var bystander = (Creature)game.Place(table.Foe, "Grizzly Bears");
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var reading = Reader.LinesOf(name).Single().Reading;
        var frame = PutCountersOnTargetFamily.EntersFrame(reading)!;
        var put = (EffectDef.PutCounters)frame.Effect;
        var targets = PutCountersOnTargetProof.ArrangeTargets(game, table.You, frame.Targets[0]);
        game.Script(table.You).QueueTargets(targets);
        var firings = game.Record<StackObjectAddedEvent>();
        var before = Snapshot.Of(game);
        var source = (Permanent)game.Place(table.Owner, name, variant == Variant.Copy ? ZoneType.Battlefield : ZoneType.Hand);
        if (omitLine)
            source.RemoveAbility(source.Abilities.OfType<TriggeredAbility>().Single(a => a.TargetRequests.Count == 1));

        Permanent entered = source;
        if (variant == Variant.Copy)
        {
            using var scope = game.Game.EnterScope();
            entered = TokenFactory.CreateCopies(source, table.You, zones: game.Services.Zones).Single();
            // Copies use copiable characteristics. Remove the resulting ability before it can be stacked.
            if (omitLine) game.Services.Triggers.Withdraw(game.Services.Triggers.QueuedSince(0));
        }
        else if (variant == Variant.Plain)
        {
            game.AddMana(table.You, KeywordLines.Mana(row.ManaCost));
            (await game.CastAsync(table.You, source)).Should().BeTrue();
        }
        else
        {
            using var scope = game.Game.EnterScope();
            game.Services.Zones.MoveCard(source, ZoneType.Hand, ZoneType.Battlefield, table.You);
        }

        targets.Should().OnlyContain(target => target.Counters.Count(put.Counter) == 0);
        await game.ResolveAsync();
        var firing = firings.Select(e => e.StackObject).OfType<TriggeredAbility>().Should().ContainSingle().Which;
        firing.Source.Should().BeSameAs(entered);
        game.Script(table.You).TargetRequestsSeen.Should().ContainSingle().Which.LegalCandidates.Should().Contain(targets);
        entered.Controller.Should().BeSameAs(table.You);
        entered.Zone.Should().Be(ZoneType.Battlefield);
        targets.Should().OnlyContain(target => target.Counters.Count(put.Counter) == put.Count);
        bystander.Counters.Count(put.Counter).Should().Be(0);
        if (variant == Variant.ThreeSeats) ScenarioKit.Unchanged(before, Snapshot.Of(game), 0, 1);
        // Counters stay: nothing in the turn takes them off.
        await game.RunTurnAsync(table.Active);
        targets.Should().OnlyContain(target => target.Counters.Count(put.Counter) == put.Count);
        bystander.Counters.Count(put.Counter).Should().Be(0);
    }
}

public sealed class PutCountersOnTargetProof : WholeLineProof<PutCountersOnTargetFamily>
{
    private static readonly PutCountersOnTargetFamily Reader = new();

    private static readonly Lazy<IReadOnlyDictionary<LineReading, CardEntity>> Exemplars = new(() =>
        FamilyCards.PoolLines().SelectMany(c => c.Lines.Select(line => (c.Card, Reading: Reader.Read(c.Card, line.RecordText))))
            .Where(c => c.Reading is not null).GroupBy(c => c.Reading!)
            .ToDictionary(group => group.Key, group => group
                .OrderBy(c => PutCountersOnTargetProofTests.Refused.Contains(c.Card.Name, StringComparer.Ordinal))
                .First().Card));

    protected override CardEntity Host(LineReading node) =>
        Exemplars.Value.GetValueOrDefault(node)
        ?? Exemplars.Value.FirstOrDefault(example => example.Key.Self == node.Self && example.Key.Rest == node.Rest).Value
        ?? new CardEntity { Name = "Fixture", TypeLine = "Creature — Bear" };

    public override string PartitionOf(LineReading node) => Partition(node);

    internal static string Partition(LineReading node) => node.Parameters[..node.Parameters.IndexOf(';')];

    public override void Arrange(LineReading node, Scene scene) =>
        scene.Facts["targets"] = ArrangeTargets(scene.Game, scene.You, PutCountersOnTargetFamily.EntersFrame(node)!.Targets[0]);

    internal static Permanent[] ArrangeTargets(TestGame game, Player you, TargetSpec spec)
    {
        // Changeling supplies every supported creature subtype. The ordinary creature also exercises
        // a negative subtype restriction and survives the largest negative placement printed in this partition.
        var target = (Permanent)game.Place(you, "Craw Wurm");
        var name = TargetEvaluator.Candidates(spec, game.Context(you), new TargetChooser(you)).Contains(target)
            ? target.Name : "Universal Automaton";
        var targets = new List<Permanent>();
        if (name == target.Name) targets.Add(target);
        var count = spec.Max == int.MaxValue ? Math.Max(1, spec.Min) : spec.Max;
        while (targets.Count < count) targets.Add((Permanent)game.Place(you, name));
        return [.. targets];
    }

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var (game, you) = (scene.Game, scene.You);
        game.Script(you).QueueTargets((Permanent[])scene.Facts["targets"]!);
        scene.Facts["firings"] = game.Record<StackObjectAddedEvent>();
        scene.Facts["events"] = game.Record<CounterAddedEvent>();
        if (Exemplars.Value.TryGetValue(node, out var row)
            && Reader.PlayedCards().Contains(row.Name, StringComparer.Ordinal))
        {
            var source = (Permanent)game.Game.CreateCard(you, row.Name);
            if (omitLine)
                source.RemoveAbility(source.Abilities.OfType<TriggeredAbility>().Single(a => a.TargetRequests.Count == 1));
            await game.EnterAsync(you, source);
        }
        else
        {
            // For a valid changed reading or a card with an unproved sibling, build just this frame.
            var builder = CardDefinition.Creature("Fixture", "", 2, 2);
            if (!omitLine) builder.WithAbility(PutCountersOnTargetFamily.EntersFrame(node)!);
            await game.EnterAsync(you, (Card)DefinitionBuild.Build(builder.Build(), you));
        }
        await game.ResolveAsync();
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        var targets = (Permanent[])scene.Facts["targets"]!;
        var put = (EffectDef.PutCounters)PutCountersOnTargetFamily.EntersFrame(node)!.Effect;
        ((List<StackObjectAddedEvent>)scene.Facts["firings"]!).Select(e => e.StackObject)
            .OfType<TriggeredAbility>().Should().ContainSingle();
        var placements = (List<CounterAddedEvent>)scene.Facts["events"]!;
        placements.Select(e => e.Target).Should().BeEquivalentTo(targets);
        placements.Should().OnlyContain(e => e.Amount == put.Count && e.CounterType == put.Counter);
        targets.Should().OnlyContain(target => target.Counters.Count(put.Counter) == put.Count);
        ScenarioKit.Unchanged(before, after, 1);
    }

    internal static int Amount(LineReading node) => int.Parse(node.Parameters.Split(';')[2], CultureInfo.InvariantCulture);

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        var parts = node.Parameters.Split(';');
        var n = Amount(node);
        yield return node with { Parameters = $"{parts[0]};{parts[1]};{(n == 1 ? 2 : n - 1)};{parts[3]}" };
        yield return node with { Parameters = $"{parts[0]};unsupported;{n};{parts[3]}" };
        yield return node with { Parameters = $"{parts[0]};{parts[1]};{n};target nonsense" };
        yield return node with { Parameters = $"spell;{parts[1]};{n};{parts[3]}" };
        yield return node with { Parameters = $"{node.Parameters};trample" };
        yield return node with { Self = "another creature" };
    }
}
