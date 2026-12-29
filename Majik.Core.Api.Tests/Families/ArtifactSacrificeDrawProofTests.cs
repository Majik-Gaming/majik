using System.Globalization;
using FluentAssertions;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The proof of <see cref="ArtifactSacrificeDrawFamily"/> (#5996; line-shape proof design 4.5): an artifact with the reading's
/// ability is activated by paying exactly its mana, taps and is sacrificed as the activation is made, and its controller draws
/// exactly the printed number of cards from their own library as it resolves (CR 602.2b, 601.2h, 121.1, 109.5).
/// </summary>
public sealed class ArtifactSacrificeDrawProof : WholeLineProof<ArtifactSacrificeDrawFamily>
{
    internal const string Fixture = "Draw Fixture";
    private const string Original = "original";

    public override string PartitionOf(LineReading node) => ArtifactSacrificeDrawFamily.PartitionOf(node);

    // The artifact whose own words are the line: the render is read back from it.
    protected override CardEntity Host(LineReading node) => new()
    {
        Name = Fixture, TypeLine = "Artifact", Layout = "normal", ManaCost = "{0}", OracleText = Family.TryRender(node) ?? "",
    };

    public override void Arrange(LineReading node, Scene scene) => scene.Facts[Original] = node;

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var game = scene.Game;
        var you = scene.You;
        var definition = CardDefinition.Artifact(Fixture, "{0}");
        if (!omitLine)
            foreach (var ability in Family.Define(node)!.Value) definition.WithAbility(ability);
        var artifact = (Permanent)game.Place(you, DefinitionBuild.Build(definition.Build(), you));
        // The expectation is the original reading's, whatever was played in its place.
        var (mana, cards) = ArtifactSacrificeDrawGame.Parse(((LineReading)scene.Facts[Original]!).Parameters);
        var activation = await ArtifactSacrificeDrawGame.ActivateAsync(game, you, artifact, mana, cards);
        await ArtifactSacrificeDrawGame.ResolveAsync(activation);
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        var cards = ArtifactSacrificeDrawGame.Parse(node.Parameters).Cards;
        after[0].Hand.Should().Equal(ScenarioKit.Library.Take(cards));
        after[0].Graveyard.Should().Contain(Fixture, "it was sacrificed (CR 701.21a)");
        after[0].Battlefield.Should().NotContain(Fixture);
        ScenarioKit.Unchanged(before, after, Enumerable.Range(1, after.Seats.Count - 1).ToArray());
    }

    /// <summary>The cost one symbol dearer, one symbol cheaper and a number of cards more and fewer: each is a different ability
    /// that the reading's own mana and count do not pass.</summary>
    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        var (mana, cards) = ArtifactSacrificeDrawGame.Parse(node.Parameters);
        string With(string m, int n) => m + ";" + n.ToString(CultureInfo.InvariantCulture);
        yield return node with { Parameters = With(mana + "{1}", cards) };
        yield return node with { Parameters = With(mana[(mana.IndexOf('}') + 1)..] is { Length: > 0 } rest ? rest : "{0}", cards) };
        yield return node with { Parameters = With(mana, cards + 1) };
        yield return node with { Parameters = With(mana, cards == 1 ? 2 : cards - 1) };
        yield return node with { Parameters = With(mana, 0) };
    }
}

/// <summary>
/// The cells of <see cref="ArtifactSacrificeDrawFamily"/>, each a real game: the baseline plays every reading the pool prints;
/// control change, three seats, copy and the source coming back before the ability resolves are sweeps of every claimed card of
/// each partition; the replacement cells have a card of each partition, built by a different route (a definition, a card read
/// from its text, a named factory).
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[CatalogOwner(typeof(ArtifactSacrificeDrawFamily), "family:artifact-sacrifice-draw", "row:e6e3ce8180f3", "row:27c86baef332")]
[PlaysFamily("artifact-sacrifice-draw")]
public sealed class ArtifactSacrificeDrawProofTests(ITestOutputHelper output)
{
    public static IPlaysLine LineGame => CardLineGame.OfCard(name => Plays(name, Variant.Plain));

