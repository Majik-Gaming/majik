using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The six scenarios of "This [permanent] enters tapped." and "[Own name] enters tapped." (CR 614.1c, 614.12). The family
/// reads a land, an artifact, a creature, an enchantment or a permanent that says "This ..." and a one-face permanent
/// that names itself; the pool prints the first three and the own name, each its own partition.
/// </summary>
[Trait("Category", "Guard")]
public sealed class EntersTappedProofTests(ITestOutputHelper output)
{
    private const string FamilyId = "line.enters-tapped";
    private const string Land = "land";
    private const string Artifact = "artifact";
    private const string Creature = "creature";
    private const string OwnName = "own name";
    private const string NamedRendering = "~ enters tapped.";

    private static EntersTappedProof Proof() => new();

    private static CardEntity Card(string name, string typeLine, string text) =>
        new() { Name = name, TypeLine = typeLine, OracleText = text };

    [Fact]
    public void EveryPrintingOfTheThisWording_ReadsRoundTripsAndCites()
    {
        var family = FamilyRegistry.Reader<EntersTappedFamily>();
        var lines = FamilyCards.PoolLines()
            .SelectMany(c => c.Lines.Select(l => (c.Card, l.RecordText)))
            .Where(l => Regex.IsMatch(l.RecordText, @"^This (land|artifact|creature|enchantment|permanent) enters tapped\.$")).ToList();
        lines.Should().HaveCount(501);

        foreach (var (card, text) in lines)
        {
            var reading = Assert.IsType<LineReading>(family.Read(card, text));
            (reading.Parameters, reading.Rest).Should().Be(("this", null));
            text.Should().Be($"This {reading.Self} enters tapped.");
            family.TryRender(reading).Should().Be(text);
            family.Uncite(family.Cite(reading), card).Should().Be(reading);
        }

        lines.GroupBy(l => family.Read(l.Card, l.RecordText)!.Self).ToDictionary(g => g.Key!, g => g.Count())
            .Should().Equal(new Dictionary<string, int> { [Land] = 414, [Artifact] = 46, [Creature] = 41 });
    }

    [Theory]
    [InlineData("Alirios, Enraptured", "Alirios")]
    [InlineData("Boseiju, Who Shelters All", "Boseiju")]
    [InlineData("Ebondeath, Dracolich", "Ebondeath")]
    [InlineData("Five Hundred Year Diary", "Five Hundred Year Diary")]
    [InlineData("Hall of the Bandit Lord", "Hall of the Bandit Lord")]
    [InlineData("Karn's Sylex", "Karn's Sylex")]
    [InlineData("Minas Morgul, Dark Fortress", "Minas Morgul")]
    [InlineData("Nyx Lotus", "Nyx Lotus")]
    [InlineData("Taeko, the Patient Avalanche", "Taeko")]
    [InlineData("Teferi's Isle", "Teferi's Isle")]
    [InlineData("Timeless Lotus", "Timeless Lotus")]
    [InlineData("Untaidake, the Cloud Keeper", "Untaidake")]
    [InlineData("Whiplash, Vengeful Engineer", "Whiplash")]
    [InlineData("Winter Soldier, Bucky Barnes", "Winter Soldier")]
    public void EveryPrintingOfTheOwnNameWording_ReadsRoundTripsAndCites(string name, string printedName)
    {
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        var text = $"{printedName} enters tapped.";
        PrintedLines.Of(card).Should().ContainSingle(line => line.RecordText == text);

        var family = FamilyRegistry.Reader<EntersTappedFamily>();
        var reading = Assert.IsType<LineReading>(family.Read(card, text));
        reading.Should().Be(new LineReading("enters-tapped", "name", "~"));
        family.TryRender(reading).Should().Be(NamedRendering);
        family.Cite(reading).Should().Be("family:enters-tapped(name)");
        family.Uncite("family:enters-tapped(name)", card).Should().Be(reading);
        family.Define(reading)!.Value.Single().Should().Be(new EntersTappedDef());
    }

    [Theory]
    [InlineData("enchantment", "Enchantment")]
    [InlineData("permanent", "Artifact")]
    public void AnotherNoun_IsReadAsItsOwnSelf(string noun, string type)
    {
        var text = $"This {noun} enters tapped.";
        var family = new EntersTappedFamily();
        var reading = family.Read(Card("Fixture", type, text), text)!;

        (reading.Parameters, reading.Self).Should().Be(("this", noun));
        family.TryRender(reading).Should().Be(text);
        family.Define(reading)!.Value.Single().Should().Be(new EntersTappedDef());
    }

