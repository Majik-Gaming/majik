using FluentAssertions;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;
using Majik.Core.Api.Tests.Catalog;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// Standalone hexproof or shroud on single-face permanents (CR 207.2, 702.11b, 702.18a).
/// The games play each claimed card by name and check that the targeting judge rechecks current controller
/// and abilities when a spell is already pending (CR 115, 608.2b).
/// </summary>
public sealed class StaticKeywordProof : WholeLineProof<StaticKeywordFamily>
{
    private const string HostName = "Static Keyword Creature";
    private const string Choices = "static keyword choices";
    private static readonly CardEntity Creature = new() { Name = HostName, TypeLine = "Creature" };
    private static readonly TargetSpec PermanentTarget = TargetSpec.Target("target permanent");

    private sealed record Outcome(bool OpponentOffered, bool ControllerOffered, bool ControllerAffected);

    protected override CardEntity Host(LineReading node) => Creature;

    public override void Arrange(LineReading node, Scene scene) =>
        scene.Game.Place(scene.Game.Bob, "Hill Giant");

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var abilities = Family.Define(node) ?? throw new InvalidOperationException("Missing keyword definition");
        var subject = PutHost(scene.Game, CardDefinition.Creature(HostName, "{0}", 2, 2), omitLine ? [] : abilities);
        scene.Facts[Choices] = await Exercise(scene.Game, subject, scene.Game.Alice,
            (Permanent)scene.Game.Bob.Zones.Battlefield.GetCards().Single());
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after) =>
        scene.Facts[Choices].Should().Be(Expected(node.Parameters), "CR 702.11b, 702.18a");

    private static Outcome Expected(string keyword) => new(false, keyword == "hexproof", keyword == "hexproof");

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        yield return node with { Parameters = "" };
        yield return node with { Parameters = node.Parameters == "shroud" ? "hexproof" : "shroud" };
        yield return node with { Parameters = "hexproof from blue" };
    }

    private static Permanent PutHost(TestGame game, CardDefinitionBuilder definition, IEnumerable<AbilityDef> abilities)
    {
        foreach (var ability in abilities) definition.WithAbility(ability);
        return game.Place(game.Alice, (Permanent)DefinitionBuild.Build(definition.Build(), game.Alice));
    }

    internal static async Task NegativeControl(string? marker, bool opponentOffered, bool controllerOffered)
    {
        using var game = new TestGame();
        var subject = PutHost(game, CardDefinition.Creature(HostName, "{0}", 2, 2),
            marker is null ? [] : [new AbilityDef.Keyword(marker)]);
        var comparator = (Permanent)game.Place(game.Bob, "Hill Giant");
        (await Exercise(game, subject, game.Alice, comparator))
            .Should().Be(new Outcome(opponentOffered, controllerOffered, controllerOffered));
    }

    internal static async Task PlayLand(LineReading reading)
    {
        using var game = new TestGame();
        var abilities = new StaticKeywordFamily().Define(reading)!.Value;
        var subject = PutHost(game, CardDefinition.Land("Static Keyword Land"), abilities);
        var comparator = (Permanent)game.Place(game.Bob, "Forest");
        (await Exercise(game, subject, game.Alice, comparator))
            .Should().Be(new Outcome(false, true, true), "CR 702.11b applies to any permanent");
    }

    internal static IReadOnlyList<object> Candidates(TestGame game, Player player, ICard source) =>
        TargetEvaluator.Candidates(PermanentTarget, game.Context(player), new TargetChooser(player, source));

    internal static async Task Plays(string name, Variant variant, bool omitLine = false)
    {
        using var game = Table.New(variant, ScenarioKit.Library);
        var table = Table.Of(game);
        // The original and its new controller each need the land that keeps this CDA creature alive.
        if (name == "Dungrove Elder")
        {
            game.Place(table.Owner, "Forest");
            if (table.You != table.Owner) game.Place(table.You, "Forest");
        }
        var subject = PutSubject(game, table, name);
        var keyword = FamilyRegistry.LineFamily("static-keyword").LinesOf(name).Single().Parameters;
        if (omitLine) FamilyAudit.RemoveKeyword(game, subject, keyword);
        var comparator = (Permanent)game.Place(table.Foe, "Hill Giant");
        var before = Snapshot.Of(game);

        (await Exercise(game, subject, table.You, comparator))
            .Should().Be(Expected(keyword), $"{name} under {variant} (CR 702.11b, 702.18a)");
        if (variant == Variant.ThreeSeats) ScenarioKit.Unchanged(before, Snapshot.Of(game), 0, 1);
    }

    private static Permanent PutSubject(TestGame game, Table table, string name)
    {
        var aura = EmbeddedCardRepository.Shared.GetByName(name)!.TypeLine.Contains("Aura", StringComparison.Ordinal);
        if (!aura) return table.Put(name);

        var host = (Permanent)game.Place(table.You, "Grizzly Bears");
        if (table.Variant != Variant.Copy)
        {
            var subject = table.Put(name);
            subject.AttachTo(host);
            return subject;
        }

        var original = table.Stage(name);
        var copy = TokenFactory.CreateCopies(original, table.You, auraEntry: AuraEntry.AttachedTo(host)).Single();
        ScenarioKit.Leave(game, original, ZoneType.Exile);
        return copy;
    }

    private static async Task<Outcome> Exercise(TestGame game, Permanent subject, Player controller, Permanent comparator)
    {
        var spell = game.Place(controller, "Beast Within", ZoneType.Hand);
        var offeredToFoe = false;
        foreach (var opponent in game.Players.Where(player => player != controller))
        {
            var candidates = Candidates(game, opponent, spell);
            candidates.Should().Contain(comparator, "the targeting request has a legal permanent");
            offeredToFoe |= candidates.Contains(subject);
        }

        var own = Candidates(game, controller, spell);
        own.Should().Contain(comparator);
        if (!own.Contains(subject)) return new Outcome(offeredToFoe, false, false);
        game.AddMana(controller, "2G");
        var cast = await game.CastAsync(controller, spell, subject);
        cast.Should().BeTrue();
        await game.ResolveAsync();
        // The Beast shows that the spell affected a legal target, even if the target had Prowess or could not be destroyed.
        var affected = controller.Zones.Battlefield.GetCards().OfType<Permanent>()
            .Any(card => card != subject && card.IsToken && card.Name == "Beast Token");
        return new Outcome(offeredToFoe, true, affected);
    }
}