    internal const string One = ArtifactSacrificeDrawFamily.One;
    internal const string Plain = ArtifactSacrificeDrawFamily.SeveralPlain;
    internal const string Hybrid = ArtifactSacrificeDrawFamily.SeveralHybrid;
    internal const string SacrificeOnly = ArtifactSacrificeDrawFamily.SacrificeOnly;
    private const string F = "line.artifact-sacrifice-draw";

    /// <summary>Cards whose line does not hold yet in these games, sorted by name, each value starting with its open item.</summary>
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal);

    internal static readonly WholeLineFamily Family = FamilyRegistry.LineFamily("artifact-sacrifice-draw");

    private static ArtifactSacrificeDrawProof Proof() => new();

    // The card each partition is replayed on in the cells that need one.
    private const string OneCard = "Abzan Banner"; // {W}{B}{G}, draw a card: a card read from its text
    private const string PlainCard = "Courier's Capsule"; // {1}{U}, draw two: a generated definition
    private const string HybridCard = "Azorius Locket"; // four {W/U}, draw two: a card read from its text
    private const string FactoryCard = "Mind Stone"; // {1}, draw a card: a named factory
    private const string SacrificeOnlyCard = "Commander's Sphere";

    // ── The readings ────────────────────────────────────────────────────

    [Fact]
    public void EveryPoolReading_RendersBackAsTheLineItWasReadFrom_AndDefinesTheOneFrame()
    {
        var lines = FamilyCards.PoolLines()
            .SelectMany(c => c.Lines.Select(l => (c.Card, l.RecordText, Reading: Family.Read(c.Card, l.RecordText))))
            .Where(x => x.Reading is not null).ToList();

        lines.Should().HaveCount(37, "the shared family also reads the sacrifice-only line");
        foreach (var seats in new[] { 2, 3, 4 })
        {
            var refused = CardPlayability.RefusedIn(lines.Select(l => l.Card.Name), EmbeddedCardRepository.Shared, seats);
            refused.Select(r => r.Name).Should().Equal("Vexing Bauble");
            foreach (var card in refused) output.WriteLine($"{seats} seats, {card.Name} — {card.Reason}");
            lines.Count(l => !l.Reading!.Parameters.EndsWith(";1", StringComparison.Ordinal)
                && !refused.Any(r => r.Name == l.Card.Name)).Should().Be(14);
        }
        lines.Select(x => x.Reading!.Parameters.Substring(x.Reading.Parameters.LastIndexOf(';') + 1)).GroupBy(p => p)
            .ToDictionary(g => g.Key, g => g.Count()).Should().BeEquivalentTo(new Dictionary<string, int> { ["1"] = 23, ["2"] = 12, ["3"] = 2 });
        foreach (var (card, text, reading) in lines)
        {
            Family.TryRender(reading!).Should().Be(text, card.Name);
            Family.Read(card, Family.TryRender(reading!)!).Should().Be(reading, card.Name);
            Family.Uncite(Family.Cite(reading!), card).Should().Be(reading, card.Name);
            var ability = Family.Define(reading!)!.Value.Should().ContainSingle(card.Name).Which.Should().BeOfType<ActivatedAbilityDef>().Subject;
            var (mana, cards) = ArtifactSacrificeDrawGame.Parse(reading!.Parameters);
            ability.Should().Be(ArtifactSacrificeDrawFamily.Frame(mana, cards));
            ability.Targets.Count.Should().Be(0);
            ability.Timing.Should().Be(TimingDef.AnyTime);
            if (mana.Length == 0)
                ability.Costs.Should().Equal(CostDef.SacrificeSelf.ThisArtifact);
            else
                ability.Costs.Should().Equal(new CostDef.Mana(mana), new CostDef.TapSelf(), CostDef.SacrificeSelf.ThisArtifact);
        }
    }

    [Fact]
    public void ThePartitions_DistinguishThePrintedCostsAndDrawCount()
    {
        var readings = Proof().PoolReadings.ToList();
        readings.Where(r => Proof().PartitionOf(r) == Hybrid).Select(r => r.Parameters).Should().BeEquivalentTo(
            ["{B/G}{B/G}{B/G}{B/G};2", "{B/R}{B/R}{B/R}{B/R};2", "{G/U}{G/U}{G/U}{G/U};2", "{G/W}{G/W}{G/W}{G/W};2", "{R/G}{R/G}{R/G}{R/G};2",
                "{R/W}{R/W}{R/W}{R/W};2", "{U/B}{U/B}{U/B}{U/B};2", "{U/R}{U/R}{U/R}{U/R};2", "{W/B}{W/B}{W/B}{W/B};2", "{W/U}{W/U}{W/U}{W/U};2"]);
        readings.Where(r => Proof().PartitionOf(r) == Plain).Select(r => r.Parameters).Should().BeEquivalentTo(
            ["{1}{U};2", "{2};2", "{3};3", "{W}{U}{B}{R}{G};3"]);
        readings.Where(r => Proof().PartitionOf(r) == One).Should().HaveCount(19).And.OnlyContain(r => r.Parameters.EndsWith(";1", StringComparison.Ordinal));
        readings.Where(r => Proof().PartitionOf(r) == SacrificeOnly).Select(r => r.Parameters).Should().Equal(";1");
    }

    [Fact]
    public void EveryCardWithTheLine_IsBuiltByItsText_ItsDefinitionOrItsFactory()
    {
        var family = FamilyRegistry.LineFamily("artifact-sacrifice-draw");
        var cards = family.PlayedCards();
        cards.Should().Contain([OneCard, PlainCard, HybridCard, FactoryCard, SacrificeOnlyCard], "each partition has its card, by each route");
        foreach (var partition in new[] { One, Plain, Hybrid, SacrificeOnly })
            Proof().CardsIn(partition).Should().NotBeEmpty(partition);
        output.WriteLine($"{cards.Count} cards: {string.Join(", ", cards)}");
        foreach (var card in cards)
            CardRecords.All[card].Lines.Where(l => l.ProvedBy.Any(p => p.StartsWith("family:artifact-sacrifice-draw(", StringComparison.Ordinal)))
                .Should().ContainSingle($"{card}'s record cites the family for its one line");
    }

    // ── Baseline and mutations ──────────────────────────────────────────

    public static TheoryData<string> Readings()
    {
        var data = new TheoryData<string>();
        foreach (var reading in Proof().PoolReadings) data.Add(reading.Parameters);
        return data;
    }

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(F, Scenario.Baseline, Partition = One)]
    [ProvesFamily(F, Scenario.Baseline, Partition = Plain)]
    [ProvesFamily(F, Scenario.Baseline, Partition = Hybrid)]
    [ProvesFamily(F, Scenario.Baseline, Partition = SacrificeOnly)]
    public Task Baseline_EveryReadingPaysItsCostsAndDrawsItsPrintedCards(string parameters) =>
        ProofRunner.For(Proof()).Baseline(new LineReading("artifact-sacrifice-draw", parameters, ArtifactSacrificeDrawFamily.ThisArtifact));

    // ── The per-card game, seated as a scenario says ────────────────────

    /// <summary>The card is yours (owned, taken from its owner, or a token copy of theirs). You pay exactly its mana and activate
    /// it; the three costs are paid at once; the draw is made as the ability resolves, by you.</summary>
    internal static async Task Plays(string name, Variant variant)
    {
        var line = Family.LinesOf(name).Should().ContainSingle($"{name} prints the line once").Which;
        var (mana, cards) = ArtifactSacrificeDrawGame.Parse(line.Parameters);
        using var game = Table.New(variant, ScenarioKit.Library);
        var table = Table.Of(game);
        var artifact = table.Put(name);
        artifact.Controller.Should().BeSameAs(table.You);
        var activation = await ArtifactSacrificeDrawGame.ActivateAsync(game, table.You, artifact, mana, cards);
        await ArtifactSacrificeDrawGame.ResolveAsync(activation);
    }

    /// <summary>CR 400.7, 113.7a: the card is sacrificed, then comes back as a new object before the ability resolves. The
    /// ability resolves anyway, for the seat that paid, and nothing sacrifices the new object.</summary>
    internal static async Task ComesBackBeforeResolution(string name, Variant variant)
    {
        var line = Family.LinesOf(name).Should().ContainSingle().Which;
        var (mana, cards) = ArtifactSacrificeDrawGame.Parse(line.Parameters);
        using var game = Table.New(variant, ScenarioKit.Library);
        var table = Table.Of(game);
        var artifact = table.Put(name);
        var owner = artifact.Owner!;
        var activation = await ArtifactSacrificeDrawGame.ActivateAsync(game, table.You, artifact, mana, cards);
        var first = artifact.Ref;

        if (artifact.Zone == ZoneType.Graveyard)
        {
            // What the new object does as it enters (Spare Supplies draws, Pendulum of Patterns gains life) is another ability.
            var entry = new object();
            game.Services.Triggers.AddSourceSuppression(entry, source => ReferenceEquals(source, artifact));
            using (game.Game.EnterScope()) game.Services.Zones.MoveCard(artifact, ZoneType.Graveyard, ZoneType.Battlefield, owner);
            game.Services.Triggers.RemoveSourceSuppression(entry);
            artifact.Ref.Should().NotBe(first, "it came back as a new object (CR 400.7)");
        }
        await ArtifactSacrificeDrawGame.ResolveAsync(activation);
        artifact.Zone.Should().Be(ZoneType.Battlefield, "the returned object must survive resolution");
        artifact.Controller.Should().BeSameAs(owner, "the new object is its owner's");
    }

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [InlineData(One)]
    [InlineData(Plain)]
    [InlineData(Hybrid)]
    [InlineData(SacrificeOnly)]
    [ProvesFamily(F, Scenario.ControlChange, Partition = One)]
    [ProvesFamily(F, Scenario.ControlChange, Partition = Plain)]
    [ProvesFamily(F, Scenario.ControlChange, Partition = Hybrid)]
    [ProvesFamily(F, Scenario.ControlChange, Partition = SacrificeOnly)]
    public Task ControlChange_EveryCard_PaidByThePlayerWhoDoesNotOwnIt(string partition) =>
        Proof().Sweep(partition, Variant.ControlChange, Plays, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [InlineData(One)]
    [InlineData(Plain)]
    [InlineData(Hybrid)]
    [InlineData(SacrificeOnly)]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = One)]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = Plain)]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = Hybrid)]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = SacrificeOnly)]
    public Task ThreeSeats_EveryCard_PaidByTheThirdSeat(string partition) =>
        Proof().Sweep(partition, Variant.ThreeSeats, Plays, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [InlineData(One)]
    [InlineData(Plain)]
    [InlineData(Hybrid)]
    [InlineData(SacrificeOnly)]
    [ProvesFamily(F, Scenario.Copy, Partition = One)]
    [ProvesFamily(F, Scenario.Copy, Partition = Plain)]
    [ProvesFamily(F, Scenario.Copy, Partition = Hybrid)]
    [ProvesFamily(F, Scenario.Copy, Partition = SacrificeOnly)]
    public Task Copy_EveryCard_ActivatedAsATokenCopy(string partition) =>
        Proof().Sweep(partition, Variant.Copy, Plays, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [InlineData(One)]
    [InlineData(Plain)]
    [InlineData(Hybrid)]
    [InlineData(SacrificeOnly)]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = One)]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = Plain)]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = Hybrid)]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = SacrificeOnly)]
    public Task LastKnownInformation_EveryCard_TheSourceComesBackBeforeTheAbilityResolves(string partition) =>
        Proof().Sweep(partition, Variant.ControlChange, ComesBackBeforeResolution, output);

    // CR 614.6, 701.21a: Rest in Peace exiles the artifact instead of putting it into the graveyard, but it was sacrificed: the
    // cost is paid and the ability goes on the stack and draws.
    [Theory]
    [InlineData(OneCard, One)]
    [InlineData(PlainCard, Plain)]
    [InlineData(HybridCard, Hybrid)]
    [InlineData(SacrificeOnlyCard, SacrificeOnly)]
    [ProvesFamily(F, Scenario.Replacement, Partition = One)]
    [ProvesFamily(F, Scenario.Replacement, Partition = Plain)]
    [ProvesFamily(F, Scenario.Replacement, Partition = Hybrid)]
    [ProvesFamily(F, Scenario.Replacement, Partition = SacrificeOnly)]
    public async Task Replacement_RestInPeaceExilesTheSacrificedArtifact_AndTheCostIsStillPaid(string name, string partition)
    {
        _ = partition;
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var table = Table.Of(game);
        await ScenarioKit.PutReplacement(game, game.Bob, ScenarioKit.GraveyardReplacement);
        var artifact = table.Put(name);
        var (mana, cards) = ArtifactSacrificeDrawGame.Parse(Family.LinesOf(name).Single().Parameters);

        var activation = await ArtifactSacrificeDrawGame.ActivateAsync(game, table.You, artifact, mana, cards);
        artifact.Zone.Should().Be(ZoneType.Exile, "it was sacrificed, and the replacement put it into exile instead (CR 614.6)");
        await ArtifactSacrificeDrawGame.ResolveAsync(activation);
    }

    // CR 121.2, 614.6, 702.52a: a draw replaced by a dredge. Declining draws normally; accepting returns the dredger, mills five,
    // and the next draw of two is a normal one. The draw of the first card is one event, the second a separate one.
    [Theory]
    [InlineData(PlainCard, 2, false, Plain)]
    [InlineData(PlainCard, 2, true, Plain)]
    [InlineData(HybridCard, 2, false, Hybrid)]
    [InlineData(HybridCard, 2, true, Hybrid)]
    [InlineData(OneCard, 1, false, One)]
    [InlineData(OneCard, 1, true, One)]
    [InlineData(SacrificeOnlyCard, 1, false, SacrificeOnly)]
    [InlineData(SacrificeOnlyCard, 1, true, SacrificeOnly)]
    [ProvesFamily(F, Scenario.Replacement, Partition = One)]
    [ProvesFamily(F, Scenario.Replacement, Partition = Plain)]
    [ProvesFamily(F, Scenario.Replacement, Partition = Hybrid)]
    [ProvesFamily(F, Scenario.Replacement, Partition = SacrificeOnly)]
    public async Task Replacement_ADredgeReplacesTheFirstDraw_AndTheNextOneIsNormal(string name, int cards, bool accept, string partition)
    {
        _ = partition;
        using var game = new TestGame(new TestSeat(Deck: DredgeLibrary), new TestSeat(Deck: DredgeLibrary));
        var imp = game.Place(game.Alice, "Stinkweed Imp", ZoneType.Graveyard);
        var top = game.Alice.Zones.Library.GetCards().ToArray();
        for (var offer = 0; offer < cards; offer++) game.Script(game.Alice).QueueYesNo(accept);
        var artifact = (Permanent)game.Place(game.Alice, name);
        var (mana, _) = ArtifactSacrificeDrawGame.Parse(Family.LinesOf(name).Single().Parameters);
        var drawn = game.Record<CardDrawnEvent>();
        if (mana.Length > 0) game.AddMana(game.Alice, ArtifactSacrificeDrawGame.Paying(mana));

        (await game.ActivateAsync(game.Alice, ArtifactSacrificeDrawGame.AbilityOf(artifact, mana))).Should().BeTrue();
        drawn.Should().BeEmpty();
        await game.ResolveAsync();

        if (!accept)
        {
            game.Alice.Zones.Hand.GetCards().Should().Equal(top.Take(cards), "declined: every draw is normal");
            drawn.Select(e => e.Card).Should().Equal(top.Take(cards));
        }
        else
        {
            game.Alice.Zones.Graveyard.GetCards().Should().Contain(top.Take(5));
            game.Alice.Zones.Hand.GetCards().Should().Equal([imp, .. top.Skip(5).Take(cards - 1)]);
            drawn.Select(e => e.Card).Should().Equal(top.Skip(5).Take(cards - 1), "only the draws that were not replaced are draws");
        }
        game.Bob.Zones.Hand.GetCards().Should().BeEmpty();
    }

    private static readonly string[] DredgeLibrary =
        ["Forest", "Island", "Swamp", "Mountain", "Plains", "Wastes", "Memnite", "Grizzly Bears", "Hill Giant"];
}