    [Theory]
    [InlineData("This land enters tapped unless you control a Forest.")]
    [InlineData("This land enters tapped unless you have two or more opponents.")]
    [InlineData("This land enters tapped with a charge counter on it.")]
    [InlineData("This land enters the battlefield tapped.")]
    [InlineData("This land enters tapped. You gain 1 life.")]
    [InlineData("This land enters untapped.")]
    [InlineData("This planeswalker enters tapped.")]
    [InlineData("This land enter tapped.")]
    [InlineData("This land enters tapped")]
    [InlineData("Each land enters tapped.")]
    [InlineData("Lands you control enter tapped.")]
    [InlineData("You may have this land enter tapped.")]
    [InlineData("If you control two or more other lands, this land enters tapped.")]
    [InlineData("this land enters tapped.")]
    public void OtherWordings_DoNotReadAsThisFamily(string text) =>
        new EntersTappedFamily().Read(Card("Fixture Land", "Land", text), text).Should().BeNull();

    [Theory]
    [InlineData("Fixture Lotus", "Legendary Artifact", "Fixture Lotus enters tapped.", true)]
    [InlineData("Fixture Lotus, Keeper of Tests", "Legendary Creature — Human", "Fixture Lotus enters tapped.", true)]
    [InlineData("Fixture Lotus, Keeper of Tests", "Legendary Creature — Human", "Fixture Lotus, Keeper of Tests enters tapped.", true)]
    [InlineData("Fixture Lotus", "Legendary Artifact", "Another Lotus enters tapped.", false)]
    [InlineData("Boseiju, Who Shelters All", "Legendary Land", "Boseiju, Who Endures enters tapped.", false)]
    [InlineData("Fixture Lotus", "Legendary Artifact", "~ enters tapped.", false)]
    [InlineData("Fixture Lotus", "Legendary Artifact", "Fixture Lotus enters the battlefield tapped.", false)]
    [InlineData("Fixture Lotus", "Legendary Artifact", "Fixture Lotus enters tapped unless you control a Forest.", false)]
    [InlineData("Fixture Lotus", "Legendary Artifact", "Fixture Lotus enters tapped. You gain 1 life.", false)]
    [InlineData("Fixture Lotus", "Legendary Artifact", "Fixture Lotus enters tapped", false)]
    [InlineData("Fixture Lotus", "Legendary Artifact", "Fixture enters tapped.", false)]
    [InlineData("Fixture Lotus", "Legendary Artifact", "Choose one —\n• Fixture Lotus enters tapped.\n• Draw a card.", false)]
    [InlineData("Fixture Lotus", "Instant", "Fixture Lotus enters tapped.", false)]
    [InlineData("Fixture Lotus", "Sorcery", "Fixture Lotus enters tapped.", false)]
    [InlineData("Fixture // Lotus", "Artifact // Artifact", "Fixture enters tapped.", false)]
    [InlineData("Fixture Lotus // Other Face", "Artifact", "Other Face enters tapped.", false)]
    public void TheOwnNameWording_IsReadOnlyOnAOneFacePermanentNamingItself(string name, string type, string text, bool read)
    {
        var card = Card(name, type, text);
        // The line asked about is the printed paragraph; a card with several is read for the one that names itself.
        var reading = new EntersTappedFamily().Read(card, text.Contains('\n', StringComparison.Ordinal) ? "Fixture Lotus enters tapped." : text);

        (reading is not null).Should().Be(read);
        if (read) reading.Should().Be(new LineReading("enters-tapped", "name", "~"));
    }

    [Fact]
    public void TheOwnNameWording_IsNotReadWithoutACard() =>
        new EntersTappedFamily().Read(null, "Fixture Lotus enters tapped.").Should().BeNull();

    [Fact]
    public void TheOwnNameWording_DoesNotBorrowTheNameOfAnotherFace()
    {
        const string text = "Other Face enters tapped.";
        var card = Card("Fixture Lotus", "Legendary Artifact", text);
        card.Faces = [new("Other Face", TypeLine: "Artifact")];

        new EntersTappedFamily().Read(card, text).Should().BeNull();
    }

    [Theory]
    [InlineData("another-family", "this", "land", null)]
    [InlineData("enters-tapped", "this", "planeswalker", null)]
    [InlineData("enters-tapped", "this", null, null)]
    [InlineData("enters-tapped", "this", "~", null)]
    [InlineData("enters-tapped", "this", "land", "you gain 1 life")]
    [InlineData("enters-tapped", "another", "land", null)]
    [InlineData("enters-tapped", "name", "land", null)]
    [InlineData("enters-tapped", "name", null, null)]
    [InlineData("enters-tapped", "name", "~", "you gain 1 life")]
    public void UnsupportedReadings_HaveNoDefinition(string family, string parameters, string? self, string? rest)
    {
        var reading = new LineReading(family, parameters, self, rest);
        var reader = new EntersTappedFamily();

        reader.TryRender(reading).Should().BeNull();
        reader.Define(reading).Should().BeNull();
    }

