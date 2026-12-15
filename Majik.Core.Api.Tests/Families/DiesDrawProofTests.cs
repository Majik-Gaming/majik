using System.Globalization;
using FluentAssertions;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The proof of <see cref="DiesDrawFamily"/> (#5972; line-shape proof design 4.5): a creature with the reading's ability dies and
/// its controller draws exactly the printed number of cards, from the top of their own library, and nobody else does
/// (CR 603.6c, 700.4, 121.1).
/// </summary>
public sealed class DiesDrawProof : WholeLineProof<DiesDrawFamily>
{
    internal const string Fixture = "Fixture Dier";
    private const string Konda = "The Fall of Lord Konda // Fragment of Konda";

    private static readonly CardEntity Creature = new() { Name = Fixture, TypeLine = "Creature — Fixture" };

    internal static int Cards(LineReading node) => int.Parse(node.Parameters, CultureInfo.InvariantCulture);

    public override string PartitionOf(LineReading node) => Cards(node) == 1 ? DiesDrawProofTests.One : DiesDrawProofTests.More;

    protected override CardEntity Host(LineReading node) =>
        node.Rest is null ? Creature : EmbeddedCardRepository.Shared.GetByName(Konda)!;

    public override void Arrange(LineReading node, Scene scene) { }

    private const string Played = "played";

    internal static Card Build(Player owner, TriggeredAbilityDef? ability)
    {
        var definition = CardDefinition.Creature(Fixture, "", 2, 2);
        if (ability is not null) definition.WithAbility(ability);
        return (Card)DefinitionBuild.Build(definition.Build(), owner);
    }

    internal static TriggeredAbilityDef WithTrigger(TriggerDef when, int cards) => new(when, new EffectDef.Draw(new QuantityDef.Fixed(cards)));

    /// <summary>The creature is on the battlefield with its ability and is put into its owner's graveyard; the ability resolves.</summary>
    internal static async Task Dies(TestGame game, Player you, TriggeredAbilityDef? ability)
    {
        var card = (Permanent)game.Place(you, Build(you, ability));
        Kill(game, card);
        await game.ResolveAsync();
    }

    /// <summary>The cards go from the battlefield to a graveyard together (CR 603.10a).</summary>
    internal static void Kill(TestGame game, params Permanent[] cards)
    {
        using var scope = game.Game.EnterScope();
        game.Services.Zones.MoveCardsTo([.. cards.Select(card => new ZoneMove(card, ZoneType.Graveyard))]);
    }

    protected override Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        scene.Facts[Played] = node;
        return Dies(scene.Game, scene.You, omitLine ? null : (TriggeredAbilityDef)Family.Define(node)!.Value.Single());
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        ((LineReading)scene.Facts[Played]!).Rest.Should().Be(node.Rest, "the reading retains the face it is printed on");
        Expect(Cards(node), before, after);
    }

    /// <summary>The first seat drew <paramref name="cards"/> from the top of its library, and no other seat changed.</summary>
    internal static void Expect(int cards, Snapshot before, Snapshot after)
    {
        after[0].Hand.Should().Equal(ScenarioKit.Library.Take(cards), "the controller draws the top of their library (CR 121.1)");
        after[0].Library.Should().Be(before[0].Library - cards);
        after[0].Graveyard.Should().Contain(Fixture, "it died (CR 700.4)");
        ScenarioKit.Unchanged(before, after, Enumerable.Range(1, after.Seats.Count - 1).ToArray());
    }

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        // 1 <-> 2, 3 -> 2: the number of cards is the line's only parameter.
        yield return node with { Parameters = Cards(node) == 1 ? "2" : Cards(node) == 2 ? "1" : "2" };
        yield return node with { Parameters = (Cards(node) + 1).ToString(CultureInfo.InvariantCulture) };
        yield return node with { Parameters = "0" };
    }
}

/// <summary>
/// The cells of <see cref="DiesDrawFamily"/>, each a real game: the baseline plays every reading; control change, three seats,
/// copy and the source leaving before the ability resolves are sweeps of every card of each partition; the replacement cells
/// have a card of each.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[CatalogOwner(typeof(DiesDrawFamily), "family:dies-draw", "row:d5717efc04a3", "row:306fd04763f2")]
[PlaysFamily("dies-draw")]
public sealed class DiesDrawProofTests(ITestOutputHelper output)
{
    internal const string One = "1";
    internal const string More = "more than 1";
    private const string F = "line.dies-draw";

