using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The cells of <see cref="DrawCardsFamily"/> (#5969), each a real game. The baseline plays every reading the pool prints in an
/// instant built from the family's own spell; control change, three seats, copy and the spell that leaves the stack before it
/// resolves are sweeps of the per-card game of every claimed card of each partition (<see cref="DrawSpellGame"/>); the
/// replacement cells have a card of each partition (a dredge that replaces a draw, a graveyard replacement that moves the
/// spell). The paragraph is one instruction of the spell among others (CR 608.2c): what the other paragraphs of a card do is
/// their own family's proof, and a card with one the games do not drive is not claimed.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class DrawCardsProofTests(ITestOutputHelper output)
{
    internal const string One = DrawCardsFamily.One;
    internal const string More = DrawCardsFamily.More;
    private const string F = "line.draw-cards";

    internal static readonly WholeLineFamily Family = FamilyRegistry.LineFamily("draw-cards");

    private static DrawCardsProof Proof() => new();

    // The card each partition is replayed on in the cells that need one.
    private const string OneCard = "Reach Through Mists"; // draw a card
    private const string MoreCard = "Divination"; // draw two cards

    /// <summary>The four pool spellings and the synthetic five-card boundary.</summary>
    private static readonly string[] Printed = ["Draw a card.", "Draw two cards.", "Draw three cards.", "Draw four cards.", "Draw five cards."];

    // ── The readings ────────────────────────────────────────────────────

    [Fact]
    public void EveryPoolReading_RendersBackAsTheLineItWasReadFrom_AndDefinesTheTargetlessSpell()
    {
        var pool = FamilyCards.PoolLines();
        var expected = pool.Where(c => LineText.HasOneFace(c.Card) && (LineText.IsA(c.Card, "Instant") || LineText.IsA(c.Card, "Sorcery")))
            .SelectMany(c => c.Lines.Where(l => Printed.Contains(l.RecordText)).Select(l => (c.Card.Name, l.Number, Array.IndexOf(Printed, l.RecordText) + 1)));
        var lines = pool.SelectMany(c => c.Lines.Select(l => (c.Card, l.Number, l.RecordText, Reading: Family.Read(c.Card, l.RecordText))))
            .Where(x => x.Reading is not null).ToList();

        output.WriteLine($"{lines.Count} printed paragraphs on {lines.Select(l => l.Card.Name).Distinct().Count()} cards");
        lines.Select(l => (l.Card.Name, l.Number, DrawCardsProof.CountOf(l.Reading!))).Should().BeEquivalentTo(expected);
        foreach (var (card, _, text, reading) in lines)
        {
            Family.TryRender(reading!).Should().Be(text, card.Name);
            Family.Read(card, Family.TryRender(reading!)!).Should().Be(reading, card.Name);
            Family.Uncite(Family.Cite(reading!), card).Should().Be(reading, card.Name);
            var spell = ((DrawCardsFamily)Family).DefineSpell(reading!);
            spell.Should().Be(new SpellDef(Seq<TargetSpec>.Empty, new EffectDef.Draw(new QuantityDef.Fixed(DrawCardsProof.CountOf(reading!)))), card.Name);
            ((DrawCardsFamily)Family).Define(reading!).Should().BeNull("the line is the spell, never an ability of the card");
        }
    }

    // The paragraph is read on one-face cards only: a face of a split, adventure or prepared card is the card's other face's
    // neighbour, and its line is "Face: text" (CR 712, 716).
    [Fact]
    public void ACardWithSeveralFaces_IsNeverRead_ForTheFaceThatPrintsTheLine()
    {
        var repo = EmbeddedCardRepository.Shared;
        var several = FamilyCards.PoolLines().Where(c => c.Card.TypeLine.Contains("//", StringComparison.Ordinal)
            && c.Card.Faces.Any(f => (f.OracleText ?? "").Split('\n').Select(LineText.Bare).Any(Printed.Contains))).Select(c => c.Card).ToList();

        output.WriteLine(string.Join(", ", several.Select(c => c.Name).Order(StringComparer.Ordinal)));
        several.Select(c => c.Name).Should().BeEquivalentTo(
            ["Bound // Determined", "Consecrate // Consume", "Depose // Deploy", "Fire // Ice", "Spring // Mind",
                "Elite Interceptor // Rejoinder", "Landscape Painter // Vibrant Idea", "My Precious // Allure of Power"]);
        foreach (var card in several)
        foreach (var line in PrintedLines.Of(card).Where(l => l.Number > 0))
            Family.Read(card, line.RecordText).Should().BeNull($"{card.Name} line {line.Number} is a line of one face of several");
        repo.GetByName("Fire // Ice").Should().NotBeNull();
    }

    [Fact]
    public void ThePartitions_AreOneCard_AndMoreThanOne()
    {
        var readings = Proof().PoolReadings.ToList();
        readings.Where(r => Proof().PartitionOf(r) == One).Select(r => r.Parameters).Should().Equal("1");
        readings.Where(r => Proof().PartitionOf(r) == More).Select(r => r.Parameters).Should().Equal("2", "3", "4");
        Family.Info.Partitions.Should().Equal(One, More);
    }

    // A paragraph beside a paragraph the games drive is claimed; beside one nobody has proved, or one the games do not
    // drive, it is read and left alone: the card is refused by that line (CardImplementation) until the line is proved.
    [Fact]
    public void EveryCardWhoseOtherParagraphsAreDriven_IsPlayed_AndItsPartitionHasACard()
    {
        var played = Family.PlayedCards();
        output.WriteLine($"{played.Count} cards: {string.Join(", ", played)}");
        var composed = SpellParagraphsInAGameTests.Composed.Where(c => Family.Reads(EmbeddedCardRepository.Shared.GetByName(c)!, "Draw a card.")).ToList();
        var paid = FamilyCards.PoolLines()
            .Where(row => NamedCardFactory.DeclaredDefinitionOf(row.Card.Name)?.Faces[0].Abilities.OfType<CastWayDef>().Any() == true
                && row.Lines.Any(line => Family.Read(row.Card, line) is not null))
            .Select(row => row.Card.Name);
        var convoke = new ConvokeKeywordFamily();
        var convoked = FamilyCards.PoolLines()
            .Where(row => row.Lines.Count == 2 && NamedCardFactory.DeclaredDefinitionOf(row.Card.Name) is not null
                && row.Lines.Any(line => convoke.Read(row.Card, line) is not null)
                && row.Lines.Any(line => Family.Read(row.Card, line) is not null))
            .Select(row => row.Card.Name);
        var optionalPrices = FamilyCards.PoolLines().Where(row => row.Lines.Count == 2
            && row.Lines.Any(line => OptionalCastPriceInAGameTests.PlaysPrice(row.Card, line))
            && row.Lines.Any(line => Family.Read(row.Card, line) is not null)).Select(row => row.Card.Name);
        var otherPrices = FamilyCards.PoolLines().Where(row => row.Lines.Count == 2
            && row.Lines.Any(line => AlternativeCastPriceInAGameTests.PlaysPrice(row.Card, line)
                || FamilyRegistry.LineFamily(EscapeKeywordFamily.FamilyName).Reads(row.Card, line.RecordText)
                    && NamedCardFactory.DeclaredDefinitionOf(row.Card.Name)?.Faces[0].Abilities.OfType<EscapeDef>().Any() == true)
            && row.Lines.Any(line => Family.Read(row.Card, line) is not null)).Select(row => row.Card.Name);
        played.Should().BeEquivalentTo(Unlocked.Concat(Standalone).Concat(IndependentlyProved)
            .Concat(composed).Union(paid).Union(convoked).Union(optionalPrices).Union(otherPrices));
        foreach (var partition in new[] { One, More })
            Proof().CardsIn(partition).Should().NotBeEmpty(partition);
        CardPlayability.RefusedIn(played, EmbeddedCardRepository.Shared).Should().BeEmpty();
        foreach (var card in played)
        {
            var record = CardRecords.All[card];
            record.Lines.Should().OnlyContain(l => l.IsProved, $"{card} is playable only with every printed line proved");
            record.Lines.Count(l => l.ProvedBy.Any(p => p.StartsWith("family:draw-cards(", StringComparison.Ordinal)))
                .Should().Be(1, $"{card}'s record cites the family for its one draw line");
        }
    }

    [Theory]
    [InlineData("Shimmering Mirage")]
    public void AReadableDrawDoesNotProveAnUnsupportedSibling(string name)
    {
        var repo = EmbeddedCardRepository.Shared;
        var card = repo.GetByName(name)!;
        var draw = PrintedLines.Of(card).Single(l => Family.Read(card, l.RecordText) is not null);

        Family.WouldClaim(card, draw).Should().BeFalse();
        CardPlayability.RefusedIn([name], repo).Should().ContainSingle();
    }

    /// <summary>The cards that the family's claims make playable: each prints the draw beside a paragraph of one other proved
    /// kind. Their other lines are claimed by their own families.</summary>
    internal static readonly string[] Unlocked =
    [
        "Afflict", "Aggressive Urge", "Befuddle", "Bewilder", "Defiant Strike", "Fleeting Distraction", "Rebellious Strike",
        "Shocking Grasp", "Sugar Rush", "Boon of the Wish-Giver", "Hieroglyphic Illumination", "Lórien Revealed", "Mental Journey", "Obsessive Search", "Eviscerator's Insight",
        "Costly Plunder", "Thoughtcast", "Reverse Engineer", "Contentious Plan", "Steady Progress", "Moment of Defiance", "Wildsize", "Explore",
        "Arcane Epiphany", "Draconic Lore", "Rowdy Research", "Scour the Laboratory", "Winged Words", "Unending Whisper", "Travel the Overworld",
    ];

    /// <summary>The cards whose only paragraph is the draw.</summary>
    internal static readonly string[] Standalone =
    [
        "Brilliant Plan", "Concentrate", "Counsel of the Soratami", "Divination", "Harmonize", "Jace's Ingenuity", "Quick Study",
        "Reach Through Mists", "Tidings", "Touch of Brilliance", "Weave Fate",
    ];

    /// <summary>Cards whose draw is also proved in a named game: they keep that game and the family claims the draw too.</summary>
    internal static readonly string[] IndependentlyProved =
    [
        "Cathartic Reunion", "Consider", "Curate", "False Dawn", "Into the Story", "Of One Mind", "Opt", "Pearl of Wisdom", "Thought Scour",
        "Thrill of Possibility", "Tormenting Voice", "Treasure Cruise",
    ];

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
    [ProvesFamily(F, Scenario.Baseline, Partition = More)]
    public Task Baseline_EveryReadingCastsAnInstantThatDrawsItsPrintedCardsWhenItResolves(string parameters) =>
        ProofRunner.For(Proof()).Baseline(new LineReading("draw-cards", parameters));

    // ── The per-card game, seated as a scenario says ────────────────────

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [InlineData(One)]
    [InlineData(More)]
    [ProvesFamily(F, Scenario.ControlChange, Partition = One)]
    [ProvesFamily(F, Scenario.ControlChange, Partition = More)]
    public Task ControlChange_EveryCard_ItsOwnersCardCastByAnotherPlayerDrawsForTheCaster(string partition) =>
        Proof().Sweep(partition, Variant.ControlChange, DrawSpellGame.Plays, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [InlineData(One)]
    [InlineData(More)]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = One)]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = More)]
    public Task ThreeSeats_EveryCard_CastByTheThirdSeat(string partition) =>
        Proof().Sweep(partition, Variant.ThreeSeats, DrawSpellGame.Plays, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [InlineData(One)]
    [InlineData(More)]
    [ProvesFamily(F, Scenario.Copy, Partition = One)]
    [ProvesFamily(F, Scenario.Copy, Partition = More)]
    public Task Copy_EveryCard_TheCopyDrawsForItsControllerFirst(string partition) =>
        Proof().Sweep(partition, Variant.Copy, DrawSpellGame.Plays, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [InlineData(One)]
    [InlineData(More)]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = One)]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = More)]
    public Task LastKnownInformation_EveryCard_ACounteredSpellDrawsNothing_AndTheNewObjectDrawsOnce(string partition) =>
        Proof().Sweep(partition, Variant.Plain, DrawSpellGame.CounteredThenCastAgain, output);

    // CR 614.6, 608.2n: Rest in Peace exiles the spell instead of putting it into the graveyard as it finishes, but the
    // spell resolved: its instruction was done, and its controller drew.
    [Theory]
    [InlineData(OneCard, One)]
    [InlineData(MoreCard, More)]
    [ProvesFamily(F, Scenario.Replacement, Partition = One)]
    [ProvesFamily(F, Scenario.Replacement, Partition = More)]
    public async Task Replacement_RestInPeaceExilesTheResolvedSpell_AndItsControllerStillDrew(string name, string partition)
    {
        _ = partition;
        var cards = int.Parse(Family.LinesOf(name).Single().Parameters, System.Globalization.CultureInfo.InvariantCulture);
        using var game = Table.New(Variant.Plain, ScenarioKit.Library);
        var table = Table.Of(game);
        await ScenarioKit.PutReplacement(game, game.Bob, ScenarioKit.GraveyardReplacement);
        var top = table.You.Zones.Library.GetCards().Take(cards).ToList();
        var drawn = game.Record<CardDrawnEvent>();

        var spell = await ScenarioKit.Cast(game, table.You, name, SpellLines.Mana(EmbeddedCardRepository.Shared.GetByName(name)!.ManaCost));
        await game.ResolveAsync();

        spell.Zone.Should().Be(ZoneType.Exile, "the replacement put it into exile instead of the graveyard (CR 614.6)");
        drawn.Select(d => d.Card).Should().Equal(top);
        table.You.Zones.Hand.GetCards().Should().Equal(top);
    }

    // CR 121.2, 614.6, 702.52a: a draw replaced by a dredge. Declining draws normally; accepting returns the dredger, mills five,
    // and the draws that follow are normal ones. The replaced draw is no draw: it publishes none.
    [Theory]
    [InlineData(OneCard, 1, false, One)]
    [InlineData(OneCard, 1, true, One)]
    [InlineData(MoreCard, 2, false, More)]
    [InlineData(MoreCard, 2, true, More)]
    [ProvesFamily(F, Scenario.Replacement, Partition = One)]
    [ProvesFamily(F, Scenario.Replacement, Partition = More)]
    public async Task Replacement_ADredgeReplacesTheFirstDraw_AndTheNextOneIsNormal(string name, int cards, bool accept, string partition)
    {
        _ = partition;
        string[] library = ["Forest", "Island", "Swamp", "Mountain", "Plains", "Wastes", "Memnite", "Grizzly Bears", "Hill Giant"];
        using var game = new TestGame(new TestSeat(Deck: library), new TestSeat(Deck: library));
        var imp = game.Place(game.Alice, "Stinkweed Imp", ZoneType.Graveyard);
        var top = game.Alice.Zones.Library.GetCards().ToArray();
        for (var offer = 0; offer < cards; offer++) game.Script(game.Alice).QueueYesNo(accept);
        var drawn = game.Record<CardDrawnEvent>();

        var spell = await ScenarioKit.Cast(game, game.Alice, name, SpellLines.Mana(EmbeddedCardRepository.Shared.GetByName(name)!.ManaCost));
        drawn.Should().BeEmpty();
        await game.ResolveAsync();

        if (!accept)
        {
            game.Alice.Zones.Hand.GetCards().Should().Equal(top.Take(cards), "declined: every draw is normal");
            drawn.Select(e => e.Card).Should().Equal(top.Take(cards));
            imp.Zone.Should().Be(ZoneType.Graveyard);
        }
        else
        {
            game.Alice.Zones.Graveyard.GetCards().Should().Contain(top.Take(5));
            game.Alice.Zones.Hand.GetCards().Should().Equal([imp, .. top.Skip(5).Take(cards - 1)]);
            drawn.Select(e => e.Card).Should().Equal(top.Skip(5).Take(cards - 1), "only the draws that were not replaced are draws");
        }
        spell.Zone.Should().Be(ZoneType.Graveyard);
        game.Bob.Zones.Hand.GetCards().Should().BeEmpty();
    }
}