    [Theory]
    [InlineData("this", Land)]
    [InlineData("this", Artifact)]
    [InlineData("this", Creature)]
    [InlineData("name", "~")]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = Land)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = Artifact)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = Creature)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = OwnName)]
    public Task Baseline_EveryPrintedReading_ThroughTheDefinition(string parameters, string self) =>
        ProofRunner.For(Proof()).Baseline(new LineReading("enters-tapped", parameters, self));

    [Theory]
    [InlineData("enchantment")]
    [InlineData("permanent")]
    public Task AnotherNoun_EntersTapped(string noun) => Baseline_EveryPrintedReading_ThroughTheDefinition("this", noun);

    [Fact]
    public void ThePool_PrintsThreeNounsAndTheOwnName() =>
        Proof().PoolReadings.Select(row => (row.Parameters, row.Self)).Should()
            .Equal(("name", "~"), ("this", Artifact), ("this", Creature), ("this", Land));

    [Fact]
    public void TheReadingAndItsMutants_AreAudited()
    {
        var family = FamilyRegistry.Audited.Single(f => f.Id == FamilyId);
        var cells = FamilyRegistry.Cells.Where(c => c.Family == FamilyId).ToList();
        Benchmark.Within(TimeSpan.FromSeconds(30), () => Task.Run(async () =>
        {
            FamilyAudit.Cells([family], cells, FamilyRegistry.IsRealGame).Should().BeEmpty();
            (await FamilyAudit.Readings([family], cells)).Should().BeEmpty();
            (await FamilyAudit.Mutations([family])).Should().BeEmpty();
            (await FamilyAudit.LineRemovals([family])).Should().BeEmpty();
        }).GetAwaiter().GetResult(), elapsed => output.WriteLine($"audit in {elapsed.TotalMilliseconds:F0} ms"));
    }

    [Theory]
    [InlineData(Land)]
    [InlineData(Artifact)]
    [InlineData(Creature)]
    [InlineData(OwnName)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = Land)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = Artifact)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = Creature)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = OwnName)]
    public Task ControlChange_ItEntersTappedUnderAPlayerWhoDoesNotOwnIt(string partition) =>
        Proof().Sweep(partition, Variant.ControlChange, EntersTappedLinesInAGameTests.Plays, output);

    [Theory]
    [InlineData(Land)]
    [InlineData(Artifact)]
    [InlineData(Creature)]
    [InlineData(OwnName)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = Land)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = Artifact)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = Creature)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = OwnName)]
    public Task ThreeSeats_ItEntersTappedForTheThirdSeat_AndTapsNothingElse(string partition) =>
        Proof().Sweep(partition, Variant.ThreeSeats, EntersTappedLinesInAGameTests.Plays, output);

    [Theory]
    [InlineData(Land)]
    [InlineData(Artifact)]
    [InlineData(Creature)]
    [InlineData(OwnName)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = Land)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = Artifact)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = Creature)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = OwnName)]
    public Task Copy_ATokenCopyEntersTappedUnderItsOwnController(string partition) =>
        Proof().Sweep(partition, Variant.Copy, EntersTappedLinesInAGameTests.Plays, output);

    /// <summary>CR 614.1c, 614.6 — another replacement effect turns the entry into an exile: the permanent never
    /// arrives, so it is not tapped and nothing taps it.</summary>
    [Theory]
    [InlineData(Land)]
    [InlineData(Artifact)]
    [InlineData(Creature)]
    [InlineData(OwnName)]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = Land)]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = Artifact)]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = Creature)]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = OwnName)]
    public void Replacement_AnEntryReplacedByExile_ArrivesNowhereAndIsNotTapped(string partition)
    {
        foreach (var replaced in new[] { false, true })
        {
            using var game = new TestGame();
            var card = (Permanent)EntersTappedProof.Build(game.Alice, EntersTappedProof.Reading(partition));
            game.Place(game.Alice, card, ZoneType.Hand);
            if (replaced)
                game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
                    (move, _) => move.Card == card && move.ToZone == ZoneType.Battlefield,
                    (move, _) => move with { ToZone = ZoneType.Exile }));
            var taps = game.Record<PermanentTappedEvent>();
            var entered = game.Record<CardMovedEvent>();

            using (game.Game.EnterScope())
                game.Services.Zones.MoveCard(card, ZoneType.Hand, ZoneType.Battlefield, game.Alice);

            card.Zone.Should().Be(replaced ? ZoneType.Exile : ZoneType.Battlefield);
            card.IsTapped.Should().Be(!replaced);
            var move = entered.Should().ContainSingle().Which;
            move.Card.Should().BeSameAs(card);
            move.ToZone.Should().Be(replaced ? ZoneType.Exile : ZoneType.Battlefield);
            taps.Should().BeEmpty("it arrives tapped, it is not tapped afterwards");
        }
    }

    /// <summary>CR 616.1 — with Spelunking ("lands you control enter untapped") beside the land's own line, its controller
    /// orders the two, and so decides the result. One prompt is asked for the two.</summary>
    [Fact]
    public async Task Replacement_AgainstSpelunking_TheControllerChoosesTheOrder()
    {
        var results = new List<bool>();
        foreach (var order in new[] { 0, 1 })
        {
            using var game = new TestGame();
            game.Place(game.Alice, "Spelunking");
            var script = game.Script(game.Alice);
            script.QueueReplacementOrder(order);

            results.Add(((Permanent)await game.EnterAsync(game.Alice,
                EntersTappedProof.Build(game.Alice, EntersTappedProof.Reading(Land)))).IsTapped);

            script.ReplacementOrdersAsked.Should().ContainSingle();
        }

        results.Should().BeEquivalentTo([false, true]);
    }

    /// <summary>CR 614.1, 616.1 — Thalia taps an opponent's creature or nonbasic land as it enters, whatever its own line
    /// says: it arrives tapped once, with no tap afterwards.</summary>
    [Theory]
    [InlineData(Land)]
    [InlineData(Creature)]
    public async Task Replacement_AnotherEffectsTapAgrees(string partition)
    {
        using var game = new TestGame();
        await game.EnterAsync(game.Alice, "Thalia, Heretic Cathar");
        var taps = game.Record<PermanentTappedEvent>();

        foreach (var controller in game.Players)
        {
            var card = (Permanent)await game.EnterAsync(controller, EntersTappedProof.Build(controller, EntersTappedProof.Reading(partition)));
            card.IsTapped.Should().BeTrue();
        }

        taps.Should().BeEmpty();
    }
}