    /// <summary>Cards whose line does not hold yet in these games, sorted by name, each value starting with its open item.</summary>
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal);

    internal static readonly WholeLineFamily Family = FamilyRegistry.LineFamily("dies-draw");

    private static DiesDrawProof Proof() => new();

    private static CardEntity Card(string name) => EmbeddedCardRepository.Shared.GetByName(name)!;

    // ── The reader ──────────────────────────────────────────────────────

    [Fact]
    public void EveryPoolReading_RendersBackAsTheLineItWasReadFrom_AndDefinesOneTrigger()
    {
        var lines = FamilyCards.PoolLines()
            .SelectMany(c => c.Lines.Select(l => (c.Card, l.RecordText, Reading: Family.Read(c.Card, l.RecordText))))
            .Where(x => x.Reading is not null).ToList();

        lines.Should().HaveCount(26, "24 of 'draw a card' and the two and three card wordings");
        lines.Select(x => x.Reading!.Parameters).GroupBy(p => p).ToDictionary(g => g.Key, g => g.Count())
            .Should().BeEquivalentTo(new Dictionary<string, int> { ["1"] = 24, ["2"] = 1, ["3"] = 1 });
        foreach (var (card, text, reading) in lines)
        {
            var rendered = Family.TryRender(reading!)!;
            LineText.Prints(rendered, text, card).Should().BeTrue(card.Name);
            Family.Read(card, rendered).Should().Be(reading, card.Name);
            Family.Uncite(Family.Cite(reading!), card).Should().Be(reading, card.Name);
            var ability = Family.Define(reading!)!.Value.Should().ContainSingle(card.Name).Which.Should().BeOfType<TriggeredAbilityDef>().Subject;
            ability.When.Should().Be(new TriggerDef.DiesSelf());
            ability.Targets.Count.Should().Be(0);
            ability.Effect.Should().Be(new EffectDef.Draw(new QuantityDef.Fixed(DiesDrawProof.Cards(reading!))));
        }
    }

    [Fact]
    public void TheFaceOfAMultiFacedCard_IsKeptInTheReading_AndOnlyACreatureFaceIsRead()
    {
        var konda = Card("The Fall of Lord Konda // Fragment of Konda");
        var line = "Fragment of Konda: When this creature dies, draw a card.";
        var reading = Family.Read(konda, line);

        reading.Should().Be(new LineReading("dies-draw", "1", WholeLineFamily.OwnName, "Fragment of Konda"));
        Family.TryRender(reading!).Should().Be("Fragment of Konda: When ~ dies, draw a card.");
        Family.Uncite("family:dies-draw(1)", konda).Should().Be(reading);
        Family.Read(konda, "The Fall of Lord Konda: When this creature dies, draw a card.").Should().BeNull("that face is a Saga");
        Family.Read(konda, "Fragment of Gulgul: When this creature dies, draw a card.").Should().BeNull("a face the card has not");
        Family.Read(konda, "When this creature dies, draw a card.").Should().BeNull("a line of a multi-faced card names its face");
        Family.Read(Card("Spore Crawler"), line).Should().BeNull("a one-faced card has no face to name");
    }

    [Theory]
    [InlineData("When this creature dies, draw four cards.")]
    [InlineData("When this creature dies, draw X cards.")]
    [InlineData("When this creature dies, draw a card, then discard a card.")]
    [InlineData("When this creature dies, draw a card and lose 1 life.")]
    [InlineData("When this creature dies, you may draw a card.")]
    [InlineData("When this creature dies, if it was a Spirit, draw a card.")]
    [InlineData("When this creature dies, target player draws a card.")]
    [InlineData("When this creature dies, each player draws a card.")]
    [InlineData("When this creature dies, each opponent draws a card.")]
    [InlineData("When this creature dies, draw a card for each creature you control.")]
    [InlineData("When this creature dies, draw cards equal to its power.")]
    [InlineData("When this creature dies or enters, draw a card.")]
    [InlineData("When this creature enters or dies, draw a card.")]
    [InlineData("When this creature enters, draw a card.")]
    [InlineData("When this creature leaves the battlefield, draw a card.")]
    [InlineData("When this creature is put into a graveyard from the battlefield, draw a card.")]
    [InlineData("When another creature dies, draw a card.")]
    [InlineData("Whenever this creature dies, draw a card.")]
    [InlineData("Whenever a creature dies, draw a card.")]
    [InlineData("When enchanted creature dies, draw a card.")]
    [InlineData("When equipped creature dies, draw a card.")]
    [InlineData("When this creature dies, draw a card. Activate only once each turn.")]
    [InlineData("Enchanted creature has \"When this creature dies, draw a card.\"")]
    [InlineData("Flying — When this creature dies, draw a card.")]
    [InlineData("• When this creature dies, draw a card.")]
    public void OtherLines_AreNotThisFamilys(string text) =>
        Family.Read(new CardEntity { Name = "Test Subject", TypeLine = "Creature — Bear" }, text).Should().BeNull();

    [Theory]
    [InlineData("Artifact", "When this artifact dies, draw a card.")]
    [InlineData("Instant", "When this spell dies, draw a card.")]
    [InlineData("Enchantment — Aura", "When this Aura dies, draw a card.")]
    public void AnythingButACreatureCard_IsNotRead(string typeLine, string text) =>
        Family.Read(new CardEntity { Name = "Test Subject", TypeLine = typeLine }, text).Should().BeNull();

    [Fact]
    public void TheNameOfTheCard_OrItsShortenedName_ReadsAsItself()
    {
        Family.Read(new CardEntity { Name = "Ghost Dier", TypeLine = "Creature — Spirit" }, "When Ghost Dier dies, draw a card.")
            .Should().Be(new LineReading("dies-draw", "1", WholeLineFamily.OwnName));
        Family.Read(new CardEntity { Name = "Ghost, the Dier", TypeLine = "Legendary Creature — Spirit" }, "When Ghost dies, draw two cards.")
            .Should().Be(new LineReading("dies-draw", "2", WholeLineFamily.OwnName));
        Family.Read(new CardEntity { Name = "Ghost Dier", TypeLine = "Creature — Spirit" }, "When Somebody Else dies, draw a card.").Should().BeNull();
    }

    // ── Baseline and mutations ──────────────────────────────────────────

    public static TheoryData<string, string, string?> Readings()
    {
        var data = new TheoryData<string, string, string?>();
        foreach (var reading in ProofRunner.For(Proof()).Cases.Cast<LineReading>()) data.Add(reading.Parameters, reading.Self!, reading.Rest);
        return data;
    }

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(F, Scenario.Baseline, Partition = One)]
    [ProvesFamily(F, Scenario.Baseline, Partition = More)]
    public async Task Baseline_EveryReadingDrawsItsPrintedNumberOfCards(string cards, string self, string? face) =>
        await ProofRunner.For(Proof()).Baseline(new LineReading("dies-draw", cards, self, face));

    /// <summary>Each of these changes the frame, not the reading: the same expected draw is asked of it, and it fails.</summary>
    [Theory]
    [InlineData("entry", 1)]
    [InlineData("attack", 1)]
    [InlineData("two for one", 1)]
    [InlineData("one for two", 2)]
    public async Task AFrameThatIsNotTheLine_FailsTheBaselineExpectation(string mutant, int printed)
    {
        using var scene = new Scene();
        var game = scene.Game;
        var before = Snapshot.Of(game);
        var ability = mutant switch
        {
            "entry" => DiesDrawProof.WithTrigger(new TriggerDef.EntersSelf(), printed),
            "attack" => DiesDrawProof.WithTrigger(new TriggerDef.AttacksSelf(), printed),
            "two for one" => DiesDrawProof.WithTrigger(new TriggerDef.DiesSelf(), 2),
            _ => DiesDrawProof.WithTrigger(new TriggerDef.DiesSelf(), 1),
        };

        await DiesDrawProof.Dies(game, scene.You, ability);

        var failed = await FamilyAudit.AssertionFails(() =>
        {
            DiesDrawProof.Expect(printed, before, Snapshot.Of(game));
            return Task.CompletedTask;
        });
        failed.Should().BeTrue($"{mutant} does not draw {printed} as the creature dies");
    }

    [Fact]
    public void EveryReadingAndItsMutants_AreAudited()
    {
        var family = FamilyRegistry.Audited.Single(f => f.Id == F);
        var cells = FamilyRegistry.Cells.Where(c => c.Family == F).ToList();
        Benchmark.Within(TimeSpan.FromSeconds(30), () => Task.Run(async () =>
        {
            FamilyAudit.Cells([family], cells, FamilyRegistry.IsRealGame).Should().BeEmpty();
            (await FamilyAudit.Readings([family], cells)).Should().BeEmpty();
            (await FamilyAudit.Mutations([family])).Should().BeEmpty();
        }).GetAwaiter().GetResult(), elapsed => output.WriteLine($"readings and mutants in {elapsed.TotalMilliseconds:F0} ms"));
    }

    // ── The per-card game, seated as a scenario says ────────────────────

    /// <summary>The card is yours (owned, taken from its owner, or a token copy of theirs), dies, and its one trigger draws you
    /// the printed number of cards from your own library, once it resolves and not before (CR 603.3, 603.6c).</summary>
    internal static async Task Plays(string name, Variant variant)
    {
        var line = Family.LinesOf(name).Should().ContainSingle($"{name} prints the line once").Which;
        var cards = int.Parse(line.Parameters, CultureInfo.InvariantCulture);
        using var game = Table.New(variant, ScenarioKit.Library);
        var table = Table.Of(game);
        var you = table.You;
        var card = table.Put(name);
        card.Controller.Should().BeSameAs(you);
        var trigger = card.Abilities.OfType<Majik.Core.Abilities.ITriggeredAbility>()
            .Single(t => t.Condition.ZoneTiming == Majik.Core.Abilities.ZoneTriggerTiming.LookBack);
        trigger.Condition.Should().BeSameAs(Majik.Core.Abilities.ThisLeavesTheBattlefield.Dies,
            $"{name} must use the condition proved by the fork matrix");
        var before = Snapshot.Of(game);
        var seat = game.Players.ToList().IndexOf(you);

        DiesDrawProof.Kill(game, card);
        game.Services.Triggers.PendingCount.Should().Be(1, $"{name} has one dies trigger (CR 603.2)");
        Snapshot.Of(game)[seat].Hand.Should().BeEmpty("nothing is drawn until the ability resolves (CR 603.3)");
        await game.ResolveAsync();

        var after = Snapshot.Of(game);
        after[seat].Hand.Should().Equal(ScenarioKit.Library.Take(cards), $"{name}: its controller draws from the top of their library");
        after[seat].Library.Should().Be(before[seat].Library - cards);
        foreach (var other in Enumerable.Range(0, after.Seats.Count).Where(s => s != seat))
        {
            after[other].Hand.Should().BeEmpty($"seat {other} is not the creature's controller (CR 603.3a, 109.5)");
            after[other].Library.Should().Be(before[other].Library);
        }
    }

    /// <summary>CR 113.7a, 400.7, 603.10a: the card is exiled while its ability is on the stack; the ability resolves anyway, for
    /// the player who controlled the creature as it died.</summary>
    internal static async Task LeavesTheGraveyardBeforeResolution(string name, Variant variant)
    {
        var line = Family.LinesOf(name).Should().ContainSingle().Which;
        var cards = int.Parse(line.Parameters, CultureInfo.InvariantCulture);
        using var game = Table.New(variant, ScenarioKit.Library);
        var table = Table.Of(game);
        var card = table.Put(name);
        var seat = game.Players.ToList().IndexOf(table.You);

        DiesDrawProof.Kill(game, card);
        using (game.Game.EnterScope()) game.Services.Triggers.PutPendingTriggersOnStack(game.Players[0]);
        game.Services.Stack.GetAll().OfType<Majik.Core.Abilities.ITriggeredAbility>().Should().ContainSingle();
        if (card.Zone == ZoneType.Graveyard)
            using (game.Game.EnterScope()) game.Services.Zones.MoveCard(card, ZoneType.Graveyard, ZoneType.Exile);
        await game.ResolveAsync();

        Snapshot.Of(game)[seat].Hand.Should().Equal(ScenarioKit.Library.Take(cards), $"{name}: a firing exists independently of its source");
    }

    [Theory]
    [InlineData(One)]
    [InlineData(More)]
    [ProvesFamily(F, Scenario.ControlChange, Partition = One)]
    [ProvesFamily(F, Scenario.ControlChange, Partition = More)]
    public Task ControlChange_EveryCard_DiesUnderThePlayerWhoDoesNotOwnIt(string partition) =>
        Proof().Sweep(partition, Variant.ControlChange, Plays, output);

    [Theory]
    [InlineData(One)]
    [InlineData(More)]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = One)]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = More)]
    public Task ThreeSeats_EveryCard_DiesForTheThirdSeat(string partition) =>
        Proof().Sweep(partition, Variant.ThreeSeats, Plays, output);

    [Theory]
    [InlineData(One)]
    [InlineData(More)]
    [ProvesFamily(F, Scenario.Copy, Partition = One)]
    [ProvesFamily(F, Scenario.Copy, Partition = More)]
    public Task Copy_EveryCard_DiesAsATokenCopy(string partition) =>
        Proof().Sweep(partition, Variant.Copy, Plays, output);

    [Theory]
    [InlineData(One)]
    [InlineData(More)]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = One)]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = More)]
    public Task LastKnownInformation_EveryCard_TheSourceLeavesTheGraveyardBeforeTheAbilityResolves(string partition) =>
        Proof().Sweep(partition, Variant.ControlChange, LeavesTheGraveyardBeforeResolution, output);

    // CR 614.6, 700.4: Rest in Peace exiles it instead, so it never dies and nothing triggers.
    [Theory]
    [InlineData("Spore Crawler", 1)]
    [InlineData("Youthful Scholar", 2)]
    [ProvesFamily(F, Scenario.Replacement, Partition = One)]
    [ProvesFamily(F, Scenario.Replacement, Partition = More)]
    public async Task Replacement_RestInPeaceExilesTheCreature_AndNothingTriggers(string name, int cards)
    {
        using var scene = new Scene(seats: 3);
        var game = scene.Game;
        await ScenarioKit.PutReplacement(game, game.Bob, ScenarioKit.GraveyardReplacement);
        var card = (Permanent)game.Place(game.Alice, name);
        var before = Snapshot.Of(game);

        DiesDrawProof.Kill(game, card);
        game.Services.Triggers.PendingCount.Should().Be(0, "an exiled creature did not die (CR 700.4)");
        await game.ResolveAsync();

        card.Zone.Should().Be(ZoneType.Exile);
        Snapshot.Of(game)[0].Hand.Should().BeEmpty();
        Snapshot.Of(game)[0].Library.Should().Be(before[0].Library, $"{cards} cards are not drawn");
    }

    // CR 121.2, 614.6, 702.52a: a draw the creature's controller replaces with a dredge. Declining draws normally; accepting
    // returns the dredger, mills, and the next draw of the two is a normal one.
    [Theory]
    [InlineData("Spore Crawler", 1, false)]
    [InlineData("Spore Crawler", 1, true)]
    [InlineData("Youthful Scholar", 2, false)]
    [InlineData("Youthful Scholar", 2, true)]
    [ProvesFamily(F, Scenario.Replacement, Partition = One)]
    [ProvesFamily(F, Scenario.Replacement, Partition = More)]
    public async Task Replacement_ADredgeReplacesTheFirstDraw_AndTheNextOneIsNormal(string name, int cards, bool accept)
    {
        using var game = new TestGame(new TestSeat(Deck: DredgeLibrary), new TestSeat(Deck: DredgeLibrary));
        var imp = game.Place(game.Alice, "Stinkweed Imp", ZoneType.Graveyard);
        var top = game.Alice.Zones.Library.GetCards().ToArray();
        for (var offer = 0; offer < cards; offer++) game.Script(game.Alice).QueueYesNo(accept);
        var drawn = game.Record<CardDrawnEvent>();

        DiesDrawProof.Kill(game, (Permanent)game.Place(game.Alice, name));
        await game.ResolveAsync();

        if (!accept)
        {
            game.Alice.Zones.Hand.GetCards().Should().Equal(top.Take(cards), "declined: every draw is normal");
            drawn.Select(e => e.Card).Should().Equal(top.Take(cards));
        }
        else
        {
            // Dredge 5 replaces the first draw: five cards are milled and the dredger returns; a second draw is normal.
            game.Alice.Zones.Graveyard.GetCards().Should().Contain(top.Take(5));
            game.Alice.Zones.Hand.GetCards().Should().Equal([imp, .. top.Skip(5).Take(cards - 1)]);
            drawn.Select(e => e.Card).Should().Equal(top.Skip(5).Take(cards - 1), "only the draws that were not replaced are draws");
        }
        game.Bob.Zones.Hand.GetCards().Should().BeEmpty();
    }

    private static readonly string[] DredgeLibrary =
        ["Forest", "Island", "Swamp", "Mountain", "Plains", "Wastes", "Memnite", "Grizzly Bears", "Hill Giant"];
}
