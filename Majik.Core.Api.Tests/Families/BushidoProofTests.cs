using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Layers;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;
using static Majik.Core.Api.Tests.Families.BushidoLinesInAGameTests;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
public sealed class BushidoProofTests(ITestOutputHelper output)
{
    private const string FamilyId = "line.bushido";
    private const string One = BushidoKeywordFamily.One;
    private const string Greater = BushidoKeywordFamily.GreaterThanOne;
    private const string Retainer = "Devoted Retainer";
    private const string Avenger = "Jade Avenger";

    private static readonly BushidoKeywordFamily Family = new();
    private static readonly CardEntity Creature = new() { Name = "Fixture", TypeLine = "Creature" };
    private static readonly string[] Unlocked =
    [
        "Araba Mothrider", "Battle-Mad Ronin", Retainer, "Inner-Chamber Guard", Avenger, "Kitsune Blademaster",
        "Kuro's Taken", "Mothrider Samurai", "Nagao, Bound by Honor", "Nezumi Ronin", "Ronin Cavekeeper", "Ronin Houndmaster",
        "Samurai Enforcers", "Silverstorm Samurai", "Sokenzan Spellblade",
    ];

    // CR 702.45b — each instance fires separately, even when two print the same number.
    [Theory]
    [InlineData("1")]
    [InlineData("2")]
    [InlineData("5")]
    [InlineData("1;2")]
    [InlineData("2;2")]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = One)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = Greater)]
    public Task Baseline_EveryReadingGetsOneBonusPerInstance(string parameters) =>
        ProofRunner.For(new BushidoProof()).Baseline(new LineReading("bushido", parameters));

    [Fact]
    public async Task EveryReadingAndItsMutants_AreAudited()
    {
        var family = FamilyRegistry.Audited.Single(f => f.Id == FamilyId);
        var cells = FamilyRegistry.Cells.Where(c => c.Family == FamilyId).ToArray();
        var proof = family.Proof!;
        cells.Should().HaveCount(12);
        proof.PoolReadings.Should().HaveCount(3);
        var mutants = proof.Cases.Sum(r => proof.Mutations(r).Count);
        var allocated = GC.GetTotalAllocatedBytes(precise: true);
        await Benchmark.OnceAsync(TimeSpan.FromSeconds(30), async () =>
        {
            FamilyAudit.Cells([family], cells, FamilyRegistry.IsRealGame).Should().BeEmpty();
            (await FamilyAudit.Readings([family], cells)).Should().BeEmpty();
            (await FamilyAudit.Mutations([family])).Should().BeEmpty();
            (await FamilyAudit.LineRemovals([family])).Should().BeEmpty();
        }, elapsed => output.WriteLine($"{proof.PoolReadings.Count} pool readings, {proof.Cases.Count} total cases, {mutants} mutants, "
            + $"{proof.Cases.Select(proof.PartitionOf).Distinct().Count()} line removals, "
            + $"{elapsed.TotalMilliseconds:F0} ms, {GC.GetTotalAllocatedBytes(precise: true) - allocated} allocated bytes"));
    }

    [Fact]
    public void EachPoolLine_RendersAndDefinesThePrintedValues()
    {
        var lines = (from entry in FamilyCards.PoolLines()
            from line in entry.Lines
            let reading = Family.Read(entry.Card, line.RecordText)
            where reading is not null
            select (entry.Card, line.RecordText, Reading: reading)).ToArray();
        lines.Should().HaveCount(35);
        lines.GroupBy(l => l.Reading.Parameters).ToDictionary(g => g.Key, g => g.Count())
            .Should().BeEquivalentTo(new Dictionary<string, int> { ["1"] = 25, ["2"] = 9, ["5"] = 1 });

        foreach (var (card, text, reading) in lines)
        {
            Family.TryRender(reading).Should().Be(LineText.Bare(text), card.Name);
            var values = PrintedValues(text).Select(n => (AbilityDef)new AbilityDef.Keyword("Bushido") { Value = n });
            Family.Define(reading)!.Value.Should().Equal(values);
            Family.Uncite(Family.Cite(reading), card).Should().Be(reading);
        }
    }

    [Theory]
    [InlineData("Bushido")]
    [InlineData("Bushido X")]
    [InlineData("Bushido {1}")]
    [InlineData("Bushido 01")]
    [InlineData("Bushido 0")]
    [InlineData("Bushido -1")]
    [InlineData("Bushido +1")]
    [InlineData("Bushido 2147483648")]
    [InlineData("Bushido ١")]
    [InlineData("Bushido 1, flying")]
    [InlineData("Double strike, bushido 2")]
    [InlineData("Bushido 1 (Reminder), bushido 0")]
    [InlineData("\"Bushido 1\"")]
    [InlineData("It gains bushido 1.")]
    [InlineData("Bushido 1 until end of turn")]
    [InlineData("Kenzo the Hardhearted: Bushido 2")]
    public void TheReaderRefusesTextOutsideTheWholeFixedKeyword(string text) =>
        Family.Read(Creature, text).Should().BeNull();

    [Theory]
    [InlineData("")]
    [InlineData("01")]
    [InlineData("2;")]
    [InlineData("0")]
    [InlineData("1;2147483648")]
    [InlineData("1;flying")]
    public void MalformedReadingsHaveNeitherARenderNorADefinition(string parameters)
    {
        var reading = new LineReading("bushido", parameters);
        Family.TryRender(reading).Should().BeNull();
        Family.Define(reading).Should().BeNull();
        Family.Uncite(Family.Cite(reading)).Should().BeNull();
    }

    [Fact]
    public void OnlyAnUnsectionedSingleFaceCreatureLineIsRead()
    {
        const string line = "Bushido 2";
        Family.Read(new CardEntity { TypeLine = "Artifact" }, line).Should().BeNull();
        Family.Read(new CardEntity { TypeLine = "Creature // Creature" }, line).Should().BeNull();
        Family.Read(new CardEntity { TypeLine = "Creature", OracleText = "LEVEL 2+\n" + line }, line).Should().BeNull();
        var reading = Family.Read(Creature, line + " (Reminder), bushido 1, bushido 2");
        reading.Should().Be(new LineReading("bushido", "2;1;2"));
        Family.TryRender(reading!).Should().Be("Bushido 2, bushido 1, bushido 2");
        Family.Define(reading!)!.Value.Should().Equal(
            new AbilityDef.Keyword("Bushido") { Value = 2 }, new AbilityDef.Keyword("Bushido") { Value = 1 },
            new AbilityDef.Keyword("Bushido") { Value = 2 });
    }

    [Fact]
    public void OnlyTheCardsWithEveryLineProvedArePlayable()
    {
        var repo = EmbeddedCardRepository.Shared;
        var pool = FamilyCards.PoolLines().Where(entry => entry.Lines.Any(l => Family.Read(entry.Card, l.RecordText) is not null))
            .Select(entry => entry.Card.Name).ToArray();
        var refused = CardPlayability.RefusedIn(pool, repo);
        pool.Except(refused.Select(card => card.Name)).Should().BeEquivalentTo(Unlocked);
        foreach (var name in Unlocked)
        {
            var proof = CardRecords.All[name].Lines;
            proof.Should().OnlyContain(line => line.IsProved, name);
            proof.Should().ContainSingle(line => line.ProvedBy.Any(p => p.StartsWith("family:bushido(", StringComparison.Ordinal)));
        }
        foreach (var refusal in refused)
        {
            refusal.Reason.Should().NotBeNullOrWhiteSpace();
            var generation = DefinitionGenerator.Generate(repo.GetByName(refusal.Name)!);
            generation.Card.Should().BeNull(refusal.Name);
            output.WriteLine($"{refusal.Name} — {refusal.Reason} Generator: {string.Join("; ", generation.Refusals)}.");
        }
    }

    [Theory]
    [InlineData(One)]
    [InlineData(Greater)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = One)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = Greater)]
    public Task ControlChange_EveryClaimedCard(string partition) =>
        new BushidoProof().Sweep(partition, Variant.ControlChange, Plays, output);

    [Theory]
    [InlineData(One)]
    [InlineData(Greater)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = One)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = Greater)]
    public Task ThreeSeats_EveryClaimedCard(string partition) =>
        new BushidoProof().Sweep(partition, Variant.ThreeSeats, Plays, output);

    [Theory]
    [InlineData(One)]
    [InlineData(Greater)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = One)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = Greater)]
    public Task Copy_EveryClaimedCard(string partition) =>
        new BushidoProof().Sweep(partition, Variant.Copy, Plays, output);

    [Theory]
    [InlineData(Retainer, 1, "Cloudshift")]
    [InlineData(Avenger, 2, "Cloudshift")]
    [InlineData(Avenger, 2, "Path to Exile")]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = One)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = Greater)]
    public Task LastKnownInformation_TheOldTriggerCannotPumpASuccessor(string name, int value, string spell) =>
        RespondToBushido(name, value, spell);

    [Theory]
    [InlineData(Retainer, 1)]
    [InlineData(Avenger, 2)]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = One)]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = Greater)]
    public Task Replacement_RegenerationKeepsTheSameObjectAndTheFiring(string name, int value) =>
        RespondToBushido(name, value, "Murder");

    // CR 400.7, 506.4, 701.19: blinking or exiling the source loses the object. Regeneration preserves it.
    private static async Task RespondToBushido(string name, int value, string spellName)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library);
        var bearer = Table.Of(game).Put(name);
        var other = Body(game, game.Bob);
        var (power, toughness) = Stats(bearer);
        var original = bearer.Ref;
        var spell = game.Place(game.Alice, spellName, ZoneType.Hand);
        var regenerates = spellName == "Murder";
        game.Script(game.Alice).QueueTargets([bearer]);
        if (spellName == "Path to Exile") game.Script(game.Alice).QueueYesNo(false);
        QueueCombat(game, game.Alice, game.Bob, bearer, other);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            Firings(game).Should().ContainSingle().Which.KeywordValue.Should().Be(value);
            if (regenerates) bearer.AddRegenerationShield();
            game.AddMana(game.Alice, regenerates ? "CBB" : "W");
            return new PriorityAction.CastSpell(spell, []);
        });
        var observed = new List<(bool SameObject, ZoneType Zone, bool Attacking, (int, int) Stats)>();
        game.Services.EventBus.Subscribe<StackObjectResolvedEvent>(e =>
        {
            if (e.StackObject is TriggeredAbility { KeywordName: "Bushido" })
                observed.Add((bearer.Ref == original, bearer.Zone, bearer.IsAttacking(), Stats(bearer)));
        });

        await game.RunTurnAsync(game.Alice);

        var zone = spellName == "Path to Exile" ? ZoneType.Exile : ZoneType.Battlefield;
        var bonus = regenerates ? value : 0;
        observed.Should().ContainSingle().Which.Should().Be((regenerates, zone, false, (power + bonus, toughness + bonus)));
        Stats(bearer).Should().Be((power, toughness));
        bearer.RegenerationShieldCount.Should().Be(0);
    }
}
