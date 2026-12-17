using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Layers;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;
using static Majik.Core.Api.Tests.Families.BloodthirstLinesInAGameTests;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
public sealed class BloodthirstProofTests(ITestOutputHelper output)
{
    private const string FamilyId = "line.bloodthirst";
    private const string Fixed = BloodthirstKeywordFamily.Fixed;
    private const string Variable = BloodthirstKeywordFamily.Variable;
    private const string Prowler = "Bloodscale Prowler";
    private const string WoodKin = "Petrified Wood-Kin";

    private readonly BloodthirstKeywordFamily _family = new();

    [Theory]
    [InlineData("1")]
    [InlineData("2")]
    [InlineData("3")]
    [InlineData("6")]
    [InlineData(Variable)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = Fixed)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = Variable)]
    public Task Baseline_EntryReadsActualDamageAndThePrintedValue(string parameter) =>
        ProofRunner.For(new BloodthirstProof()).Baseline(new LineReading("bloodthirst", parameter));

    [Fact]
    [Trait("Category", "Benchmark")]
    public async Task TheAuditKillsChangedValuesAndOmittedLinesInBothPartitions()
    {
        var family = FamilyRegistry.Audited.Single(f => f.Id == FamilyId);
        var cells = FamilyRegistry.Cells.Where(c => c.Family == FamilyId).ToArray();
        var proof = family.Proof!;
        cells.Should().HaveCount(12);
        proof.PoolReadings.Should().HaveCount(5);
        var mutants = proof.Cases.Sum(reading => proof.Mutations(reading).Count);
        var allocated = GC.GetTotalAllocatedBytes(precise: true);
        await Benchmark.OnceAsync(TimeSpan.FromSeconds(30), async () =>
        {
            FamilyAudit.Cells([family], cells, FamilyRegistry.IsRealGame).Should().BeEmpty();
            (await FamilyAudit.Readings([family], cells)).Should().BeEmpty();
            (await FamilyAudit.Mutations([family])).Should().BeEmpty();
            (await FamilyAudit.LineRemovals([family])).Should().BeEmpty();
        }, elapsed => output.WriteLine(
            $"{proof.Cases.Count} readings, {mutants} mutants, 2 omissions: {elapsed.TotalMilliseconds:F0} ms, "
            + $"{GC.GetTotalAllocatedBytes(precise: true) - allocated} allocated bytes"));
    }

    [Theory]
    [InlineData(Fixed)]
    [InlineData(Variable)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = Fixed)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = Variable)]
    public Task ControlChange_TheIncomingControllersOpponentsCount(string partition) => Sweep(partition, Variant.ControlChange);

    [Theory]
    [InlineData(Fixed)]
    [InlineData(Variable)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = Fixed, Wording = "an opponent")]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = Variable, Wording = "your opponents")]
    public Task ThreeSeats_EachOpponentsDamageQualifies(string partition) => Sweep(partition, Variant.ThreeSeats);

    [Theory]
    [InlineData(Fixed)]
    [InlineData(Variable)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = Fixed)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = Variable)]
    public Task Copy_TheCopyEntersWithItsOwnEntryCountersOn(string partition) => Sweep(partition, Variant.Copy);

    private Task Sweep(string partition, Variant variant)
    {
        var cards = Bearers().Where(entry => (entry.Parameter == Variable) == (partition == Variable))
            .ToDictionary(entry => entry.Card, entry => entry.Parameter);
        return ScenarioSweep.Run($"Bloodthirst {partition}", [.. cards.Keys], variant,
            (name, seating) => Plays(name, cards[name], seating), output);
    }

    // CR 400.7, 608.2h, 702.54 — the source may leave, and the returning card is a fresh object.
    [Theory]
    [InlineData(Prowler, 1)]
    [InlineData(WoodKin, 5)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = Fixed)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = Variable)]
    public async Task LastKnownInformation_EntryAndReturnStillCountDamageFromADepartedSource(string name, int expected)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library);
        var source = game.Place(game.Bob, "Grizzly Bears");
        var card = (Permanent)game.Place(game.Alice, name, ZoneType.Library);
        Deal(game, source, game.Bob, 5);
        ScenarioKit.Leave(game, source, ZoneType.Exile);

        await Enter(game, card, game.Alice);
        EntryCountersOn(card).Should().Be(expected);
        var before = card.Ref;
        ScenarioKit.Leave(game, card, ZoneType.Exile);
        await Enter(game, card, game.Alice);
        card.Ref.Should().NotBe(before);
        EntryCountersOn(card).Should().Be(expected);
    }

    // CR 122.6, 614.12 — replacement of placement sees the combined entry amount.
    [Theory]
    [InlineData(Prowler, "Branching Evolution", 4)]
    [InlineData(WoodKin, "Branching Evolution", 12)]
    [InlineData(Prowler, "Solemnity", 0)]
    [InlineData(WoodKin, "Solemnity", 0)]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = Fixed)]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = Variable)]
    public async Task Replacement_TheEntryEventShowsTheFinalEntryCountersOn(string name, string replacement, int expected)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library);
        await ScenarioKit.PutReplacement(game, game.Alice, replacement);
        var card = (Permanent)game.Place(game.Alice, name, ZoneType.Library);
        Deal(game, game.Place(game.Alice, "Grizzly Bears"), game.Bob, 5);
        int? observed = null;
        game.Services.EventBus.Subscribe<CardMovedEvent>(e =>
        {
            if (ReferenceEquals(e.Card, card) && e.ToZone == ZoneType.Battlefield) observed = EntryCountersOn(card);
        });

        await Enter(game, card, game.Alice, otherCounters: 1);
        observed.Should().Be(expected);
        EntryCountersOn(card).Should().Be(expected);
        game.Services.Triggers.PendingCount.Should().Be(0, "Bloodthirst is static (CR 702.54a)");
    }

    [Theory]
    [InlineData("2", 4)]
    [InlineData(Variable, 10)]
    public async Task IdenticalInstancesApplyIndependently(string parameter, int expected)
    {
        (await EnterWithInstances(2)).Should().Be(expected, "CR 702.54c");
        (await EnterWithInstances(1)).Should().NotBe(expected, "the same assertion fails when one instance is lost");

        async Task<int> EnterWithInstances(int count)
        {
            using var game = Table.New(Variant.Plain, ScenarioKit.Library);
            var builder = CardDefinition.Creature("Repeated Bloodthirst", "{1}", 2, 2);
            for (var instance = 0; instance < count; instance++)
                builder.WithAbility(_family.Define(new LineReading("bloodthirst", parameter))!.Value.Single());
            var card = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(builder.Build(), game.Alice), ZoneType.Library);
            Deal(game, game.Place(game.Alice, "Grizzly Bears"), game.Bob, 5);
            await Enter(game, card, game.Alice);
            return EntryCountersOn(card);
        }
    }

    [Fact]
    public void ThePoolReadingsRoundTripWithoutClaimingGrants()
    {
        var readings = (from entry in FamilyCards.PoolLines()
            from line in entry.Lines
            let reading = _family.Read(entry.Card, line.RecordText)
            where reading is not null
            select (entry.Card, line.RecordText, Reading: reading)).ToArray();
        readings.Select(r => r.Card.Name).Should().BeEquivalentTo(Bearers().Select(b => b.Card));
        readings.GroupBy(l => l.Reading.Parameters).ToDictionary(g => g.Key, g => g.Count())
            .Should().BeEquivalentTo(new Dictionary<string, int> { ["1"] = 11, ["2"] = 4, ["3"] = 5, ["6"] = 1, ["X"] = 2 });
        foreach (var (card, text, reading) in readings)
        {
            _family.TryRender(reading).Should().Be(text, card.Name);
            _family.Uncite(_family.Cite(reading), card).Should().Be(reading);
            var value = text == "Bloodthirst X" ? (int?)null : Expected(text["Bloodthirst ".Length..], 1);
            _family.Define(reading)!.Value.Should().Equal(new AbilityDef.Keyword("Bloodthirst") { Value = value });
        }

        foreach (var name in new[] { "Bloodlord of Vaasgoth", "Twins of Discord" })
        {
            var card = Row(name);
            var grant = PrintedLines.Of(card).Single(l => l.RecordText.Contains("bloodthirst ", StringComparison.Ordinal));
            _family.Read(card, grant.RecordText).Should().BeNull();
        }
    }

    [Theory]
    [InlineData("Bloodthirst 0 (Reminder)", "0")]
    [InlineData("Bloodthirst 2147483647", "2147483647")]
    [InlineData("Bloodthirst X (Reminder)", "X")]
    public void AStandaloneLineReadsOnASingleFacePermanent(string line, string parameter)
    {
        var reading = new LineReading("bloodthirst", parameter);
        _family.Read(new CardEntity { TypeLine = "Artifact" }, line).Should().Be(reading);
        _family.TryRender(reading).Should().Be("Bloodthirst " + parameter);
    }

    [Theory]
    [InlineData("Bloodthirst")]
    [InlineData("Bloodthirst ")]
    [InlineData("bloodthirst 1")]
    [InlineData("Bloodthirst x")]
    [InlineData("Bloodthirsty 1")]
    [InlineData("Bloodthirst -1")]
    [InlineData("Bloodthirst +1")]
    [InlineData("Bloodthirst 01")]
    [InlineData("Bloodthirst ١")]
    [InlineData("Bloodthirst 2147483648")]
    [InlineData("Bloodthirst {1}")]
    [InlineData("Bloodthirst  1")]
    [InlineData("Bloodthirst 1: Draw a card.")]
    [InlineData("Bloodthirst 1 when it attacks")]
    [InlineData("Bloodthirst 1, flying")]
    [InlineData("Bloodthirst 1, bloodthirst 2")]
    [InlineData("Flying, bloodthirst 1")]
    [InlineData("(Bloodthirst 1)")]
    public void TheReaderRefusesOtherShapes(string line) => _family.Read(Row(Prowler), line).Should().BeNull();

    [Theory]
    [InlineData("Sorcery", "Bloodthirst 1")]
    [InlineData("Creature // Creature", "Bloodthirst 1")]
    [InlineData("Creature", "LEVEL 2+\nBloodthirst 1")]
    public void TheReaderRefusesSpellsFacesAndSections(string types, string text) =>
        _family.Read(new CardEntity { TypeLine = types, OracleText = text }, "Bloodthirst 1").Should().BeNull();

    [Theory]
    [InlineData("bloodthirst", "", null, null)]
    [InlineData("bloodthirst", "X;X", null, null)]
    [InlineData("bloodthirst", "01", null, null)]
    [InlineData("bloodthirst", "1", "~", null)]
    [InlineData("bloodthirst", "X", null, "extra")]
    [InlineData("prowess", "1", null, null)]
    public void InvalidReadingsNeitherRenderNorDefine(string family, string parameter, string? self, string? rest)
    {
        var reading = new LineReading(family, parameter, self, rest);
        _family.TryRender(reading).Should().BeNull();
        _family.Define(reading).Should().BeNull();
        if (self is null && rest is null) _family.Uncite(_family.Cite(reading)).Should().BeNull();
    }

    [Fact]
    public void PlayersCanPlayExactlyTheFourteenCardsWithEveryLineProved()
    {
        string[] playable =
        [
            "Bloodrage Vampire", Prowler, "Blood Ogre", "Duskhunter Bat", "Gorehorn Minotaurs", "Scab-Clan Mauler",
            "Stormblood Berserker", "Vampire Outcasts", "Ghor-Clan Savage", "Carnage Wurm", "Furyborn Hellkite",
            // Their other line is a pair blocking restriction (CR 509.1b), proved by the blocking-pair family.
            "Battering Wurm", "Skarrgan Pit-Skulk",
            // Islandwalk is proved by the landwalk family (CR 702.14).
            "Lurking Crocodile",
        ];
        (string Card, int[] OpenLines)[] refused =
        [
            ("Bloodlord of Vaasgoth", [3]), ("Bogardan Lancer", [2]),
            ("Burning-Tree Bloodscale", [2, 3]), ("Gristleback", [2]), ("Indoraptor, the Perfect Hybrid", [3]),
            (WoodKin, [1, 3]), ("Rabble-Rouser", [2]), ("Skarrgan Firebird", [3]),
            ("Skarrgan Skybreaker", [2]), ("Twins of Discord", [1, 2]),
        ];

        var repo = EmbeddedCardRepository.Shared;
        var surveyed = Bearers().Select(entry => entry.Card).Append("Twins of Discord").ToArray();
        surveyed.Should().BeEquivalentTo(playable.Concat(refused.Select(r => r.Card)));
        using var playersGame = new TestGame(carol: new(), playersGame: true);
        CardPlayability.RefusedIn(surveyed, repo, seats: 3).Select(r => r.Name).Should().BeEquivalentTo(refused.Select(r => r.Card));
        foreach (var name in playable)
        {
            CardImplementation.RefusalOf(playersGame.Game.CreateCard(playersGame.Alice, name)).Should().BeNull(name);
            var record = CardRecords.All[name];
            CardRecords.Judge(Row(name), record).Should().BeNull(name);
            record.Lines.Should().ContainSingle(l => l.ProvedBy.Any(p => p.StartsWith("family:bloodthirst(", StringComparison.Ordinal)));
        }
        foreach (var (name, lines) in refused)
        {
            CardImplementation.RefusalOf(playersGame.Game.CreateCard(playersGame.Alice, name)).Should().NotBeNull(name);
            var generation = DefinitionGenerator.Generate(Row(name));
            generation.Card.Should().BeNull(name);
            generation.Refusals.Should().HaveCount(lines.Length, name);
            foreach (var line in lines) generation.Refusals.Should().Contain(r => r.StartsWith($"line {line}", StringComparison.Ordinal));
        }
    }

    private static CardEntity Row(string name) => EmbeddedCardRepository.Shared.GetByName(name)!;
}