[Trait("Category", "Guard")]
[CatalogOwner(typeof(StaticKeywordFamily))]
[PlaysFamily("static-keyword")]
public sealed class StaticKeywordProofTests(ITestOutputHelper output)
{
    public static IPlaysLine LineGame => CardLineGame.OfCard(name => StaticKeywordProof.Plays(name, Variant.Plain));

    private const string FamilyId = "line.static-keyword";
    private static readonly WholeLineFamily Family = FamilyRegistry.LineFamily("static-keyword");

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static TheoryData<string> Readings()
    {
        var data = new TheoryData<string>();
        foreach (var reading in new StaticKeywordProof().PoolReadings) data.Add(reading.Parameters);
        return data;
    }

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(FamilyId, Scenario.Baseline)]
    public Task Baseline_EveryPrintedReading(string parameters) =>
        Measure("Baseline", () => ProofRunner.For(new StaticKeywordProof()).Baseline(new LineReading("static-keyword", parameters)));

    public static TheoryData<string> Cards()
    {
        var data = new TheoryData<string>();
        foreach (var card in Family.PlayedCards()) data.Add(card);
        return data;
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task EveryClaimedCard_PlaysItsPrintedKeyword(string card) => StaticKeywordProof.Plays(card, Variant.Plain);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ControlChange)]
    public Task ControlChange_EveryClaimedCard() =>
        Sweep(Variant.ControlChange);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats)]
    public Task ThreeSeats_EveryClaimedCard() =>
        Sweep(Variant.ThreeSeats);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.Copy)]
    public Task Copy_EveryClaimedCard() => Sweep(Variant.Copy);

    private Task Sweep(Variant variant) =>
        Measure(variant.ToString(), () => new StaticKeywordProof().Sweep("", variant,
            (card, cell) => StaticKeywordProof.Plays(card, cell), output,
            (card, cell) => StaticKeywordProof.Plays(card, cell, omitLine: true)));

    private async Task Measure(string cell, Func<Task> run)
    {
        var allocated = GC.GetTotalAllocatedBytes(precise: true);
        await Benchmark.OnceAsync(TimeSpan.FromSeconds(30), run, elapsed =>
            output.WriteLine($"{cell}: {elapsed.TotalMilliseconds:F0} ms, {GC.GetTotalAllocatedBytes(precise: true) - allocated:N0} allocated bytes"));
    }

    [Theory]
    [InlineData(null, true, true)]
    [InlineData("Shroud", false, false)]
    [InlineData("Hexproof from blue", true, true)]
    [ExpectsRefusedAnswer(typeof(Majik.Core.Decisions.ChooseTargets))]
    public Task OtherMarkers_ProduceDifferentLegalChoices(string? marker, bool opponentOffered, bool controllerOffered) =>
        StaticKeywordProof.NegativeControl(marker, opponentOffered, controllerOffered);

    [Fact]
    public Task ADefinitionBuiltLandHasTheSameTargetRestriction() =>
        StaticKeywordProof.PlayLand(new LineReading("static-keyword", "hexproof"));

    [Theory]
    [InlineData("Creature", "Hexproof")]
    [InlineData("Creature — Beast", "Hexproof (This creature can't be the target of spells or abilities your opponents control.)")]
    [InlineData("Land", "Hexproof (This land can't be the target of spells or abilities your opponents control.)")]
    public void ReadsAndDefinesOnlyTheWholePrintedKeyword(string type, string text)
    {
        var card = new CardEntity { Name = "Bearer", TypeLine = type, OracleText = text };
        var reader = FamilyRegistry.LineFamilies.Where(f => f.WouldClaim(card, PrintedLines.Of(card)[1])).Should()
            .ContainSingle().Subject;
        reader.Should().BeSameAs(Family);
        var reading = Family.Read(card, text);
        reading.Should().Be(new LineReading("static-keyword", "hexproof"));
        Family.TryRender(reading!).Should().Be("Hexproof");
        Family.Uncite(Family.Cite(reading!), card).Should().Be(reading);
        Family.Define(reading!).Should().Be(Seq.Of<AbilityDef>(new AbilityDef.Keyword("Hexproof")));
    }

    [Theory]
    [InlineData("Creature", "hexproof")]
    [InlineData("Creature", "Hexproof, hexproof")]
    [InlineData("Creature", "Hexproof, flying")]
    [InlineData("Creature", "Flying, hexproof")]
    [InlineData("Creature", "Hexproof.")]
    [InlineData("Creature", "Hexproof from blue")]
    [InlineData("Creature", "As long as you control a Forest, this creature has hexproof.")]
    [InlineData("Creature", "\"Hexproof\"")]
    [InlineData("Enchantment", "You have hexproof.")]
    [InlineData("Instant", "Hexproof")]
    [InlineData("Sorcery", "Hexproof")]
    [InlineData("Creature // Creature", "Hexproof")]
    public void RefusesOtherTextAndCardTypes(string type, string text) =>
        Family.Read(new CardEntity { Name = "Bearer", TypeLine = type, OracleText = text }, text).Should().BeNull();

    [Fact]
    public void RefusesASectionOnlyKeyword()
    {
        var card = new CardEntity { Name = "Leveler", TypeLine = "Creature", OracleText = "Level up {1}\nLEVEL 2-3\n2/2\nHexproof" };
        var line = PrintedLines.Of(card).Single(line => line.Text == "Hexproof");
        line.Section.Kind.Should().NotBe(SectionKind.None);
        Family.Read(card, line.RecordText).Should().BeNull();
    }

    [Fact]
    public void TheNamedCardsPassTheTwoSeatDeckGate()
    {
        string[] unlocks =
        [
            "Benthic Giant", "Cold-Water Snapper", "Conifer Strider", "Humongulus", "Plated Slagwurm",
            "Primal Huntbeast", "Rubbleback Rhino", "Sacred Wolf", "Scaled Behemoth", "Wardscale Crocodile",
            "Ascended Lawmage", "Aven Fleetwing", "Copper Host Crusher", "Nightveil Predator", "Plated Crusher",
            "Soul of the Rapids", "Troll Ascetic", "Gladecover Scout", "Slippery Bogle", "Striped Riverwinder",
        ];
        CardPlayability.RefusedIn(unlocks, EmbeddedCardRepository.Shared).Should().BeEmpty();
    }

    [Theory]
    [InlineData("Taoist Hermit")]
    [InlineData("The Terror of Serpent's Pass")]
    public void AdditionalCompleteDefinitionsPassTheTwoSeatDeckGate(string card) =>
        CardPlayability.RefusedIn([card], EmbeddedCardRepository.Shared).Should().BeEmpty();
}