public sealed class EntersTappedProof : WholeLineProof<EntersTappedFamily>
{
    internal static LineReading Reading(string partition) => partition == "own name"
        ? new LineReading("enters-tapped", "name", WholeLineFamily.OwnName)
        : new LineReading("enters-tapped", "this", partition);

    public override string PartitionOf(LineReading node) => node.Self == WholeLineFamily.OwnName ? "own name" : node.Self ?? "";

    protected override CardEntity Host(LineReading node) => new()
    {
        Name = "Fixture Lotus",
        TypeLine = node.Self switch
        {
            "land" => "Land",
            "creature" => "Creature — Fixture",
            "enchantment" => "Enchantment",
            _ => "Artifact",
        },
        OracleText = node.Self == WholeLineFamily.OwnName ? "Fixture Lotus enters tapped." : $"This {node.Self} enters tapped.",
    };

    public override void Arrange(LineReading node, Scene scene) { }

    internal static Card Build(Majik.Core.Players.Player owner, LineReading node, bool omitLine = false)
    {
        var definition = node.Self switch
        {
            "land" => CardDefinition.Land("Fixture Land"),
            "creature" => CardDefinition.Creature("Fixture Creature", "", 2, 2),
            "enchantment" => CardDefinition.Enchantment("Fixture Enchantment", "{1}"),
            _ => CardDefinition.Artifact("Fixture Lotus", "{1}"),
        };
        if (!omitLine) definition.WithAbility(new EntersTappedFamily().Define(node)!.Value.Single());
        return (Card)DefinitionBuild.Build(definition.Build(), owner);
    }

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var arrived = new List<(ICard Card, bool Tapped)>();
        scene.Game.Services.EventBus.Subscribe<CardMovedEvent>(e =>
        {
            if (e.ToZone == ZoneType.Battlefield && e.Card is Permanent p) arrived.Add((p, p.IsTapped));
        });
        var card = (Permanent)await scene.Game.EnterAsync(scene.You, Build(scene.You, node, omitLine));
        scene.Facts["tapped"] = card.IsTapped;
        scene.Facts["arrived"] = arrived.Where(a => ReferenceEquals(a.Card, card)).Select(a => (bool?)a.Tapped).SingleOrDefault();
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        scene.Facts["tapped"].Should().Be(true, "the line taps it");
        scene.Facts["arrived"].Should().Be(true, "it arrives tapped; it is not tapped afterwards (CR 614.1c)");
        after[0].Life.Should().Be(before[0].Life);
        ScenarioKit.Unchanged(before, after, Enumerable.Range(1, after.Seats.Count - 1).ToArray());
    }

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node) =>
        [node with { Parameters = node.Parameters == "this" ? "name" : "this" }];
}
